"""Extract Thorn's Q release, returning hand, pulls and Whiplash from original matches."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from freya_spring import TRAVEL as SPRING_TRAVEL
from lucie_toxic import orb_track, RITE_OF_BONES
from replay_world import snapshots, stock_wire, stock_types
from trick_shot_impacts import actor_states

THORN, ABILITY, HAND = 1463164578, 1104790984, 1326854118
IMMOBILIZE = 1652247682
WHIPLASH_ABILITY, BARBS = 967473878, 322727625
WHIPLASH, RECAST, PULL = 1283697503, 2103673506, 39


def encounters(header, registry, reader, actors):
    path = Path(header["file"])
    objects, coverage = object_histories(path, registry, reader, {HAND, PULL, RECAST, WHIPLASH, IMMOBILIZE, BARBS, RITE_OF_BONES, 1010504468, SPRING_TRAVEL},
                                         all_fields=True, precise_vectors=True)
    orbs = orb_track(objects)
    kinds = header["championIds"]
    hist = trace(path, registry, actors, [], kinds, full_history_types=kinds)
    champions, bounds, rites = {}, {}, {}
    for s in hist["samples"]:
        actor = s["actor"], s["generation"]
        champions[actor] = s["type"]
        bounds.setdefault(actor, [s["tick"], s["tick"]])[1] = s["tick"]
        if s["equippedBattlerites"] is not None:
            rites.setdefault(actor, {})[s["tick"]] = s["equippedBattlerites"]
        f = s["fields"]
        if "AimDirection" in f:
            f["aimX"], f["aimY"] = vector(f["AimDirection"])
        if "InputDirection" in f:
            f["moveX"], f["moveY"] = vector(f["InputDirection"])
        for key, label in (("IsUnHitable","unhittable"),("IsMovementImpaired","impaired"),
                           ("IsMovementControlled","controlled"),("IsTravelling","travelling")):
            if key in f:
                f[label] = int(f[key]=="True")
    state = actor_states(hist, ("x","y","Health","Energy","Shield","Team","unhittable","aimX","aimY","AimLength",
                                "CastingAbilityType","CastingAbilityCastTime","impaired","controlled","travelling",
                                "moveX","moveY"))
    clocks = {t:ms for _,t,ms,_,_ in snapshots(path.read_bytes(),registry=registry)}
    types = stock_types(registry)
    cases = []
    wire = stock_wire(registry, ABILITY)
    whip_wire = stock_wire(registry, WHIPLASH_ABILITY)
    for hand in (o for o in objects if o["type"]==HAND):
        release, end = hand["tick"], hand["end"]
        first = hand["samples"][0]["fields"]
        source = entity(first["Owner"])
        onset = release
        while (state(source,onset-1) or {}).get("CastingAbilityType")==wire:
            onset -= 1
        pulls, recasts, roots = [], [], []
        for obj in objects:
            if not release<=obj["tick"]<=end+65 or obj["type"]==HAND:continue
            f = obj["samples"][0]["fields"]
            if entity(f.get("Owner"))!=source:continue
            if obj["type"]==PULL and int(f["AbilityType"])==wire and obj["tick"]<=end:
                target = entity(f["Target"])
                pulls.append(dict(target=target,champion=champions.get(target),start=obj["tick"],end=obj["end"],
                                  destination=vector(f["TargetPosition"]),duration=float(f["Duration"])))
            if obj["type"]==IMMOBILIZE and obj["tick"]<=end and int(f["AbilityType"])==wire:
                target=entity(f["Target"])
                actions=[]
                if target in champions:
                    for tick in range(obj["tick"],obj["end"]):
                        actor=state(target,tick)
                        before=state(target,tick-1)
                        spell=int(actor.get("CastingAbilityType",0))
                        if spell and before.get("CastingAbilityType")!=spell:
                            actions.append(dict(tick=tick,ability=types[spell]))
                roots.append(dict(target=target,champion=champions.get(target),start=obj["tick"],end=obj["end"],
                                  startMillis=obj["millis"],endMillis=obj["endMillis"],duration=float(f["Duration"]),
                                  removal=obj.get("removal"),actions=actions))
            if obj["type"] in (RECAST,WHIPLASH):
                event=dict(type=obj["type"],start=obj["tick"],end=obj["end"],fields=f,removal=obj["removal"])
                if obj["type"]==WHIPLASH:
                    onset_whip=obj["tick"]
                    while (state(source,onset_whip-1) or {}).get("CastingAbilityType")==whip_wire:
                        onset_whip-=1
                    hits=[]
                    for effect in objects:
                        if effect["type"] not in (PULL,BARBS) or not obj["tick"]<=effect["tick"]<=obj["end"]:continue
                        detail=effect["samples"][0]["fields"]
                        if int(detail["AbilityType"])!=whip_wire or entity(detail["Owner"])!=source:continue
                        target=entity(detail["Target"])
                        hits.append(dict(type=effect["type"],start=effect["tick"],end=effect["end"],
                                         endpoint=vector(detail["TargetPosition"]) if "TargetPosition" in detail else None,
                                         target=target,champion=champions.get(target),fields=detail,removal=effect["removal"]))
                    event.update(onset=onset_whip,hits=hits)
                recasts.append(event)
        last = max([end+1]+[o["end"]+1 for o in pulls+roots+recasts if o["end"] is not None])
        actors_here = [a for a,(start,stop) in bounds.items() if start<=release<=stop]
        positions = [{"tick":s["tick"],"xy":vector(s["fields"]["Position"])} for s in hand["samples"] if "Position" in s["fields"]]
        guard=[]; springs=[]
        for obj in objects:
            if obj["type"] not in (1010504468,SPRING_TRAVEL) or obj["end"] is None or not onset<=obj["tick"]<=last:continue
            f=obj["samples"][0]["fields"];target=entity(f["Owner"]);t=obj["tick"]
            while (state(target,t-1) or {}).get("CastingAbilityType")==int(f["AbilityType"]):t-=1
            if obj["type"]==SPRING_TRAVEL:
                springs.append(dict(onset=t,start=obj["tick"],end=obj["end"],destination=vector(f["TargetPosition"]),direction=vector(f["Direction"])))
                continue
            guard.append(dict(onset=t,start=obj["tick"],end=obj["end"],champion=champions.get(target)))
        known_rites = [v for t,v in rites.get(source,{}).items() if t<=release]
        cases.append(dict(onset=onset,release=release,end=end,source=source,rites=known_rites[-1] if known_rites else None,
                          hand=positions,pulls=pulls,roots=roots,recasts=recasts,guards=guard,springs=springs,orbs=[orbs.get(t) for t in range(onset-1,last+1)],clock=[clocks[t] for t in range(onset-1,last+1)],
                          actors=[dict(entity=a,champion=champions[a],samples=[state(a,t) for t in range(onset-1,last+1)]) for a in actors_here]))
    return dict(recording=path.name,version=header["version"],map=header["map"],decoded=coverage.decoded,cases=cases)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","registry","reader","actors","output"):
        p.add_argument(key,type=Path)
    a=p.parse_args()
    result=[encounters(h,a.registry,a.reader,a.actors) for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())
            if h.get("version")==410 and THORN in h.get("championIds",[])]
    if not result:raise ValueError("No original v410 Thorn encounters")
    a.output.write_text(json.dumps(result,separators=(",",":"))+"\n",encoding="utf8")
