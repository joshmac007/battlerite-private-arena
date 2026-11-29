"""Extract v410 Barbed Husk lifetimes and public health, shield and energy changes."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from replay_world import Coverage, snapshots, stock_wire
from trick_shot_impacts import actor_states

THORN, ABILITY, HUSK = 1463164578, 735405928, 988562417
IMPACT_EVENT, HUSK_IMPACT = 84456417, "d225e812f31f0a44b8e523e8a798b590"


def measure(header, registry, reader, actors):
    replay = Path(header["file"])
    objects, coverage = object_histories(replay, registry, reader, {HUSK, IMPACT_EVENT}, all_fields=True)
    husks = [o for o in objects if o["type"] == HUSK]
    cases = []
    record = dict(recording=replay.name, version=header["version"], map=header["map"],
                  matchType=header.get("matchType"), decodedSnapshots=coverage.decoded, cases=cases)
    if not husks:
        return record
    champions = set(header["championIds"])
    history = trace(replay, registry, actors, [], champions, full_history_types=champions)
    fields = ("Health", "Shield", "Energy", "CastingAbilityType", "Team", "x", "y")
    state = actor_states(history, fields)
    wire = stock_wire(registry, ABILITY)
    impact_ticks = {o["tick"] for o in objects if o["type"] == IMPACT_EVENT and
                    o["samples"][0]["fields"].get("Effect") == HUSK_IMPACT}
    rites, actor_types = {}, {}
    for row in history["samples"]:
        actor_types[row["actor"], row["generation"]] = row["type"]
        if row["equippedBattlerites"] is not None:
            rites.setdefault((row["actor"], row["generation"]), []).append((row["tick"], row["equippedBattlerites"]))
    live, active_at = set(), {}
    sweep = Coverage()
    for _, tick, _, removed, changes in snapshots(replay.read_bytes(), sweep, registry):
        for index, generation, _ in removed:
            live.discard((index, generation))
        for index, generation, kind, _ in changes:
            if kind and (index, generation) in actor_types:
                live.add((index, generation))
        if tick in impact_ticks:
            active_at[tick] = live.copy()
    if sweep.failures or impact_ticks - active_at.keys():
        raise ValueError("Barbed Husk impact actor coverage is incomplete")
    for obj in husks:
        f = obj["samples"][0]["fields"]
        start, end = obj["tick"], obj["end"]
        owner, target = entity(f["Owner"]), entity(f["Target"])
        if int(f["AbilityType"]) != wire or actor_types.get(owner) != THORN:
            raise ValueError(f"Unexpected Barbed Husk source at {start}")
        onset = start
        while (state(owner, onset - 1) or {}).get("CastingAbilityType") == wire:
            onset -= 1
        case = dict(start=start, end=end, firstPublicCastTick=onset, owner=owner, target=target,
                    equippedRites=next((r for t,r in reversed(rites.get(owner, [])) if t<=start), None),
                    authoredDuration=f.get("Duration"), removal=obj.get("removal"),
                    elapsedMillis=obj["endMillis"]-obj["millis"] if end is not None else None)
        case["ownerBefore"] = state(owner, start-1)
        case["ownerAtRelease"] = state(owner, start)
        case["targetBefore"] = state(target, start-1)
        case["targetChanges"] = []
        case["impactEffects"] = []
        for event in objects:
            t = event["tick"]
            if event["type"] != IMPACT_EVENT or t < start or (end is not None and t > end):
                continue
            impact = event["samples"][0]["fields"]
            if impact.get("Effect") != HUSK_IMPACT or entity(impact.get("Target")) != target or entity(impact.get("Owner")) != owner:
                continue
            nearby = []
            center = state(target, t)
            for actor in sorted(active_at[t]):
                champion = actor_types[actor]
                before, after = state(actor, t-1), state(actor, t)
                if actor == target or not before or not after or before.get("Health", 0) <= 0:
                    continue
                if not all(k in s for s in (center, after) for k in ("x", "y")):
                    continue
                distance = ((after["x"]-center["x"])**2 + (after["y"]-center["y"])**2)**.5
                # Keep a margin outside the declared 4-unit radius to test collision radii.
                if distance <= 6:
                    nearby.append(dict(actor=actor, champion=champion, team=after.get("Team"),
                                       distance=distance, healthBefore=before.get("Health"), healthAfter=after.get("Health"),
                                       shieldBefore=before.get("Shield"), shieldAfter=after.get("Shield")))
            case["impactEffects"].append(dict(tick=t, effect=HUSK_IMPACT, nearby=nearby))
        last = case["targetBefore"] or {}
        for tick in range(start, (end if end is not None else obj["samples"][-1]["tick"])+1):
            current = state(target, tick) or {}
            if tick in (start, end) or any(current.get(k)!=last.get(k) for k in ("Health", "Shield")):
                case["targetChanges"].append(dict(tick=tick, **current))
            last = current
        cases.append(case)
    return record


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("headers", "registry", "reader", "actors", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    headers = map(json.loads, args.headers.read_text(encoding="utf-8-sig").splitlines())
    records = [measure(h, args.registry, args.reader, args.actors) for h in headers
               if h.get("version") == 410 and THORN in h.get("championIds", ())]
    if not any(r["cases"] for r in records):
        raise ValueError("No original v410 Barbed Husk buffs found")
    args.output.write_text(json.dumps(records, indent=2)+"\n", encoding="utf8")
