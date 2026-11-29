"""Read Thorn's primary chain while a center orb is alive in original team matches."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from lucie_toxic import orb_track, RITE_OF_BONES
from replay_world import Coverage, snapshots
from trick_shot_impacts import actor_states

THORN = 1463164578
CLAWS = (1385003140, 787831847, 899973599)
PULL, CONTROL = 1428281328, 692164397


def measure(header, registry, reader, actors):
    replay = Path(header["file"])
    objects, _ = object_histories(replay,registry,reader,{*CLAWS,RITE_OF_BONES,PULL,CONTROL},all_fields=True,precise_vectors=True)
    orbs = orb_track(objects)
    coverage=Coverage()
    clock={t:ms for _,t,ms,_,_ in snapshots(replay.read_bytes(),coverage,registry)}
    if coverage.failures:raise ValueError(coverage.failures)
    casts = [o for o in objects if o["type"] in CLAWS and o["tick"] in orbs]
    heroes=header["championIds"]
    history = trace(replay,registry,actors,[],heroes,full_history_types=heroes)
    lifetimes={}
    for sample in history["samples"]:
        fields=sample["fields"]
        actor=sample["actor"],sample["generation"]
        lifetimes.setdefault(actor,[sample["tick"],None,sample["type"]])[1]=sample["tick"]
        if "IsUnHitable" in fields:fields["unhittable"]=int(fields["IsUnHitable"]=="True")
        if "AimDirection" in fields:
            fields["aimX"],fields["aimY"]=vector(fields["AimDirection"])
    at = actor_states(history,("Health","MaxRecoveryHealth","Energy","Team","unhittable","x","y","aimX","aimY"))
    result = []
    for cast in casts:
        f=cast["samples"][0]["fields"]
        tick=cast["tick"]
        owner=entity(f["Owner"])
        orb=orbs[tick]
        orb_id=tuple(orb["actor"])
        enemies=[]
        for actor,(first,last,kind) in lifetimes.items():
            if first<=tick<=last:
                pos=at(actor,tick)
                if pos["Team"]!=at(owner,tick)["Team"] and pos["Health"]>0 and not pos.get("unhittable"):
                    enemies.append(dict(actor=actor,champion=kind,x=pos["x"],y=pos["y"]))
        hits=[entity(token) for token in f.get("TargetsHit","").split(",") if token]
        pull=next((o for o in objects if o["type"]==PULL and o["tick"]==tick and
                   entity(o["samples"][0]["fields"]["Target"])==orb_id),None)
        movement=None
        if pull:
            pf=pull["samples"][0]["fields"]
            control,=[o for o in objects if o["type"]==CONTROL and o["tick"]==tick and
                      entity(o["samples"][0]["fields"]["ObjectHit"])==orb_id]
            movement=dict(direction=vector(control["samples"][0]["fields"]["Direction"]),endpoint=vector(pf["TargetPosition"]),
                duration=float(pf["Duration"]),blend=float(pf["LerpFactor"]),controlEnd=control["end"],end=pull["end"],
                track=[dict(tick=t,millis=clock[t]-clock[tick],position=orbs[t]["position"]) for t in range(tick,pull["end"]+1)])
        result.append(dict(recording=replay.name,map=header["map"],tick=tick,owner=owner,phase=CLAWS.index(cast["type"]),
            before=at(owner,tick-1),after=at(owner,tick),enemies=enemies,targets=hits,orbHit=orb_id in hits,
            orbBefore=orbs.get(tick-1),orbAfter=orb,gripped=entity(f.get("GrippedTarget"))==orb_id,movement=movement))
    return result


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","registry","reader","actors","output"):
        cli.add_argument(key,type=Path)
    a=cli.parse_args()
    result=[]
    for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()):
        if h.get("version")==410 and h.get("teamSize") and THORN in h["championIds"]:
            result.extend(measure(h,a.registry,a.reader,a.actors))
    if not any(c["gripped"] for c in result):
        raise ValueError("No original third-claw orb grip")
    a.output.write_text(json.dumps(dict(version=410,cases=result),indent=2)+"\n",encoding="utf8")
