"""Measure Riposte windows and both pulses using the recording's own network schema."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from raigon_parry import ABILITY as PARRY_ABILITY, PARRY, RAIGON, STUN
from replay_world import Coverage, resolved_snapshots, stock_types
from trick_shot_impacts import actor_states

RECAST, SPIN, WINDOW = 1559815548, 1956698054, 2103673506
BULWARK = 1447505334
ELECTRIC_SHIELD, KNOCKBACK = 1010504468, 39


def measure(header, registry, reader, actors):
    replay = Path(header["file"])
    objects, coverage = object_histories(replay, registry, reader, {PARRY,SPIN,WINDOW,STUN,BULWARK,ELECTRIC_SHIELD,KNOCKBACK}, all_fields=True)
    types = stock_types(registry)
    def first(o): return o["samples"][0]["fields"]
    def owner(o): return entity(first(o)["Owner"])
    def attributed(o, ability): return types[int(first(o)["AbilityType"])] == ability
    windows = [o for o in objects if o["type"] == WINDOW and attributed(o,PARRY_ABILITY)
               and types[int(first(o)["RecastAbility"])] == RECAST]
    spins = [o for o in objects if o["type"] == SPIN and attributed(o,RECAST)]
    stuns = [o for o in objects if o["type"] == STUN and attributed(o,RECAST)]
    guards = [o for o in objects if o["type"] == BULWARK]
    guard_abilities = {first(b)["AbilityType"] for b in guards}
    returned_stuns = [o for o in objects if o["type"] == STUN and first(o).get("AbilityType") in guard_abilities]
    electric_shields = [o for o in objects if o["type"] == ELECTRIC_SHIELD]
    shield_abilities = {first(o)["AbilityType"] for o in electric_shields}
    shield_pushes = [o for o in objects if o["type"] == KNOCKBACK and first(o).get("AbilityType") in shield_abilities]
    states = None
    rosters={}
    if spins:
        champs=header["championIds"]
        obs=trace(replay,registry,actors,[],champs,full_history_types=champs)
        flags={"IsUnHitable":"unhitable","IsImmaterial":"immaterial","IsInvulnerable":"invulnerable","IsUntargetable":"untargetable","IsTravelling":"travelling"}
        for sample in obs["samples"]:
            f=sample["fields"]
            for field,name in flags.items():
                if field in f:f[name]=int(f[field]=="True")
            if "AimDirection" in f:f["aimX"],f["aimY"]=vector(f["AimDirection"])
        states=actor_states(obs,("x","y","Health","Shield","Team","Energy","aimX","aimY",*flags.values()))
        pulse_ticks={t for s in spins for t in (s["tick"]+1,s["end"])}
        live={}
        for _,t,_,removed,changed in resolved_snapshots(replay.read_bytes(),Coverage(),registry):
            for i,g,_ in removed:live.pop((i,g),None)
            for i,g,w,_ in changed:
                if w and types[w] in champs:live[i,g]=types[w]
            if t in pulse_ticks:rosters[t]=dict(live)
    cases=[]
    for g in (o for o in objects if o["type"]==PARRY):
        guard_start,end,key=g["tick"],g["end"],owner(g)
        ws=[w for w in windows if owner(w)==key and guard_start<=w["tick"]<=end]
        ss=[s for s in spins if owner(s)==key and any(w["tick"]<=s["tick"]<=w["end"] for w in ws)]
        if len(ss)>1:raise ValueError("Multiple Ripostes from the same Parry")
        result=None
        if ss:
            s,=ss
            hits=[]
            for z in stuns:
                if owner(z)!=key or not s["tick"]<=z["tick"]<=s["end"]:continue
                target=entity(first(z)["Target"])
                hits.append(dict(tick=z["tick"],target=target,duration=float(first(z)["Duration"]),
                                 caster=states(key,z["tick"]),before=states(target,z["tick"]-1),after=states(target,z["tick"])))
            pulses=[]
            for t in (s["tick"]+1,s["end"]):
                caster=states(key,t)
                enemies=[]
                for k,kind in rosters[t].items():
                    before,after=states(k,t-1),states(k,t)
                    if before and after and before.get("Team")!=caster["Team"] and before.get("Health",0)>0:
                        guarding=any(owner(b)==k and b["tick"]<=t and (b["end"] is None or t<b["end"]) for b in guards)
                        electric=any(owner(b)==k and b["tick"]<=t and (b["end"] is None or t<b["end"]) for b in electric_shields)
                        returned=[float(first(z)["Duration"]) for z in returned_stuns if z["tick"]==t and owner(z)==k and entity(first(z)["Target"])==key]
                        enemies.append(dict(id=k,kind=kind,before=before,after=after,bulwark=guarding,electricShield=electric,returnedStuns=returned))
                pulses.append(dict(tick=t,caster=caster,casterBefore=states(key,t-1),enemies=enemies))
            counters=[dict(tick=o["tick"],owner=owner(o)) for o in shield_pushes if s["tick"]<=o["tick"]<=s["end"] and entity(first(o)["Target"])==key]
            result=dict(start=s["tick"],end=s["end"],millis=s["millis"],endMillis=s["endMillis"],hits=hits,pulses=pulses,electricShieldKnockbacks=counters)
        cases.append(dict(start=guard_start,end=end,owner=key,windows=[dict(start=w["tick"],end=w["end"],
                    elapsedMs=w["millis"]-g["millis"],duration=float(first(w)["Duration"]),slot=int(first(w)["RecastSlotId"])) for w in ws],spin=result))
    if len(spins)!=sum(c["spin"] is not None for c in cases):raise ValueError("Unattributed Riposte")
    return dict(recording=replay.name,version=header["version"],map=header["map"],decodedSnapshots=coverage.decoded,cases=cases)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("headers","game","reader","actors","output"):parser.add_argument(arg,type=Path)
    a=parser.parse_args()
    records=[]
    for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()):
        if h.get("version") not in (409,410) or RAIGON not in h.get("championIds",[]):continue
        folder="Old/409" if h["version"]==409 else "Battlerite"
        records.append(measure(h,a.game/folder/"NetworkStructure.bin",a.reader,a.actors))
    a.output.write_text(json.dumps(dict(recordings=records),indent=2)+"\n")
    print([(r["version"],sum(c["spin"] is not None for c in r["cases"])) for r in records])
