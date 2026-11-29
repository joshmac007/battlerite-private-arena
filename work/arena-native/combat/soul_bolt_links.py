"""Identify Soul Bind and Spirit Link recipients on original Soul Bolt impact ticks."""
import argparse
from bisect import bisect_left
from collections import Counter, defaultdict
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from replay_world import stock_types

SOUL_BOLT=540689967
BIND,LINK=1178645011,941011687


def observe(record,header,registry,reader,actor_reader):
    types=stock_types(registry)
    path=Path(header["file"])
    objects,coverage=object_histories(path,registry,reader,{BIND,LINK})
    by_owner=defaultdict(list)
    for status in objects:
        if not status["samples"]:continue
        f=status["samples"][0]["fields"]
        owner,target=entity(f.get("Owner")),entity(f.get("Target"))
        if not owner or not target:continue
        by_owner[owner].append({"id":status["entity"],"type":status["type"],"target":target,
                                "start":status["tick"],"startMillis":status["millis"],"end":status["end"],"removal":status.get("removal"),
                                "sourceAbility":types[int(f.get("AbilityType",0))],"duration":f.get("Duration"),
                                "updates":{s["tick"]:s["fields"] for s in status["samples"][1:]}})
    hits=[c for c in record["casts"] if c["target"] and c["end"] is not None]
    actors=trace(path,registry,actor_reader,[c["end"] for c in hits],header["championIds"],
                 full_history_types=header["championIds"])
    if actors["unparsedActorEntries"] or actors["unparsedWorldSnapshots"]:raise ValueError("Incomplete actor decode")
    histories=defaultdict(list)
    for row in actors["samples"]:
        if "Health" in row["fields"]:
            histories[row["actor"],row["generation"]].append((row["tick"],float(row["fields"]["Health"])))
    def health(actor,tick):
        history=histories[actor]
        index=bisect_left(history,(tick,))
        after=history[index][1] if index<len(history) and history[index][0]==tick else None
        return {"previous":history[index-1] if index else None,"reportedAtImpact":after}
    cases=[]
    counts=Counter()
    refreshes=Counter()
    for cast in hits:
        tick=cast["end"]
        owner=entity(cast["lastObservedOwner"])
        target=tuple(cast["target"])
        statuses=by_owner[owner]
        applied=[s for s in statuses if s["start"]==tick and s["target"]==target and s["sourceAbility"]==SOUL_BOLT]
        prior=[s for s in statuses if s["start"]<tick and (s["end"] is None or s["end"]>=tick)]
        source_team=(cast["lastOwnerActor"] or {}).get("spawnTeam")
        target_team=(cast["targetActor"] or {}).get("spawnTeam")
        relation="unknown" if None in (source_team,target_team) else "ally" if source_team==target_team else "enemy"
        for status in applied:counts[(relation,status["type"])]+=1
        existing=[]
        for status in prior:
            if status["target"]!=target:continue
            changes=status["updates"].get(tick,{})
            item={"id":status["id"],"type":status["type"],"start":status["start"],"end":status["end"],"changesAtImpact":changes}
            if status["type"]==LINK and applied and status["end"]==tick:
                successor=(status.get("removal") or {}).get(236468642)
                named=bool(successor and successor[0]==6 and any(list(successor[1])==s["id"] for s in applied))
                item["removalNamesSuccessor"]=named
                refreshes["Spirit Link removal names successor" if named else "Spirit Link successor unknown"]+=1
            if status["type"]==BIND and "Duration" in changes and status["duration"] is not None:
                predicted=float(status["duration"])+(cast["endMillis"]-status["startMillis"])/1000
                difference=float(changes["Duration"])-predicted
                item["durationIfRefreshedFromImpact"]=predicted
                item["durationDifferenceSeconds"]=difference
                refreshes["Soul Bind duration sample"]+=1
                if abs(difference)<=.02:refreshes["Soul Bind duration within 20 ms of impact refresh"]+=1
            existing.append(item)
        others=sorted({s["target"] for s in prior}-{target,owner})
        cases.append({"release":cast["tick"],"impact":tick,"missile":cast["entity"],"owner":owner,"target":target,
                      "relation":relation,"rites":cast["equippedBattlerites"],
                      "applied":[{k:v for k,v in s.items() if k!="updates"} for s in applied],
                      "existingOnTarget":existing,
                      "previouslyActive":[s["id"] for s in prior],"ownerHealth":health(owner,tick),
                      "targetHealth":health(target,tick),"otherLinkedActors":[{"id":a,**health(a,tick)} for a in others]})
    return {"recording":record["recording"],"version":record["gameplayVersion"],"map":record["map"],
            "worldSnapshots":coverage.snapshots,"unparsedSnapshots":dict(coverage.failures),
            "counts":[{"target":k[0],"status":k[1],"spawns":n} for k,n in sorted(counts.items())],
            "refreshEvidence":dict(refreshes),"cases":cases}


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","source","registry","reader","actor_reader","output"):p.add_argument(key,type=Path)
    a=p.parse_args()
    headers={Path(h["file"]).name:h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    records=[observe(r,headers[r["recording"]],a.registry,a.reader,a.actor_reader)
             for r in json.loads(a.source.read_bytes())["recordings"]]
    scope="Statuses must spawn on the impact tick and name the bolt ability, last observed owner and terminal target. Other active status recipients include statuses removed on the impact tick. Health samples can also reflect other combat events."
    a.output.write_text(json.dumps({"scope":scope,"recordings":records},indent=2)+"\n",encoding="utf8")
    print([(r["recording"],len(r["cases"]),r["counts"]) for r in records])
