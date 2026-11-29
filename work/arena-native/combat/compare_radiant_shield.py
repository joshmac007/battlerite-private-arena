"""Replay v410 Molten Fist against Ulric on the recorded map and defender path."""
import argparse
import json
import math
from collections import defaultdict
from pathlib import Path
import subprocess
import tempfile

from cast_trace import object_histories, trace
from compare_fireball import vector
from attributed_casts import entity


def shield_lifetimes(name, objects):
    waves = defaultdict(list)
    incoming = defaultdict(list)
    for obj in objects:
        fields = obj["samples"][0]["fields"]
        if obj["type"] == 584792349:
            waves[obj["tick"], entity(fields["Owner"])].append(fields)
        elif obj["type"] in (645237674, 417957450):
            incoming[obj["end"]].append(obj)
    for buff in objects:
        if buff["type"] != 1313325511 or buff["end"] is None:
            continue
        fields = buff["samples"][0]["fields"]
        owner = entity(fields["Owner"])
        shots = waves[buff["end"], owner]
        charge = 0
        impacts = []
        for s in buff["samples"]:
            new_charge = int(s["fields"].get("ShieldStacks", charge))
            if new_charge > charge:
                candidates = [{"entity": obj["entity"], "projectile": obj["type"], "release": obj["tick"]}
                              for obj in incoming[s["tick"]] if obj["samples"][0]["fields"].get("Team") != fields["Team"]]
                impacts.append({"tick": s["tick"], "charges": new_charge, "opposingFireballsEndingSameTick": candidates})
            charge = new_charge
        headings = [math.degrees(math.atan2(*vector(shot["Direction"])[::-1])) for shot in shots]
        yield {"recording": name, "owner": owner, "start": buff["tick"], "end": buff["end"], "chargesAtEnd": charge,
               "chargeIncreases": impacts, "projectilesOnEnd": len(shots), "headingsDegrees": headings}


def encounters(args, lifetimes):
    cases = json.loads(args.effects.read_bytes())["cases"]
    grouped = defaultdict(list)
    for case in cases:
        if case["version"] == 410 and case["sameTickDivineShieldImpacts"]:
            grouped[case["recording"]].append(case)
    paths = {Path(h["file"]).name: Path(h["file"]) for h in map(json.loads, args.headers.read_text("utf-8-sig").splitlines())}
    registry = args.game / "Battlerite/NetworkStructure.bin"
    for name, group in grouped.items():
        path = paths[name]
        ticks = [c["release"] for c in group]
        actors = trace(path, registry, args.actor_reader, ticks, [1, 1455985392], window_only=True)
        objects, coverage = object_histories(path, registry, args.object_reader, {1313325511, 584792349, 645237674, 417957450}, all_fields=True)
        lifetimes.extend(shield_lifetimes(name, objects))
        if coverage.failures or actors["unparsedActorEntries"] or actors["unparsedWorldSnapshots"]:
            raise ValueError("Incomplete shield or actor trace for " + name)
        tracks = defaultdict(dict)
        for s in actors["samples"]:
            tracks[s["actor"], s["generation"]][s["tick"]] = s
        for case in group:
            release, end = case["release"], case["end"]
            impact, = case["sameTickDivineShieldImpacts"]
            shield, = [s for s in objects if s["type"] == 1313325511 and s["entity"] == impact["shieldEntity"] and s["tick"] == impact["start"]]
            changes = {s["tick"]: int(s["fields"]["ShieldStacks"]) for s in shield["samples"] if "ShieldStacks" in s["fields"]}
            previous = max((tick for tick in changes if tick < end), default=None)
            before = changes.get(previous, 0)
            defender = tracks[tuple(impact["target"])]
            positions, facing = [], []
            last_aim = last_position = None
            for tick in range(release - 18, release + 16):
                fields = defender.get(tick, {}).get("fields", {})
                if "x" in fields:
                    last_position = [float(fields["x"]), float(fields["y"])]
                if "AimDirection" in fields:
                    last_aim = vector(fields["AimDirection"])
                if tick >= release:
                    if last_aim is None or last_position is None:
                        raise ValueError(f"Missing initial defender pose in {name} at {tick}")
                    positions.append(last_position)
                    facing.append(last_aim)
            origin = tracks[tuple(case["owner"])][release]["fields"]
            fixture = {"Map": case["map"], "Origin": [float(origin["x"]), float(origin["y"])],
                       "Endpoint": vector(case["dash"]["TargetPosition"]), "Defender": positions, "Facing": facing,
                       "Raise": shield["tick"] - release, "Lower": shield["end"] - release}
            expected = {"block": end-release, "land": end-release, "charges": changes[end]-before}
            for field, kind in (("pushes", "knockback"), ("rebounds", "rebound"), ("slows", "slow")):
                expected[field] = sum(e["kind"] == kind for e in case["effectsOnRemoval"])
            yield fixture, {"recording": name, "release": release, "shieldStacks": [before, changes[end]],
                            "casterRites": case["rites"], "defenderRites": defender[end]["equippedBattlerites"],
                            "expected": expected}


def compare(args):
    lifetimes = []
    inputs, cases = zip(*encounters(args, lifetimes), strict=True)
    # Use the facing reversal as a negative control with identical movement.
    controls = [{**case, "Reverse": True} for case in inputs]
    with tempfile.TemporaryDirectory() as directory:
        path = Path(directory) / "encounters.json"
        path.write_text(json.dumps([*inputs, *controls]))
        lines = subprocess.check_output([args.room, args.game, "--radiant-shield-fists", path]).splitlines()
    private = list(map(json.loads, lines))
    if len(private) != 2*len(cases):
        raise ValueError("Missing shield fixture output")
    for i, case in enumerate(cases):
        case["fixture"] = inputs[i]
        case["private"] = private[i]
        case["reverseFacing"] = private[len(cases)+i]
        case["differences"] = {k: [v, private[i][k]] for k, v in case["expected"].items() if private[i][k] != v}
    projectiles = subprocess.check_output([args.room, args.game, "--radiant-shield-projectiles"]).splitlines()
    return {"gameplayVersion": 410, "scope": "Original shield start and end are aligned. The room receives Q and E inputs and the defender follows the recorded positions and aim. Charge comparisons use the increment on contact. Other casts and equipped battlerite effects are excluded from the private fixture. Facing reversal and the projectile tests are private controls. Original discharge counts use same-owner, same-tick wave spawns; opposing Fireball removals are timing candidates only.",
            "cases": cases, "privateProjectileControls": list(map(json.loads, projectiles)), "originalShieldLifetimes": lifetimes}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("room", "game", "headers", "effects", "actor_reader", "object_reader", "output"):
        parser.add_argument(key, type=Path)
    args = parser.parse_args()
    report = compare(args)
    args.output.write_text(json.dumps(report, indent=2)+"\n", encoding="utf8")
    for case in report["cases"]:
        print(case["release"], case["differences"], "reverse-facing block", case["reverseFacing"]["block"])
    expected_releases = {("261124-060238.clientreplay", tick) for tick in (7929, 8915, 17960, 21961, 23601)}
    if (not expected_releases.issubset((c["recording"], c["release"]) for c in report["cases"])
            or any(c["differences"] or c["reverseFacing"]["block"] is not None for c in report["cases"])):
        raise SystemExit(1)
