"""Index retail Healing Potion casts, allies at impact and Revitalize lifetimes."""
import argparse
import json
from collections import defaultdict
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import Coverage, snapshots, stock_wire
from trick_shot_impacts import actor_states

LUCIE, ABILITY, THROW, BUFF = 467463015, 1672526758, 1559217305, 23556941


def measure(replay, registry, reader, actors, champions):
    objects, coverage = object_histories(replay, registry, reader, {THROW, BUFF}, all_fields=True, precise_vectors=True)
    history = trace(replay, registry, actors, [], champions, full_history_types=champions)
    state = actor_states(history, ("Health", "MaxRecoveryHealth", "Energy", "Team", "x", "y", "CastingAbilityType"))
    tracks = defaultdict(dict)
    hero_type = {}
    unhittable = {}
    for row in history["samples"]:
        who = row["actor"], row["generation"]
        if "IsUnHitable" in row["fields"]:
            unhittable[who]=row["fields"]["IsUnHitable"]=="True"
        row["unhittable"]=unhittable.get(who)
        tracks[who][row["tick"]] = row
        hero_type[who] = row["type"]
    bounds = {who:(min(track), max(track)) for who, track in tracks.items()}
    wire = stock_wire(registry, ABILITY)
    frame_coverage = Coverage()
    clocks = {t:ms for _,t,ms,_,_ in snapshots(replay.read_bytes(),frame_coverage,registry)}
    if frame_coverage.failures:
        raise ValueError("Missing original world clocks")
    casts = []
    for obj in objects:
        if obj["type"] != THROW:
            continue
        start, end = obj["tick"], obj["end"]
        fields = obj["samples"][0]["fields"]
        owner = entity(fields["Owner"])
        onset = start
        while (state(owner,onset-1) or {}).get("CastingAbilityType") == wire:
            onset -= 1
        effects = []
        for buff in objects:
            if buff["type"] != BUFF or buff["tick"] != end:
                continue
            f = buff["samples"][0]["fields"]
            if entity(f["Owner"]) != owner or int(f["AbilityType"]) != wire:
                continue
            target = entity(f["Target"])
            changes = []
            for t in range(end,min(buff["end"] or end,end+130)+1):
                old, new = state(target,t-1), state(target,t)
                if old and new and old.get("Health") != new.get("Health"):
                    changes.append(dict(tick=t,delta=round(new["Health"]-old["Health"],2)))
            effects.append(dict(target=target,end=buff["end"],duration=float(f["Duration"]),healthChanges=changes))
        allies = []
        for who,(first,last) in bounds.items():
            if first<=end<=last:
                at = state(who,end)
                if at and at["Team"]==float(fields["Team"]):
                    flags=next((tracks[who][t]["unhittable"] for t in range(end,first-1,-1) if t in tracks[who]),None)
                    allies.append(dict(entity=who,champion=hero_type[who],before=state(who,end-1),after=at,
                                       unhittable=flags,positions=[[state(who,t)["x"],state(who,t)["y"]] for t in range(start-1,end+1)]))
        casts.append(dict(onset=onset,release=start,impact=end,owner=owner,rites=tracks[owner][start]["equippedBattlerites"],
                          origin=vector(fields["StartPosition"]),endpoint=vector(fields["TargetPosition"]),
                          lifetime=float(fields["LifeTime"]),millis=[clocks[t] for t in range(onset-1,end+1)],
                          allies=allies,effects=effects,
                          afterMillis=[clocks[t] for t in range(end+1,end+123) if t in clocks]))
    return dict(recording=replay.name,decodedSnapshots=coverage.decoded,casts=casts)


if __name__ == "__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","registry","reader","actors","output"):
        p.add_argument(name,type=Path)
    a=p.parse_args()
    headers=map(json.loads,a.headers.read_text("utf-8-sig").splitlines())
    records=[dict(measure(Path(h["file"]),a.registry,a.reader,a.actors,h["championIds"]),map=h["map"])
             for h in headers if h.get("version")==410 and LUCIE in h.get("championIds",[])]
    if not any(r["casts"] for r in records):
        raise ValueError("No original Healing Potion releases")
    a.output.write_text(json.dumps(dict(version=410,recordings=records),indent=2)+"\n")
