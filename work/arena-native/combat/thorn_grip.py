"""Read Root Grip movement, control and recovery on original champion targets."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import snapshots, stock_types, Coverage
from thorn_claw_orb import CLAWS, CONTROL, PULL, THORN
from trick_shot_impacts import actor_states

DEBUFF=1714066489
ELECTRIC_SHIELD=1010504468
THUNDERCLAP=988283489
KNOCKBACK=39


def measure(header,registry,reader,actors):
    f=Path(header["file"])
    kinds=header["championIds"]
    objects,_=object_histories(f,registry,reader,{CLAWS[2],PULL,CONTROL,DEBUFF,ELECTRIC_SHIELD,THUNDERCLAP,KNOCKBACK},all_fields=True,precise_vectors=True)
    shields=[(entity(o["samples"][0]["fields"]["Owner"]),o["tick"],o["end"]) for o in objects if o["type"]==ELECTRIC_SHIELD]
    history=trace(f,registry,actors,[],kinds,full_history_types=kinds)
    champion={}
    limits={}
    rites={}
    for s in history["samples"]:
        actor=s["actor"],s["generation"]
        champion[actor]=s["type"]
        limits.setdefault(actor,[s["tick"],s["tick"]])[1]=s["tick"]
        rites[actor,s["tick"]]=s["equippedBattlerites"]
        fields=s["fields"]
        if "IsTravelling" in fields:fields["travel"]=int(fields["IsTravelling"]=="True")
        if "IsUnHitable" in fields:fields["unhittable"]=int(fields["IsUnHitable"]=="True")
        if "AimDirection" in fields:fields["aimX"],fields["aimY"]=vector(fields["AimDirection"])
    at=actor_states(history,("x","y","Health","MaxRecoveryHealth","Energy","Team","travel","unhittable","aimX","aimY","CastingAbilityType","CastingAbilityCastTime"))
    cov=Coverage()
    clocks={t:ms for _,t,ms,_,_ in snapshots(f.read_bytes(),cov,registry)}
    if cov.failures:raise ValueError(cov.failures)
    result=[]
    selections=[]
    types=stock_types(registry)
    clap_wire=types.index(645715500)
    for claw in (o for o in objects if o["type"]==CLAWS[2]):
        fields=claw["samples"][0]["fields"]
        who=entity(fields.get("GrippedTarget"))
        owner=entity(fields["Owner"]);tick=claw["tick"]
        caster=at(owner,tick)
        enemies=[]
        for actor,(first,last) in limits.items():
            if first>tick or last<tick:continue
            pos=at(actor,tick)
            if pos["Team"]==caster["Team"] or pos["Health"]<=0 or pos.get("unhittable"):continue
            enemies.append(dict(actor=actor,champion=champion[actor],before=at(actor,tick-1),after=pos))
        # Releases that selected an orb or training dummy require that competing body in the room.
        if who in champion or not who or who==(0,0):
            guards=[start for actor,start,end in shields if start<=tick and (end is None or tick<end) and any(e["actor"]==actor for e in enemies)]
            selections.append(dict(recording=f.name,map=header["map"],tick=tick,caster=caster,
                guardStart=next(iter(guards),None),target=who if who in champion else None,enemies=enemies))
        if who not in champion:continue
        linked=[(o,o["samples"][0]["fields"]) for o in objects if o["tick"]==tick and o["samples"]]
        pull,pf=next((o,v) for o,v in linked if o["type"]==PULL and entity(v["Target"])==who)
        control,cf=next((o,v) for o,v in linked if o["type"]==CONTROL and entity(v["ObjectHit"])==who)
        debuffs=[o for o,v in linked if o["type"]==DEBUFF and entity(v["Target"])==who]
        concurrent=None
        pushes=[]
        for o in objects:
            if o["type"]==KNOCKBACK and o["tick"]<=pull["end"] and (o["end"] is None or o["end"]>tick):
                v=o["samples"][0]["fields"]
                if entity(v["Target"])==who:
                    pushes.append(dict(start=o["tick"],end=o["end"],owner=entity(v["Owner"]),ability=types[int(v["AbilityType"])],
                        endpoint=vector(v["TargetPosition"]),duration=float(v["Duration"])))
            if o["type"]!=THUNDERCLAP or not tick<=o["tick"]<=pull["end"]:continue
            v=o["samples"][0]["fields"]
            if entity(v["Owner"])!=who:continue
            onset=o["tick"]
            while (at(who,onset-1) or {}).get("CastingAbilityType")==clap_wire:onset-=1
            concurrent=dict(onset=onset,release=o["tick"],aim=vector(v["Direction"]),center=vector(v["TargetPosition"]))
        result.append(dict(recording=f.name,map=header["map"],tick=tick,owner=owner,target=who,champion=champion[who],
            casterBefore=at(owner,tick-1),caster=at(owner,tick),before=at(who,tick-1),aim=vector(cf["Direction"]),
            endpoint=vector(pf["TargetPosition"]),blend=float(pf["LerpFactor"]),duration=float(pf["Duration"]),
            controlEnd=control["end"],pullEnd=pull["end"],debuffEnds=[o["end"] for o in debuffs],
            controlStart=vector(cf["StartPosition"]),rites=rites[owner,max(t for a,t in rites if a==owner and t<=tick)],clap=concurrent,otherKnockbacks=pushes,
            removal=pull.get("removal"),track=[dict(tick=t,ms=clocks[t]-clocks[tick],casterX=at(owner,t)["x"],
                casterY=at(owner,t)["y"],**at(who,t)) for t in range(tick,pull["end"]+3)]))
    return result,selections


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("headers","registry","reader","actors","output"):p.add_argument(k,type=Path)
    a=p.parse_args()
    cases=[]
    selections=[]
    for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()):
        if h.get("version")==410 and h.get("teamSize") and THORN in h["championIds"]:
            pulls,targets=measure(h,a.registry,a.reader,a.actors)
            cases.extend(pulls);selections.extend(targets)
    if not cases:raise ValueError("No original champion pulls")
    a.output.write_text(json.dumps(dict(version=410,cases=cases,selections=selections),indent=2)+"\n",encoding="utf8")
