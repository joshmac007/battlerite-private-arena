"""Compare v410 Hammer of Justice contacts and stuns at the recorded release poses."""
import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
import re
import subprocess
import tempfile

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import Coverage, resolved_snapshots, stock_types


SWINGS = {7318554: 850881741, 1712573697: 2014529482, 290039574: 314427992}
STUN, FAVOR = 34, 1558748051
ULRIC, SIRIUS, ASHKA = 1455985392, 259914044, 1


def identify_targets(path, registry, cases):
    """Resolve generation-qualified hit lists, including objects removed on the release tick."""
    at_tick = defaultdict(list)
    for case in cases:
        at_tick[case["release"]].append(case)
    last = max(at_tick)
    types, live = stock_types(registry), {}
    coverage = Coverage()
    for _, tick, _, removed, changes in resolved_snapshots(path.read_bytes(), coverage, registry):
        if tick > last:
            break
        ended = {(i, g): live.pop((i, g), None) for i, g, _ in removed}
        for i, g, wire, _ in changes:
            if wire:
                live[i, g] = types[wire]
        for case in at_tick.get(tick, ()):
            case["targetTypes"] = [live.get(k, ended.get(k)) for k in case["targetEntities"]]
    if coverage.failures or any("targetTypes" not in c for c in cases):
        raise ValueError("Original hit-list lookup missed a snapshot")


def encounter(swing, objects, samples, map_id):
    tick = swing["tick"]
    fields = swing["samples"][0]["fields"]
    owner = entity(fields["Owner"])
    window = [s for s in samples if tick-17 <= s["tick"] <= tick]
    states = defaultdict(dict)
    types = {}
    for s in window:
        key = s["actor"], s["generation"]
        states[key].update(s["fields"])
        types[key] = s["type"]
    source = states[owner]
    fixture = {"Map": map_id, "Ability": SWINGS[swing["type"]],
               "Origin": [float(source["x"]), float(source["y"])], "Aim": vector(source["AimDirectionOffset"])}
    seats = {}
    for seat, champ, name in ((1, SIRIUS, "Sirius"), (2, ASHKA, "Ashka")):
        bodies = [k for k in states if types.get(k) == champ and "x" in states[k]]
        if len(bodies) > 1:
            raise ValueError(f"Ambiguous {name} at {tick}")
        fixture[name] = None
        if bodies:
            key, = bodies
            seats[key] = seat
            fixture[name] = [float(states[key]["x"]), float(states[key]["y"])]
    raw_targets = fields["TargetsHit"]
    ids = [entity(ref) for ref in re.findall(r"\{[^}]+\}", raw_targets)]
    if raw_targets and (not ids or None in ids):
        raise ValueError(f"Incomplete target list at {tick}: {raw_targets}")
    stuns = []
    favored = False
    for obj in objects:
        f = obj["samples"][0]["fields"]
        if obj["type"] == FAVOR and entity(f["Target"]) == owner:
            favored |= obj["tick"] <= tick and (obj["end"] is None or tick < obj["end"])
        if (obj["tick"] == tick and obj["type"] == STUN and entity(f.get("Owner")) == owner
                and f.get("AbilityType") == fields["AbilityType"]):
            stuns.append({"target": seats.get(entity(f["Target"])), "seconds": float(f["Duration"])})
    actor = [s for s in window if (s["actor"], s["generation"]) == owner]
    cast_flags = [s["tick"] for s in actor if s["fields"].get("CastingAbilityType") == fields["AbilityType"]
                  and s["fields"].get("IsCasting") == "True"]
    # Count only transitions with an earlier idle or different cast in the same window.
    first_flag = min(cast_flags, default=None)
    if first_flag is not None and not any(s["tick"] < first_flag and (
            s["fields"].get("IsCasting") == "False" or
            s["fields"].get("CastingAbilityType") not in (None, fields["AbilityType"])) for s in actor):
        first_flag = None
    fixture["Enchanted"] = 702513788 in (actor[-1]["equippedBattlerites"] or ())
    fixture["Favor"] = favored
    fixture["AshkaAvoiding"] = any(states[key].get("IsUnHitable") == "True" for key in seats if seats[key] == 2)
    return fixture, {"release": tick, "ability": fixture["Ability"], "owner": owner,
                     "rites": actor[-1]["equippedBattlerites"], "favor": favored,
                     "targetEntities": ids, "targetSeats": [seats.get(k) for k in ids],
                     "originalStuns": stuns, "firstOriginalCastFlag": first_flag, "bothEnemyPosesAvailable": len(seats) == 2}


