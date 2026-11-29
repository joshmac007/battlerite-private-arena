"""Index Burrow, its public recast clock, movement and sourced eruptions in original matches."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from freya_electric_shield import SLOW
from replay_world import Coverage, snapshots, stock_wire
from trick_shot_impacts import actor_states

THORN, BURROW, UNDERGROUND, ASCEND, FLYING = 1463164578, 1959850778, 1718959440, 2105064273, 256798756


def measure(header, registry, reader, actors):
    replay=Path(header["file"])
    objects, coverage=object_histories(replay, registry, reader, {UNDERGROUND,FLYING,SLOW}, all_fields=True)
    wire=stock_wire(registry,BURROW)
    clap_wire=stock_wire(registry,645715500)
    burrows=[o for o in objects if o["type"]==UNDERGROUND and int(o["samples"][0]["fields"]["AbilityType"])==wire]
    result=dict(recording=replay.name,map=header["map"],version=header["version"],decoded=coverage.decoded,cases=[])
    if not burrows:
        return result
    champs=set(header["championIds"])
    hist=trace(replay,registry,actors,[],champs,full_history_types=champs)
    kinds,rites={},{}
    flags=("IsUnHitable","IsImmaterial","IsTravelling","IsMovementImpaired")
    for row in hist["samples"]:
        who=row["actor"],row["generation"]
        kinds[who]=row["type"]
        for key in flags:
            if key in row["fields"]:
                row["fields"][key]=int(row["fields"][key]=="True")
        if row["equippedBattlerites"] is not None:
            rites.setdefault(who,[]).append((row["tick"],row["equippedBattlerites"]))
    state=actor_states(hist,("Health","Energy","Shield","Team","x","y","MovementSpeed","CastingAbilityType",*flags))
    clock,active,live={}, {}, set()
    ends={o["end"] for o in burrows}
    sweep=Coverage()
    for _,t,ms,removed,changes in snapshots(replay.read_bytes(),sweep,registry):
        clock[t]=ms
        for i,g,_ in removed:
            live.discard((i,g))
        for i,g,w,_ in changes:
            if w and (i,g) in kinds:live.add((i,g))
        if t in ends:active[t]=live.copy()
    if sweep.failures:
        raise ValueError("Incomplete Burrow timeline")
    for o in burrows:
        start,end=o["tick"],o["end"]
        f=o["samples"][0]["fields"];owner=entity(f["Owner"])
        if kinds.get(owner)!=THORN or end is None:raise ValueError("Incomplete original Burrow")
        duration=float(f["Duration"])
        changes=[s for s in o["samples"] if "Duration" in s["fields"] and float(s["fields"]["Duration"])!=duration]
        recast=changes[0]["tick"] if changes else None
        targets=[]
        for target in sorted(active[end]):
            after=state(target,end);before=state(target,end-1)
            if not before or not after or before.get("Health",0)<=0 or before.get("Team")==state(owner,end)["Team"]:continue
            lift=next((s for s in objects if s["type"]==FLYING and s["tick"]==end and
                       entity(s["samples"][0]["fields"]["Owner"])==owner and entity(s["samples"][0]["fields"]["Target"])==target and
                       int(s["samples"][0]["fields"]["AbilityType"])==wire),None)
            clap=None
            if before.get("IsUnHitable") and before.get("CastingAbilityType")==clap_wire:
                clap=end-1
                while (state(target,clap-1) or {}).get("CastingAbilityType")==clap_wire:clap-=1
            targets.append(dict(actor=target,champion=kinds[target],before=before,after=after,clap=clap,
                                lift=lift["end"] if lift else None))
        dispelled=[]
        for slow in objects:
            removal=slow.get("removal") or {}
            if slow["type"]!=SLOW or slow["end"]!=start or removal.get(-1133438167)!=(6,tuple(o["entity"])):continue
            sf=slow["samples"][0]["fields"]
            if entity(sf["Target"])!=owner or removal.get(1571808440)!=(1,1):raise ValueError("Burrow dispel target")
            dispelled.append(dict(type=SLOW,applied=slow["tick"],duration=float(sf["Duration"]),source=entity(sf["Owner"]),
                                  abilityWire=int(sf["AbilityType"]),level=removal[-391347891][1],mode=removal[1117904551][1],
                                  speedBeforeDive=[dict(ms=clock[t]-clock[slow["tick"]],speed=state(owner,t)["MovementSpeed"])
                                                   for t in range(slow["tick"],start)]))
        result["cases"].append(dict(start=start,end=end,owner=owner,duration=duration,descent=float(f["DescentDuration"]),dispelled=dispelled,
            recast=recast,revisedDuration=float(changes[0]["fields"]["Duration"]) if changes else None,
            rites=next((r for t,r in reversed(rites.get(owner,[])) if t<=start),None),targets=targets,
            samples=[dict(tick=t,ms=clock[t],**state(owner,t)) for t in range(start-1,end+2)]))
    return result


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","registry","reader","actors","output"):parser.add_argument(key,type=Path)
    args=parser.parse_args()
    records=[measure(h,args.registry,args.reader,args.actors)
             for h in map(json.loads,args.headers.read_text(encoding="utf-8-sig").splitlines())
             if h.get("version")==410 and THORN in h.get("championIds",())]
    if not any(r["cases"] for r in records):raise ValueError("No original Burrows")
    args.output.write_text(json.dumps(records,separators=(",",":"))+"\n",encoding="utf8")
