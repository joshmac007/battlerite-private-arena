"""Trace stock Ashka travel spells, including motion, actor flags and owner-attributed knockbacks."""
import argparse
from collections import Counter, defaultdict
import json
import math
from pathlib import Path
from statistics import median

from cast_trace import trace
from compare_fireball import vector
from fireball_cast_timing import ashka_actor_fields
from projectile_encounters import encounters
from replay_world import stock_types

ABILITIES=(47,64240820,7984539)
OBSERVED=("Height","IsTravelling","IsImmaterial","IsUnHitable","CollisionFlags","IsCasting","IsPostCasting",
          "IsInterrupted","IsMovementControlled","IsMovementImpaired","IsRotationImpaired","MovementSpeed",
          "CastingAbilityType","CastingAbilityCastTime","CastingAbilityPostCastTime","Energy")


def movement_profiles(records):
    """Measure progress only when the replay shows both ends of the travel."""
    grouped=defaultdict(list)
    summary={}
    for record in records:
        for case in record["cases"]:
            ability=case["ability"]
            summary.setdefault(ability,Counter())["encounters"]+=1
            release=case["release"]
            if case["end"] is None:continue
            poses={s["age"]:s["fields"]["position"] for s in case["actor"] if "position" in s["fields"]}
            endpoint=vector(case["initialState"]["TargetPosition"])
            start=0
            for update in case["stateChanges"]:
                if "TargetPosition" in update["fields"]:
                    start=update["tick"]-release
                    endpoint=vector(update["fields"]["TargetPosition"])
            end=case["end"]-release
            if 0 not in poses or start not in poses or end not in poses:continue
            summary[ability]["withReleaseStartAndEndPoses"]+=1
            distance=math.dist(poses[start],endpoint)
            if end-start<3 or distance<1 or math.dist(poses[end],endpoint)>.08:continue
            summary[ability]["endedAtObservedEndpoint"]+=1
            axis=[(b-a)/distance for a,b in zip(poses[start],endpoint)]
            for age,pos in poses.items():
                if start<=age<=end:
                    along=sum((x-origin)*v for x,origin,v in zip(pos,poses[start],axis))
                    grouped[ability,start,end-start,age-start].append(along/distance)
    return {"scope":"Start at the last transmitted endpoint update, or at release if the endpoint stayed fixed. Require explicit caster positions at release, start and removal, travel of at least one unit over at least three ticks, and an observed final position within 0.08 units of the endpoint. Progress is projected onto the line from start to endpoint. Interrupted or partially observed casts remain in the raw encounters.",
            "coverage":summary,
            "profiles":[{"ability":ability,"startAfterRelease":start,"travelTicks":duration,"age":age,
                         "samples":len(values),"medianFraction":median(values)}
                        for (ability,start,duration,age),values in sorted(grouped.items())]}


def study(header,index,registry,reader,actor_reader,pushes):
    data=encounters(header,index,ABILITIES,registry,reader,actor_reader)
    if data is None:return None
    types=stock_types(registry)
    windows={}
    wanted=set()
    centers=set()
    for c in data["casts"]:
        first=c["tick"]-18
        last=(c["end"] or c["tick"]+50)+14
        key=(c["tick"],*c["entity"])
        windows[key]=range(first,last+1)
        wanted.update((t,*c["owner"]) for t in windows[key])
        centers.update(range(first+18,last+19,40))
    states=ashka_actor_fields(Path(header["file"]),wanted,registry,reader)
    actors=trace(Path(header["file"]),registry,actor_reader,sorted(centers),[1])
    if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:raise ValueError("Incomplete original actor motion")
    poses={(s["tick"],s["actor"],s["generation"]):[float(s["fields"][k]) for k in ("x","y")]
           for s in actors["samples"] if "x" in s["fields"] and "y" in s["fields"]}
    cases=[]
    for c in data["casts"]:
        t=c["tick"]
        owner=c["owner"]
        track=[]
        window=windows[t,*c["entity"]]
        for j in window:
            key=(j,*owner)
            if key not in states:continue
            ms,f=states[key]
            row={k:f[k] for k in OBSERVED if k in f}
            if key in poses:row["position"]=poses[key]
            if row:track.append({"tick":j,"age":j-t,"millis":ms,"fields":row})
        start=next((s["tick"] for s in track if s["age"]<0 and s["fields"].get("IsCasting")=="True"
                    and s["fields"].get("CastingAbilityType")==str(types.index(c["ability"]))),None)
        related=[{"tick":p["impact"],"end":p["end"],"target":p["target"],"endpoint":p["endpoint"],"duration":p["duration"]}
                 for p in pushes if p["owner"]==list(owner) and p["ability"]==c["ability"] and t<=p["impact"]<=window[-1]]
        cases.append({"release":t,"entity":c["entity"],"end":c["end"],"ability":c["ability"],"object":c["object"],"owner":owner,
                      "rites":c["equippedBattlerites"],"initialState":c["launchState"],"stateChanges":c["stateChanges"],
                      "removal":c["removal"],"firstObservedCast":start,"actor":track,"knockbacksInWindow":related})
    return {"recording":data["recording"],"map":data["map"],"gameplayVersion":data["gameplayVersion"],
            "matchType":data["matchType"],"unparsedSnapshots":data["unparsedSnapshots"],"unparsedActorEntries":actors["unparsedActorEntries"],
            "repeatedSpawnEntries":data["repeatedSpawnEntries"],"cases":cases}


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("headers","index","registry","reader","actor_reader","knockbacks","output"):p.add_argument(k,type=Path)
    a=p.parse_args()
    hs={Path(h["file"]).name:h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    pushes={r["recording"]:r["tracks"] for r in json.loads(a.knockbacks.read_bytes())["recordings"]}
    records=[d for r in json.loads(a.index.read_bytes())["recordings"]
             if (d:=study(hs[r["recording"]],r,a.registry,a.reader,a.actor_reader,pushes.get(r["recording"],[])))]
    out={"scope":"Original Ashka casts with independently attributed ability and cast object, per-tick actor observations and owner/ability-matched Knockback (39) spawns in the time window. Position and state fields are reported only on snapshots where they were transmitted.","recordings":records,
         "movementProfiles":movement_profiles(records)}
    a.output.write_text(json.dumps(out,indent=2)+"\n",encoding="utf8")
    print(Counter(c["ability"] for r in records for c in r["cases"]))
