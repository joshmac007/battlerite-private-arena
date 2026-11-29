"""Read original Dead Roots travel, trail, No Escape and snare refreshes."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from lucie_toxic import RITE_OF_BONES,orb_track,BOLT as TOXIC_BOLT
from thorn_burrow import THORN, FLYING, UNDERGROUND
from trick_shot_impacts import actor_states

ABILITY, TRAVEL, TRAIL, SNARE = 1086483653, 1198274961, 833934912, 37
EVENT=84456417
IMPACTS={"bbb13d165cb168b43a499d2620a331ad":"travel","56a7f93887e14e246a4c570b9c8e0064":"pulse","fa7c309261718d648aa6e65d03cac75c":"projectile"}


def measure(header,registry,readers):
    path=Path(header["file"])
    objs,cov=object_histories(path,registry,readers/"EntangleReadObjects.exe",{TRAVEL,TRAIL,UNDERGROUND,FLYING,SNARE,EVENT,RITE_OF_BONES,TOXIC_BOLT,1241403055},all_fields=True)
    wire=stock_wire(registry,ABILITY)
    sourced=[o for o in objs if o["samples"] and int(o["samples"][0]["fields"].get("AbilityType",0))==wire]
    casts=[o for o in sourced if o["type"]==TRAVEL]
    if not casts:return []
    orbs=orb_track(objs)
    kinds=header["championIds"]
    h=trace(path,registry,readers/"GraspCastTrace.exe",[],kinds,full_history_types=kinds)
    times={};actors={};loadouts={}
    for s in h["samples"]:
        actor=(s["actor"],s["generation"]);actors[actor]=s["type"]
        times[s["tick"]]=s["worldMillis"]
        if s["equippedBattlerites"] is not None:loadouts.setdefault(actor,[]).append((s["tick"],s["equippedBattlerites"]))
        for f in ("IsUnHitable","IsImmaterial","IsTravelling","IsMovementImpaired"):
            if f in s["fields"]:s["fields"][f]=int(s["fields"][f]=="True")
    state=actor_states(h,("Health","Shield","Energy","Team","x","y","MovementSpeed","CastingAbilityType","CastingAbilityCastTime","IsUnHitable","IsImmaterial","IsTravelling","IsMovementImpaired"))
    cases=[]
    for cast in casts:
        start,end=cast["tick"],cast["end"];f=cast["samples"][0]["fields"];owner=entity(f["Owner"])
        area,=[o for o in sourced if o["tick"]==start and o["type"]==TRAIL]
        af=area["samples"][0]["fields"];last=area["end"]
        group=[o for o in sourced if start<=o["tick"]<last and entity(o["samples"][0]["fields"]["Owner"])==owner]
        effects=[]
        for o in group:
            g=o["samples"][0]["fields"]
            if o["type"] in (TRAIL,TRAVEL):continue
            effects.append(dict(type=o["type"],start=o["tick"],end=o["end"],target=entity(g["Target"]),duration=float(g["Duration"]),
                                changes=[dict(tick=u["tick"],duration=float(u["fields"]["Duration"])) for u in o["samples"][1:] if "Duration" in u["fields"]],
                                removal=o.get("removal")))
        onset=start
        while (state(owner,onset-1) or {}).get("CastingAbilityType")==wire:onset-=1
        opponents={tuple(o["target"]) for o in effects if tuple(o["target"])!=owner}
        # Include misses as well as hits. A new generation can re-use an old actor index.
        for a in actors:
            if any(s["actor"]==a[0] and s["generation"]==a[1] and s["tick"]==start for s in h["samples"]):
                if state(a,start).get("Team")!=state(owner,start)["Team"]:opponents.add(a)
        def frames(a):return [dict(tick=t,ms=times[t],**(state(a,t) or {})) for t in range(onset-1,last+1)]
        def evasions(a):
            bywire={stock_wire(registry,k):k for k in (717638893,645715500)}
            result=[]
            for t in range(onset,last):
                s=state(a,t) or {};w=s.get("CastingAbilityType")
                if w not in bywire or (state(a,t-1) or {}).get("CastingAbilityType")==w:continue
                finish=next((k for k in range(t+3,last+1) if not state(a,k).get("IsUnHitable")),min(t+15,last))
                result.append(dict(tick=t,ability=bywire[w],dx=state(a,finish)["x"]-s["x"],dy=state(a,finish)["y"]-s["y"]))
            return result
        impacts=[dict(type=IMPACTS[v["Effect"]],tick=o["tick"],target=entity(v["Target"]),position=vector(v["Position"]) if "Position" in v else None)
                 for o in objs if o["type"]==EVENT and start<=o["tick"]<=last for v in [o["samples"][0]["fields"]]
                 if v.get("Effect") in IMPACTS and entity(v.get("Owner"))==owner]
        blocks=[]
        for bolt in objs:
            if bolt["type"] not in (TOXIC_BOLT,1241403055) or (bolt.get("removal") or {}).get(-1242974177)!=(6,tuple(area["entity"])):continue
            fbolt=bolt["samples"][0]["fields"];shooter=entity(fbolt["Owner"]);w=int(fbolt["AbilityType"])
            begin=bolt["tick"]
            while (state(shooter,begin-1) or {}).get("CastingAbilityType")==w:begin-=1
            blocks.append(dict(type=bolt["type"],onset=begin,start=bolt["tick"],end=bolt["end"],shooter=actors[shooter],direction=vector(fbolt["Direction"])))
        cases.append(dict(recording=path.name,map=header["map"],version=header["version"],decoded=cov.decoded,owner=owner,impacts=impacts,
                    rites=next((x for t,x in reversed(loadouts.get(owner,[])) if t<=start),[]),start=start,end=end,onset=onset,
                    areaEnd=last,origin=vector(af["StartPosition"]),destination=vector(f["TargetPosition"]),direction=vector(f["Direction"]),
                    areaPositions=[dict(tick=s["tick"],position=vector(s["fields"]["Position"])) for s in area["samples"] if "Position" in s["fields"]],
                    samples=frames(owner),effects=effects,blocks=blocks,orb=[orbs.get(t) for t in range(onset-1,last+1)],
                    enemies=[dict(actor=a,champion=actors[a],samples=frames(a),evasions=evasions(a)) for a in sorted(opponents) if a in actors]))
    return cases


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","registry","readers","output"):p.add_argument(name,type=Path)
    a=p.parse_args();cases=[]
    for header in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()):
        if header.get("version")==410 and THORN in header.get("championIds",[]):cases.extend(measure(header,a.registry,a.readers))
    if not cases:raise ValueError("No original Dead Roots encounters")
    a.output.write_text(json.dumps(cases,separators=(",",":"))+"\n",encoding="utf8")
