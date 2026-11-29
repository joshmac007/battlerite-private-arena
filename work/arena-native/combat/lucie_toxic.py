"""Read Toxic Bolt flight, contacts, recipient health and poison lifetimes from a native replay."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from lucie_potions import ABILITY as POTION, BUFF as REVITALIZE, LUCIE, THROW
from replay_world import Coverage, snapshots, stock_wire
from trick_shot_impacts import actor_states

ABILITY, BOLT, TOXIC = 417414898, 1708536024, 450504391
RITE_OF_BONES = 1626604741


def orb_track(objects):
    """Expand delta snapshots over each observable center orb lifetime."""
    track = {}
    for obj in objects:
        if obj["type"] != RITE_OF_BONES:
            continue
        updates = {s["tick"]: s["fields"] for s in obj["samples"]}
        position = health = None
        for tick in range(obj["tick"], obj["end"] or max(updates, default=obj["tick"])+1):
            fields = updates.get(tick, {})
            if "Position" in fields:
                position = vector(fields["Position"])
            if "Health" in fields:
                health = float(fields["Health"])
            if tick in track:
                raise ValueError(f"Overlapping center orbs at {tick}")
            track[tick] = dict(actor=obj["entity"], position=position, health=health)
    return track


def measure(replay, registry, reader, actors, champions):
    objects, _ = object_histories(replay,registry,reader,{BOLT,TOXIC,REVITALIZE,THROW,RITE_OF_BONES},all_fields=True,precise_vectors=True)
    orbs = orb_track(objects)
    hist = trace(replay,registry,actors,[],champions,full_history_types=champions)
    state = actor_states(hist,("Team","Energy","Shield","Health","x","y","CastingAbilityType","CastingAbilityCastTime"))
    tracks, hero_types, limits, unhittable = {}, {}, {}, {}
    for r in hist["samples"]:
        who = r["actor"],r["generation"]
        if "IsUnHitable" in r["fields"]:
            unhittable[who] = r["fields"]["IsUnHitable"]=="True"
        r["unhittable"] = unhittable.get(who)
        tracks.setdefault(who,{})[r["tick"]] = r
        hero_types[who] = r["type"]
    for who, track in tracks.items():
        limits[who] = min(track),max(track)
    cov = Coverage()
    clocks = {t:ms for _,t,ms,_,_ in snapshots(replay.read_bytes(),cov,registry)}
    if cov.failures:
        raise ValueError("Missing world clocks")
    wire = stock_wire(registry,ABILITY)
    potion_wire = stock_wire(registry,POTION)
    poisons = []
    for o in objects:
        if o["type"] != TOXIC:
            continue
        f = o["samples"][0]["fields"]
        target = entity(f["Target"])
        changes = []
        for t in range(o["tick"],(o["end"] or o["tick"])+1):
            before,after = state(target,t-1),state(target,t)
            if before and after and before.get("Health") != after.get("Health"):
                changes.append(dict(tick=t,delta=round(after["Health"]-before["Health"],2)))
        poisons.append(dict(target=target,owner=entity(f["Owner"]),applied=o["tick"],end=o["end"],
                            duration=float(f["Duration"]),removal=o.get("removal"),changes=changes))
    shots = []
    for o in objects:
        if o["type"] != BOLT:
            continue
        f = o["samples"][0]["fields"]
        start,end = o["tick"],o["end"]
        owner = entity(f["OriginalOwner"])
        changes = o.get("removal") or {}
        target = changes.get(-2094430326,(0,None))[1]
        windup = start
        while (state(owner,windup-1) or {}).get("CastingAbilityType") == wire:
            windup -= 1
        effects = [p for p in poisons if p["target"]==target and p["applied"]==end]
        enemies = []
        for who,(first,last) in limits.items():
            if not first<=start<=last or who==owner:
                continue
            at = state(who,start)
            if not at or at.get("Team")==float(f["Team"]) or at.get("Health",0)<=0:
                continue
            flags = [tracks[who][t] for t in tracks[who] if t<=start]
            excluded = []
            current = flags[-1]["unhittable"] if flags else None
            for t in range(start,end+1):
                if t in tracks[who]:
                    current=tracks[who][t]["unhittable"]
                excluded.append(current)
            enemies.append(dict(actor=who,champion=hero_types[who],unhittable=excluded,
                path=[[state(who,t)["x"],state(who,t)["y"]] for t in range(start,end+1)]))
        latest=max(t for t in tracks[owner] if t<=start)
        previous = [b for b in objects if b["type"]==REVITALIZE and b["tick"]<windup and b["end"] and end<b["end"]
                    and entity(b["samples"][0]["fields"]["Target"])==owner and entity(b["samples"][0]["fields"]["Owner"])==owner]
        prelude = None
        if previous:
            impact=previous[-1]["tick"]
            shot, = [s for s in objects if s["type"]==THROW and s["end"]==impact and entity(s["samples"][0]["fields"]["Owner"])==owner]
            sf=shot["samples"][0]["fields"]
            beginning=shot["tick"]
            while (state(owner,beginning-1) or {}).get("CastingAbilityType")==potion_wire:
                beginning-=1
            prelude=dict(impact=impact,onset=beginning,release=shot["tick"],origin=vector(sf["StartPosition"]),
                         endpoint=vector(sf["TargetPosition"]),millis=[clocks[t] for t in range(beginning-1,windup)])
        tail = max([end]+[p["end"] or end for p in effects])
        shots.append(dict(start=start,end=end,onset=windup,owner=owner,target=target,enemies=enemies,
            rites=tracks[owner][latest]["equippedBattlerites"],origin=vector(f["StartPosition"]),direction=vector(f["Direction"]),
            range=float(f["Range"]),caster=state(owner,start),before=state(target,end-1),after=state(target,end),selfPotion=prelude,
            orb=[orbs.get(t) for t in range(start-1,end+1)],
            elapsedAtOnset=(state(owner,windup) or {}).get("CastingAbilityCastTime"),removal=changes,effects=effects,
            millis=[clocks[t] for t in range(windup-1,tail+1)]))
    sequences=[]
    group=[]
    for shot in shots:
        if group and (group[-1]["owner"]!=shot["owner"] or clocks[shot["start"]]-clocks[group[-1]["start"]]>1020):
            if len(group)>1:sequences.append(group)
            group=[]
        group.append(shot)
    if len(group)>1:sequences.append(group)
    cadence=[dict(onset=g[0]["onset"], releases=[s["start"] for s in g],
                  millis=[clocks[t] for t in range(g[0]["onset"]-1,g[-1]["start"]+2)]) for g in sequences]
    return dict(recording=replay.name,shots=shots,cadence=cadence)


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for arg in ("headers","registry","reader","actors","output"):
        cli.add_argument(arg,type=Path)
    a=cli.parse_args()
    headers=map(json.loads,a.headers.read_text("utf-8-sig").splitlines())
    records=[dict(measure(Path(h["file"]),a.registry,a.reader,a.actors,h["championIds"]),map=h["map"])
             for h in headers if h.get("version")==410 and LUCIE in h.get("championIds",[])]
    count=sum(len(r["shots"]) for r in records)
    if not count:raise ValueError("No retail Toxic Bolt releases")
    a.output.write_text(json.dumps(dict(version=410,recordings=records),separators=(",",":"))+"\n")
    print(f"{count} Toxic Bolt releases")
