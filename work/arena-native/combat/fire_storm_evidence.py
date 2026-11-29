"""Follow original Fire Storm channel, bolt, push and Ignite entities through removal."""
import argparse
from collections import Counter
import json
from pathlib import Path

from cast_trace import object_histories, trace

from attributed_casts import entity
from replay_world import stock_types

CHANNELS={5:30,1359088453:1653942488,1755790702:340051398,1373406035:1913660326}
BOLT,IGNITE,PUSH=29,26,39


def study(header,record,registry,reader,fireballs,actor_reader):
    path=Path(header["file"])
    types=stock_types(registry)
    source={(e["tick"],tuple(e["entity"])):e for e in record["releases"] if e["ability"] in CHANNELS}
    if not source:return None
    candidates=set(CHANNELS.values())|{BOLT,IGNITE,PUSH}
    objects,coverage=object_histories(path,registry,reader,candidates)
    casts=[]
    for obj in objects:
        if not obj["samples"]:continue
        fields=obj["samples"][0]["fields"]
        obj.update(owner=entity(fields.get("Owner")),target=entity(fields.get("Target")),ability=types[int(fields.get("AbilityType",0))])
        key=obj["tick"],tuple(obj["entity"])
        if key in source:
            original=source[key]
            assert obj["ability"]==original["ability"] and obj["type"]==CHANNELS[obj["ability"]] and obj["owner"]==tuple(original["owner"])
            obj["equippedBattlerites"]=original["equippedBattlerites"]
            casts.append(obj)
    assert len(casts)==len(source)
    for cast in casts:
        related=[obj for obj in objects if obj.get("owner")==cast["owner"] and obj.get("ability")==cast["ability"]]
        cast["bolts"]=[obj for obj in related if obj["type"]==BOLT and cast["tick"]<=obj["tick"]<=min(cast["end"] or cast["tick"]+60,cast["tick"]+60)]
        for bolt in cast["bolts"]:
            payload=(bolt.get("removal") or {}).get(-2094430326)
            victim=tuple(payload[1]) if payload and payload[0]==6 and payload[1][1] else None
            bolt["terminalTarget"]=victim
            bolt["effectsAtRemoval"]=[obj for obj in related if obj["type"] in (IGNITE,PUSH) and victim and obj["target"]==victim and obj["tick"]==bolt["end"]]
    overlaps=[]
    for hit in fireballs:
        victim=hit["target"]
        if hit["end"] is None or victim is None:continue
        for status in objects:
            if status["type"]!=IGNITE or status.get("target")!=tuple(victim):continue
            if status["end"] is None or not status["tick"]<hit["end"]<=status["end"]:continue
            near=[s for s in status["samples"] if abs(s["tick"]-hit["end"])<=1]
            replacements=[s for s in objects if s["type"]==IGNITE and s.get("target")==tuple(victim)
                          and s["tick"]==hit["end"] and s["entity"]!=status["entity"]]
            payload=status.get("removal") or {}
            link=payload.get(236468642)
            linked=next((s for s in replacements if link and link[0]==6 and tuple(link[1])==tuple(s["entity"])),None)
            overlaps.append({"removalPayload":payload,"replacementNamedInRemoval":linked["entity"] if linked else None,
                             "sameTickNewIgnites":[{"entity":s["entity"],"owner":s["owner"],"sourceAbility":s["ability"],
                                                    "start":s["tick"],"end":s["end"],"firstFields":s["samples"][0]["fields"]} for s in replacements],
                             "fireballRelease":hit["tick"],"fireballTerminalTick":hit["end"],"fireballOwner":hit["owner"],
                             "fireballLastObservedOwner":hit.get("lastObservedOwner"),"target":victim,
                             "igniteEntity":status["entity"],"igniteOwner":status["owner"],"igniteSourceAbility":status["ability"],
                             "igniteStart":status["tick"],"igniteEnd":status["end"],"statusFieldsNearHit":near})
    full=[s for s in objects if s["type"]==IGNITE and s.get("target") and s["end"] and abs(s["endMillis"]-s["millis"]-4500)<=80]
    windows=sorted({t for s in full for t in range(s["tick"]-10,s["end"]+25,40)})
    durations=[]
    if windows:
        actors=trace(path,registry,actor_reader,windows,sorted(set(header["championIds"])|{402645651}))
        if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:raise ValueError("Incomplete health trace")
        histories={}
        for row in actors["samples"]:
            if "Health" not in row["fields"]:continue
            key=row["actor"],row["generation"]
            histories.setdefault(key,[]).append((row["tick"],row["worldMillis"],float(row["fields"]["Health"])))
        for s in full:
            values=histories.get(s["target"],[])
            changes=[{"age":t-s["tick"],"elapsedMillis":ms-s["millis"],"before":prior,"after":v,"change":v-prior}
                     for (_,_,prior),(t,ms,v) in zip(values,values[1:])
                     if s["tick"]<t<=s["end"] and v!=prior]
            durations.append({"entity":s["entity"],"start":s["tick"],"end":s["end"],"owner":s["owner"],
                              "target":s["target"],"ability":s["ability"],"observedHealthChanges":changes})
    return {"recording":path.name,"version":header["version"],"map":header["map"],"snapshots":coverage.snapshots,
            "unparsedSnapshots":dict(coverage.failures),"casts":casts,"fireballHitsDuringObservedIgnite":overlaps,"completeIgniteDurations":durations}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","index","registry","reader","output"):cli.add_argument(key,type=Path)
    cli.add_argument("--fireballs",type=Path,required=True,help="Original Fireball encounters including terminal targets")
    cli.add_argument("--actor-reader",type=Path,required=True)
    a=cli.parse_args()
    fireballs={r["recording"]:r["casts"] for r in json.loads(a.fireballs.read_bytes())["recordings"]}
    headers={Path(h["file"]).name:h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    found=[s for r in json.loads(a.index.read_bytes())["recordings"] if (s:=study(headers[r["recording"]],r,a.registry,a.reader,fireballs.get(r["recording"],[]),a.actor_reader))]
    stats=Counter((c["ability"],tuple(b["tick"]-c["tick"] for b in c["bolts"])) for r in found for c in r["casts"])
    summary=[{"ability":k[0],"releaseOffsets":k[1],"casts":n} for k,n in sorted(stats.items())]
    a.output.write_text(json.dumps({"scope":"Authenticated original casts. Bolt spawns share the channel owner and source ability. Effect spawns must also name its terminal target on the removal tick. Fireball overlaps record exact same-tick replacement identities and original removal payload links. Health changes during a full duration may include other combat sources.","patterns":summary,"recordings":found},indent=2)+"\n",encoding="utf8")
    print(summary)