def compare(args):
    header, = [h for h in map(json.loads, args.headers.read_text("utf-8-sig").splitlines())
               if h.get("version") == 410 and Path(h["file"]).name == "261124-060238.clientreplay"]
    path = Path(header["file"])
    registry = args.game/"Battlerite/NetworkStructure.bin"
    objects, _ = object_histories(path, registry, args.object_reader, set(SWINGS) | {STUN, FAVOR}, all_fields=True)
    swings = [o for o in objects if o["type"] in SWINGS]
    actors = trace(path, registry, args.actor_reader, [s["tick"] for s in swings], header["championIds"], window_only=True)
    if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:
        raise ValueError("Incomplete original hammer snapshot coverage")
    fixtures, cases = zip(*(encounter(s, objects, actors["samples"], header["map"]) for s in swings))
    identify_targets(path, registry, cases)
    with tempfile.TemporaryDirectory() as temp:
        fixture_file = Path(temp)/"hammers.json"
        fixture_file.write_text(json.dumps(fixtures))
        lines = subprocess.check_output([args.room, args.game, "--original-hammers", fixture_file]).splitlines()
    for case, fixture, line in zip(cases, fixtures, lines, strict=True):
        private = json.loads(line)
        case.update(fixture=fixture, private=private)
        comparable = case["bothEnemyPosesAvailable"] and None not in case["targetSeats"]
        case["hitMatch"] = sorted(case["targetSeats"]) == sorted(private["hits"]) if comparable else None
        case["stunMatch"] = (sorted(case["originalStuns"], key=lambda s: s["target"]) ==
                             sorted(private["stuns"], key=lambda s: s["target"])) if (
            comparable and all(s["target"] is not None for s in case["originalStuns"])) else None
    summary = {k: dict(Counter("unknown" if r[k] is None else "match" if r[k] else "different" for r in cases))
               for k in ("hitMatch", "stunMatch")}
    return {"gameplayVersion": 410, "recording": path.name, "summary": summary,
            "scope": "Observed release position and offset aim. Opponents are stationary during the private cast. Sirius is represented by his retail spell radius. Both enemy poses and all target identities are required for a scored case. Favor is seeded from the recorded status lifetime. Enchanted Weapon uses Ulric's observed loadout. Ashka's transmitted untargetability in the release window drives her private travel flag. Map objects and other defensive casts are omitted. Cast variants are selected by ordinary input before each encounter. Windup, damage and energy are private observations.",
            "cases": cases}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("room", "game", "headers", "actor_reader", "object_reader", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    report = compare(args)
    args.output.write_text(json.dumps(report, indent=2)+"\n", encoding="utf8")
    print(len(report["cases"]), "hammer releases", report["summary"])
    cases = report["cases"]
    for field, unresolved in (("hitMatch", {11710, 13511, 13808, 20674, 20696}), ("stunMatch", {11235})):
        different = {r["release"] for r in cases if r[field] is False}
        if different-unresolved or sum(r[field] is not None for r in cases) < 78:
            raise SystemExit(f"{field} lost coverage or differs on new releases: {sorted(different-unresolved)}")
    if len(cases) != 113 or sum(r["favor"] and r["originalStuns"] == r["private"]["stuns"] and
                               any(s["seconds"] == .7 for s in r["originalStuns"]) for r in cases) != 4:
        raise SystemExit("Missing original swings or extended stuns")
