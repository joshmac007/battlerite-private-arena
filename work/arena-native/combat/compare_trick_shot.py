"""Replay observed M1 cast starts during Zander's twenty original v410 Mirror Images."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
import subprocess
import tempfile

from attributed_casts import entity
from cast_trace import object_histories,trace
from compare_fireball import vector
from compare_intervene import pose
from compare_mirror_image import ZANDER,IMAGE,IMAGE_CARD
from replay_world import stock_wire

LEFT,RIGHT,EXTRA,IMAGE_LEFT,IMAGE_RIGHT=100153,524050210,1736058159,1344667619,342726782
DECK=1892915222
TYPES={LEFT,RIGHT,EXTRA,IMAGE_CARD,IMAGE_LEFT,IMAGE_RIGHT}


def cross(a,b):
    return a[0]*b[1]-a[1]*b[0]


def cast_clock(samples, start, release, ability_wire):
    if release is None:
        return None
    timeline = {}
    for s in samples:
        if start <= s["tick"] < release:
            timeline.setdefault(s["tick"], {}).update(s["fields"])
    first = timeline.get(start, {})
    if first.get("CastingAbilityType") != str(ability_wire) or first.get("IsCasting") != "True":
        return None
    values = [(s["tick"], s["worldMillis"], float(timeline[s["tick"]]["CastingAbilityCastTime"]))
              for s in samples if s["tick"] in timeline and "CastingAbilityCastTime" in timeline[s["tick"]]]
    values = sorted(set(values))
    if len(values) < 2 or values[0][0] != start or values[-1][0] != release - 1:
        return None
    if any(b[2] <= a[2] for a, b in zip(values, values[1:])):
        return None
    elapsed = (values[-1][1] - values[0][1]) / 1000
    if elapsed <= 0:
        return None
    return {"firstElapsed": values[0][2], "lastElapsed": values[-1][2],
            "observedSteps": len(values), "rateOverWorldTime": (values[-1][2] - values[0][2]) / elapsed}


def compare(args):
    baseline=json.loads(args.mirrors.read_bytes())
    header,=[h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines())
             if Path(h["file"]).name==baseline["recording"]]
    registry=args.game/"Battlerite/NetworkStructure.bin";path=Path(header["file"])
    ability_wire=stock_wire(registry,1987108759)
    objects,_=object_histories(path,registry,args.object_reader,TYPES|{IMAGE},all_fields=True)
    obs=trace(path,registry,args.actor_reader,[c["release"]+i for c in baseline["cases"] for i in range(0,196,25)],
              [ZANDER],window_only=True)
    if obs["unparsedWorldSnapshots"] or obs["unparsedActorEntries"]:raise ValueError("Incomplete Trick Shot trace")
    fixtures=[];cases=[]
    for mirror in baseline["cases"]:
        zero=mirror["release"];oid=tuple(mirror["owner"])
        image,=[o for o in objects if o["type"]==IMAGE and o["tick"]==zero+mirror["spawn"]]
        shots=[o for o in objects if o["type"] in TYPES and image["tick"]<=o["tick"]<image["end"]
               and entity(o["samples"][0]["fields"]["OriginalOwner"])==oid]
        starts=[];casting=False
        for s in image["samples"]:
            if "CurrentCastAbility" not in s["fields"]:continue
            active=int(s["fields"]["CurrentCastAbility"])==1
            if active and not casting:starts.append(s["tick"])
            casting=active
        inputs=[];events=[]
        owner_samples=[s for s in obs["samples"] if (s["actor"],s["generation"])==oid
                       and zero<=s["tick"]<=image["end"]]
        for i,start in enumerate(starts):
            end=starts[i+1] if i+1<len(starts) else image["end"]
            window=[o for o in shots if start<=o["tick"]<end]
            tick=next((o["tick"] for o in window if o["type"]==LEFT),None)
            sample_tick=tick if tick is not None else start
            actor={k:v for s in obs["samples"] if (s["actor"],s["generation"])==oid and
                   start-18<=s["tick"]<=sample_tick for k,v in s["fields"].items()}
            pos=pose(actor)
            left=next((o for o in window if o["type"]==LEFT),None)
            facing=vector(left["samples"][0]["fields"]["Direction"] if left else actor["AimDirectionOffset"])
            state={k:v for s in image["samples"] if s["tick"]<=sample_tick for k,v in s["fields"].items()}
            clone_aim=vector(state.get("AimDirectionOffset",state["AimDirection"]))
            diff=[mirror["image"][j]-pos[j] for j in (0,1)];det=cross(facing,clone_aim)
            distance=cross(diff,clone_aim)/det if abs(det)>.015 else None
            inferred=distance is not None and 0<=distance<=60
            interrupted=None
            if not window and any(s["tick"]==start and s["fields"].get("CastingAbilityType")==str(ability_wire)
                                  for s in owner_samples):
                interrupted=next((s["tick"] for s in owner_samples if start<s["tick"]<end
                                  and s["fields"].get("IsCasting")=="False"
                                  and s["fields"].get("CastingAbilityType")=="0"),None)
            inputs.append({"Start":start-zero,"Body":pos,"Heading":facing,"CursorRange":distance if inferred else 7,
                           "Interrupted":None if interrupted is None else interrupted-zero})
            events.append({"castStart":start,"release":tick,"cursorRangeInferred":inferred,
                           "observedCastClearWithoutRelease":interrupted,
                           "ownerCastClock":cast_clock(owner_samples,start,tick,ability_wire),
                           "original":[{"type":o["type"],"tick":o["tick"],"owner":entity(o["samples"][0]["fields"]["Owner"]),
                                        "origin":vector(o["samples"][0]["fields"]["StartPosition"]),
                                        "heading":vector(o["samples"][0]["fields"]["Direction"])} for o in window]})
        fixture=dict(mirror["fixture"],StackedDeck=DECK in mirror["rites"],Casts=inputs)
        fixtures.append(fixture);cases.append({"spaceRelease":zero,"image":image["entity"],"casts":events})
    with tempfile.TemporaryDirectory() as tmp:
        f=Path(tmp)/"cases.json";f.write_text(json.dumps(fixtures))
        output=subprocess.check_output([args.room,args.game,"--original-mirror",f]).splitlines()
    for case,f,line in zip(cases,fixtures,output,strict=True):
        private=json.loads(line);zero=case["spaceRelease"];case["privateExpiryTick"]=private["expiry"]+zero
        for i,e in enumerate(case["casts"]):
            next_start=case["casts"][i+1]["castStart"] if i+1<len(case["casts"]) else zero+195
            cards=[s for s in private["cards"] if e["castStart"]<=s["age"]+zero<next_start]
            e["private"]=cards
            e["typesMatch"]=Counter(o["type"] for o in e["original"])==Counter(s["type"] for s in cards)
            e["tickDifference"]=cards[0]["age"]+zero-e["release"] if cards and e["release"] is not None else None
            e["launchErrors"]=[math.dist(o["origin"],c["origin"]) for o in e["original"] for c in cards if o["type"]==c["type"]]
    starts=[e for c in cases for e in c["casts"]]
    released=[e for e in starts if e["release"] is not None]
    clocks=[e["ownerCastClock"] for e in released if e["ownerCastClock"]]
    cleared=[e for e in starts if e["observedCastClearWithoutRelease"] is not None]
    summary={"starts":len(starts),"retailReleases":len(released),
             "matchingReleasedSets":sum(e["typesMatch"] for e in released),
             "clearsReproduced":sum(not e["private"] for e in cleared),
             "releaseTickDifferences":dict(Counter(e["tickDifference"] for e in released)),
             "completeOwnerClocks":len(clocks)}
    if clocks:
        rates=[v["rateOverWorldTime"] for v in clocks]
        summary["observedOwnerClockRateRange"]=[min(rates),max(rates)]
    return {"gameplayVersion":410,"recording":path.name,"scope":"M1 presses follow observed image cast starts. The fixture supplies the owner's observed release pose and aim. Cursor range is inferred from the two aim lines where possible. An observed owner cast clear without release is supplied as an interrupt; its original cause is unknown. Private actors use base casting speed. Image damage and other actors' casts are omitted. Coverage is projectile release only.","summary":summary,"cases":cases}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("room","game","headers","actor_reader","object_reader","mirrors","output"):parser.add_argument(arg,type=Path)
    args=parser.parse_args();report=compare(args)
    args.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    casts=[e for c in report["cases"] for e in c["casts"]]
    print(len(casts),"observed cast starts;",sum(c["typesMatch"] for c in casts),"matching projectile sets;",
          Counter(c["tickDifference"] for c in casts),"release tick differences")
    if report["recording"]=="261124-053721.clientreplay":
        s=report["summary"]
        if (s["completeOwnerClocks"]!=60 or s["clearsReproduced"]!=1 or s["matchingReleasedSets"]<58 or
                any(dt is None or abs(dt)>2 for dt in s["releaseTickDifferences"])):
            raise ValueError("Trick Shot regressed against the saved original encounter set: "+str(s))
