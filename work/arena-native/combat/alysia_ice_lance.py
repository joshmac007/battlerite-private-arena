"""Index original Ice Lance casts, contact outcomes and Chill buildup at the replay clock."""
import argparse
import json
import math
from pathlib import Path

from alysia_frost_bolt import ALYSIA, BOLT, CHILL, PRIMARY, actor_states, entity, object_histories, release_aim, trace, vector
from replay_world import Coverage, snapshots, stock_types

LANCE, SHOT = 1497250588, 1093610073


def heading_probes(direction):
    """Three unit headings in the angular interval encoded by this hundredth-precision vector."""
    x,y=direction
    if abs(x)==1 or abs(y)==1:
        return [direction]
    def boundaries(q):
        if q==0:return -.01,.01
        return q,q+math.copysign(.01,q)
    center=math.atan2(y,x)
    cuts=[-.025,.025]
    for axis,q in enumerate(direction):
        for limit in boundaries(q):
            angle=math.asin(limit) if axis else math.acos(limit)
            for root in (angle,math.pi-angle if axis else -angle):
                relative=math.remainder(root-center,math.tau)
                if -.025<relative<.025:cuts.append(relative)
    spans=[]
    for lo,hi in zip(sorted(cuts),sorted(cuts)[1:]):
        if hi-lo<1e-10:continue
        a=center+(lo+hi)/2
        if [math.trunc(v*100)/100 for v in (math.cos(a),math.sin(a))]==direction:
            spans.append((lo,hi))
    if not spans:raise ValueError(f"No unit vector in direction bin {direction}")
    lo,hi=spans[0][0],spans[-1][1]
    angles=[center+lo+(hi-lo)*f for f in (.001,.5,.999)]
    return [[math.cos(a),math.sin(a)] for a in angles]


def measure(replay, registry, readers, rec):
    objs,cov=object_histories(replay,registry,readers/"EntangleReadObjects.exe",{BOLT,SHOT,CHILL,1641118681},all_fields=True,precise_vectors=True)
    if cov.failures:raise ValueError("Incomplete public replay")
    kinds={e["champion"] for e in rec["releases"]}
    hist=trace(replay,registry,readers/"GraspCastTrace.exe",[],kinds,full_history_types=kinds)
    aim_at=release_aim(hist)
    state=actor_states(hist,("x","y","Health","Shield","Energy","MovementSpeed","CastingAbilityType","CastingAbilityCastTime","CastingAbilityPostCastTime"))
    actorKinds={(s["actor"],s["generation"]):s["type"] for s in hist["samples"]}
    clocks=Coverage()
    times={t:ms for _,t,ms,_,_ in snapshots(replay.read_bytes(),clocks,registry)}
    if clocks.failures:raise ValueError("Incomplete original clocks")
    types=stock_types(registry);casts=[];statuses=[];contacts=[]
    objects={tuple(e["entity"]):e for e in rec["releases"] if e["ability"]==LANCE}
    for o in objs:
        f=o["samples"][0]["fields"]
        if o["type"] in (BOLT,SHOT):
            hit=(o.get("removal") or {}).get(-2094430326,(0,None))[1]
            if hit:
                contacts.append(dict(tick=o["end"],target=hit,ability=types[int(f["AbilityType"])]))
        if o["type"]==SHOT:
            record=objects.pop(tuple(o["entity"]))
            owner=entity(f["OriginalOwner"]);start,end=o["tick"],o["end"]
            if record["tick"]!=start or owner!=tuple(record["owner"]):raise ValueError("Incorrect attribution")
            hit=(o.get("removal") or {}).get(-2094430326,(0,None))[1]
            onset=start
            while (state(owner,onset-1) or {}).get("CastingAbilityType")==int(f["AbilityType"]):onset-=1
            recovered=start+1
            while (state(owner,recovered) or {}).get("CastingAbilityType")==int(f["AbilityType"]):
                if recovered not in times:raise ValueError("Unobserved Ice Lance recovery")
                recovered+=1
            poses=[state(hit,t) for t in range(start-1,end+1)] if hit in actorKinds else []
            chilled=any(z["type"]==CHILL and z["tick"]<end<=(z["end"] or end) and
                        entity(z["samples"][0]["fields"]["Target"])==hit for z in objs)
            casts.append(dict(onset=onset,release=start,end=end,ability=LANCE,owner=owner,target=hit,origin=vector(f["StartPosition"]),direction=vector(f["Direction"]),
                              range=float(f["Range"]),casterAim=aim_at(owner,start),casterOrigin=[state(owner,start)[k] for k in ("x","y")],
                              directionProbes=heading_probes(vector(f["Direction"])),
                              removal=o.get("removal"),rites=record["equippedBattlerites"],
                              targetKind="champion" if poses else None,targetChampion=actorKinds.get(hit),targetPoses=[[p["x"],p["y"]] for p in poses],chilled=chilled,
                              targetBefore=state(hit,end-1),targetAfter=state(hit,end),energyBefore=state(owner,end-1).get("Energy"),energyAfter=state(owner,end).get("Energy"),
                              cooldownPrelude=times[onset-1],castClocks=[times[t] for t in range(onset,start+1)],flightClocks=[times[t] for t in range(start,end+1)],
                              windupBar=[state(owner,t)["CastingAbilityCastTime"] for t in range(onset,start)],
                              recoveryBar=[state(owner,t)["CastingAbilityPostCastTime"] for t in range(start,recovered)],
                              recoveryClocks=[times[t] for t in range(start,recovered+1)]))
        elif o["type"]==CHILL:
            target=entity(f["Target"]);start=o["tick"];end=o["end"]
            if end is None:continue
            value=None;samples=[]
            for u in o["samples"]:
                value=float(u["fields"].get("FrostFactor",value))
                samples.append(dict(tick=u["tick"],ms=u["millis"],factor=value,speed=(state(target,u["tick"]) or {}).get("MovementSpeed")))
            statuses.append(dict(start=start,end=end,endMillis=o["endMillis"],target=target,owner=entity(f["Owner"]),source=types[int(f["AbilityType"])],
                                 speedBefore=(state(target,start-1) or {}).get("MovementSpeed"),removal=o.get("removal"),samples=samples))
    if objects:raise ValueError("Missing attributed lances")
    return dict(recording=replay.name,version=rec["gameplayVersion"],map=rec["map"],decoded=cov.decoded,casts=casts,contacts=contacts,statuses=statuses)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("replay","registry","readers","index","output"):p.add_argument(key,type=Path)
    a=p.parse_args()
    rec,=[r for r in json.loads(a.index.read_bytes())["recordings"] if r["recording"]==a.replay.name]
    a.output.write_text(json.dumps(measure(a.replay,a.registry,a.readers,rec),separators=(",",":"))+"\n",encoding="utf8")
