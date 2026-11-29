"""Collect Freya's Spring trajectories, targetability, landing buffs and overlapping pushes in v410."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from freya_storm_mace import FREYA, PUSH
from replay_world import Coverage, snapshots, stock_types, stock_wire
from trick_shot_impacts import actor_states

SPRING, TRAVEL, LANDING, LIGHTNING_SPEED = 717638893, 859341576, 1688825829, 2074278315
VAULT, VAULT_TRAVEL, VAULT_LANDING = 833467633, 1541276971, 162111521
SLOW, STATIC, SHIELD = 2046833332, 1714635524, 879400155


def measure(header, registry, reader, actors, vault=False):
    replay = Path(header["file"])
    ability, travel_type, landing_type = (VAULT, VAULT_TRAVEL, VAULT_LANDING) if vault else (SPRING, TRAVEL, LANDING)
    impact_event = 84456417
    kinds = {travel_type, landing_type, LIGHTNING_SPEED, PUSH, SLOW, STATIC, SHIELD}
    if vault:
        kinds.add(impact_event)
    objects, coverage = object_histories(replay, registry, reader, kinds,
                                         all_fields=True, precise_vectors=True)
    wire = stock_wire(registry, ability)
    types = stock_types(registry)
    heroes = list(set(header["championIds"]))
    hist = trace(replay, registry, actors, [], heroes, full_history_types=heroes)
    loadouts, champion_ids, deaths = {}, {}, {}
    flag_names = ("IsUnHitable", "IsTravelling", "IsMovementControlled", "IsCasting", "IsPostCasting")
    for row in hist["samples"]:
        f = row["fields"]
        who = row["actor"], row["generation"]
        champion_ids[who] = row["type"]
        if "DeathOwner" in f:
            deaths.setdefault(row["tick"], []).append(dict(target=who, champion=row["type"], owner=entity(f["DeathOwner"])))
        for key in flag_names:
            if key in f:
                f[key] = int(f[key] == "True")
        if row["equippedBattlerites"] is not None:
            loadouts.setdefault((row["actor"], row["generation"]), []).append((row["tick"], row["equippedBattlerites"]))
    state = actor_states(hist, ("x", "y", "Health", "Energy", "Shield", "MovementSpeed", "CastingAbilityType", "CastingAbilityCastTime", *flag_names))
    clock_coverage = Coverage()
    clocks = {t: ms for _, t, ms, _, _ in snapshots(replay.read_bytes(), clock_coverage, registry)}
    if clock_coverage.failures:
        raise ValueError("Incomplete Spring world clocks")
    cases = []
    for travel in (o for o in objects if o["type"] == travel_type):
        start, end = travel["tick"], travel["end"]
        fields = travel["samples"][0]["fields"]
        owner = entity(fields["Owner"])
        if end is None or int(fields["AbilityType"]) != wire:
            raise ValueError("Incomplete Spring travel")
        onset = start
        while (state(owner, onset - 1) or {}).get("CastingAbilityType") == wire:
            onset -= 1
        buffs, pushes = [], []
        for o in objects:
            f = o["samples"][0]["fields"]
            if entity(f.get("Target")) != owner:
                continue
            if o["type"] == PUSH and o["tick"] <= end and o["end"] is not None and o["end"] >= onset:
                pushes.append(dict(start=o["tick"], end=o["end"], wire=int(f["AbilityType"]), owner=entity(f["Owner"])))
            if o["type"] in (landing_type, LIGHTNING_SPEED) and start <= o["tick"] <= end + 1 and int(f["AbilityType"]) == wire:
                buffs.append(dict(type=o["type"], start=o["tick"], end=o["end"], removal=o.get("removal")))
        for buff in buffs:
            if buff["type"] != landing_type or buff["end"] is None:
                continue
            buff["coincidentPushes"] = []
            buff["effectsAtRemoval"] = []
            if vault:
                buff["impactEvents"] = []
                buff["deathsAtRemoval"] = [dict(**death, before=state(tuple(death["target"]), buff["end"]-1),
                                                after=state(tuple(death["target"]), buff["end"]))
                                           for death in deaths.get(buff["end"], [])]
            for o in objects:
                if o["tick"] != buff["end"]:
                    continue
                f = o["samples"][0]["fields"]
                if entity(f.get("Owner")) != owner:
                    continue
                if vault and o["type"] == impact_event:
                    target = entity(f["Target"])
                    buff["impactEvents"].append(dict(target=target, champion=champion_ids.get(target), effect=f["Effect"],
                        targetBefore=state(target,o["tick"]-1), targetAfter=state(target,o["tick"])))
                if o["type"] in (PUSH, SLOW, STATIC, SHIELD):
                    target = entity(f["Target"])
                    effect = dict(ability=types[int(f["AbilityType"])], target=target, duration=float(f["Duration"]))
                    detail = dict(**effect, type=o["type"], end=o["end"], removal=o.get("removal"), champion=champion_ids.get(target),
                        lifetimeMillis=clocks[o["end"]]-clocks[o["tick"]] if o["end"] in clocks else None,
                        targetBefore=state(target, o["tick"]-1), targetAfter=state(target, o["tick"]))
                    if vault and o["type"] == SLOW and o["end"] is not None:
                        detail["speeds"] = [dict(offsetMillis=clocks[t]-clocks[o["tick"]], speed=(state(target,t) or {}).get("MovementSpeed"))
                                            for t in range(o["tick"],o["end"]+1) if t in clocks]
                    buff["effectsAtRemoval"].append(detail)
                    if o["type"] == PUSH:
                        buff["coincidentPushes"].append(dict(**effect, endpoint=vector(f["TargetPosition"])))
        known = [rites for tick, rites in loadouts.get(owner, []) if tick <= start]
        last = max([end] + [b["end"] for b in buffs if b["end"] is not None])
        cases.append(dict(onset=onset, release=start, end=end, owner=owner, rites=known[-1] if known else None,
                          direction=vector(fields["Direction"]), destination=vector(fields["TargetPosition"]),
                          duration=float(fields["Duration"]), buffs=buffs, pushes=pushes, removal=travel.get("removal"),
                          samples=[dict(tick=t, millis=clocks[t], **(state(owner, t) or {}))
                                   for t in range(onset - 1, last + 2) if t in clocks]))
    return dict(recording=replay.name, map=header["map"], version=header["version"], decoded=coverage.decoded, cases=cases)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("headers", "registry", "reader", "actors", "output"):
        parser.add_argument(key, type=Path)
    parser.add_argument("--vault", action="store_true")
    args = parser.parse_args()
    headers = map(json.loads, args.headers.read_text("utf-8-sig").splitlines())
    records = [measure(h, args.registry, args.reader, args.actors, args.vault) for h in headers
               if h.get("version") == 410 and FREYA in h.get("championIds", ())]
    if not any(r["cases"] for r in records):
        raise ValueError("No original Spring releases")
    args.output.write_text(json.dumps(records, separators=(",", ":")) + "\n", encoding="utf8")
