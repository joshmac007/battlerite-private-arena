"""Read the Thunderclap travel, landing effects and nearby players from v410 matches."""
import argparse
import json
from collections import defaultdict
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from freya_storm_mace import FREYA, STATIC, PUSH
from replay_world import Coverage, snapshots, stock_wire
from trick_shot_impacts import actor_states

CLAP, TRAVEL, SHIELD = 645715500, 988283489, 879400155
POTION, STIMULANT = 23556941, 1945632875


def measure(header, registry, reader, actors):
    replay = Path(header["file"])
    objects, coverage = object_histories(replay, registry, reader, {TRAVEL, STATIC, PUSH, SHIELD, POTION},
                                         all_fields=True, precise_vectors=True)
    casts = [o for o in objects if o["type"] == TRAVEL]
    wire = str(stock_wire(registry, CLAP))
    heroes = header["championIds"]
    history = trace(replay, registry, actors, [], heroes, full_history_types=heroes)
    state = actor_states(history, ("x", "y", "Health", "Shield", "Energy", "Team", "CastingAbilityType"))
    actors_by_id = defaultdict(dict)
    flags = defaultdict(dict)
    for row in history["samples"]:
        who = row["actor"], row["generation"]
        row["flags"] = flags[who] = {**flags[who], **{k: row["fields"][k] == "True"
            for k in ("IsUnHitable", "IsTravelling", "IsCasting", "IsPostCasting") if k in row["fields"]}}
        actors_by_id[who][row["tick"]] = row
    bounds = {who: (min(track), max(track)) for who, track in actors_by_id.items()}
    frame_coverage = Coverage()
    clocks = {t: ms for _, t, ms, _, _ in snapshots(replay.read_bytes(), frame_coverage, registry)}
    if frame_coverage.failures:
        raise ValueError("Incomplete world clock")
    rows = []
    for cast in casts:
        start, end = cast["tick"], cast["end"]
        f = cast["samples"][0]["fields"]
        owner = entity(f["Owner"])
        if f["AbilityType"] != wire or end is None:
            raise ValueError("Incomplete Thunderclap lifetime")
        effects = []
        for obj in objects:
            fields = obj["samples"][0]["fields"]
            if obj["type"] != TRAVEL and start <= obj["tick"] < end and fields["AbilityType"] == wire and entity(fields["Owner"]) == owner:
                effects.append(dict(type=obj["type"], tick=obj["tick"], target=entity(fields["Target"]),
                                    duration=float(fields["Duration"]), endpoint=fields.get("TargetPosition")))
        contact_ticks = {e["tick"] for e in effects}
        if len(contact_ticks) > 1:
            raise ValueError("Effects span multiple impact ticks")
        # For misses there is no observed contact tick. Sample geometry at the data-defined landing time.
        landing = next(iter(contact_ticks), start + round(30 * float(f["Duration"])))
        row = actors_by_id[owner][start]
        enemies = []
        for who, track in actors_by_id.items():
            s = state(who, landing)
            if not s or not bounds[who][0] <= landing <= bounds[who][1] or s["Team"] == float(f["Team"]) or s.get("Health", 0) <= 0:
                continue
            marked = any(o["type"] == STATIC and o["tick"] < landing and (o["end"] is None or o["end"] >= landing)
                         and entity(o["samples"][0]["fields"]["Target"]) == who for o in objects)
            enemies.append(dict(entity=who, champion=next(iter(track.values()))["type"], pose=s,
                                before=state(who, landing-1), marked=marked,
                                flags=track[landing]["flags"] if landing in track else None))
        onset = start
        # The cast type can persist into recovery. Only walk back across this ability's windup.
        while (actors_by_id[owner].get(onset-1, {}).get("flags", {}).get("IsCasting") and
               not actors_by_id[owner][onset-1]["flags"].get("IsPostCasting") and
               (state(owner, onset-1) or {}).get("CastingAbilityType") == int(wire)):
            onset -= 1
        shielded = any(o["type"] == SHIELD and o["tick"] < landing and (o["end"] is None or o["end"] >= landing)
                       and entity(o["samples"][0]["fields"]["Target"]) == owner for o in objects)
        stimulants = []
        for obj in objects:
            if obj["type"] != POTION or obj["tick"] >= landing or (obj["end"] is not None and obj["end"] < landing):
                continue
            potion = obj["samples"][0]["fields"]
            if entity(potion["Target"]) != owner:
                continue
            healer = entity(potion["Owner"])
            source = actors_by_id[healer].get(obj["tick"], {})
            if STIMULANT in (source.get("equippedBattlerites") or []):
                stimulants.append(dict(healer=healer, start=obj["tick"], end=obj["end"], rite=STIMULANT))
        owner_flags = {t: actors_by_id[owner][t]["flags"] for t in range(start, end+1) if t in actors_by_id[owner]}
        rows.append(dict(release=start, end=end, impact=next(iter(contact_ticks), None), onset=onset,
                         millis=[clocks[t] for t in range(onset-1, end+2)], owner=owner, rites=row["equippedBattlerites"],
                         origin=vector(f["TargetPosition"]), aim=vector(f["Direction"]), enemies=enemies, effects=effects,
                         ownerFlags=owner_flags, electricShieldAtPreviousTick=shielded, stimulant=stimulants,
                         casterBefore=state(owner, landing-1), casterAfter=state(owner, landing)))
    return dict(recording=replay.name, map=header["map"], decodedSnapshots=coverage.decoded, casts=rows)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    for arg in ("headers", "registry", "objects", "actors", "output"):
        cli.add_argument(arg, type=Path)
    args = cli.parse_args()
    headers = map(json.loads, args.headers.read_text("utf-8-sig").splitlines())
    records = [measure(h, args.registry, args.objects, args.actors) for h in headers
               if h.get("version") == 410 and FREYA in h.get("championIds", [])]
    if not any(r["casts"] for r in records):
        raise ValueError("No observed Thunderclaps")
    args.output.write_text(json.dumps(dict(version=410, recordings=records), indent=2) + "\n")
