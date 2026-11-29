"""Compare a saved retail ricochet and exercise Zander's base piercing and reflection rules."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import tempfile


def positions(state):
    return [state["x"], state["y"]]


def estimated_heading(encoded):
    # Both unit-vector components are truncated toward zero by this wire field.
    # Intersect their angular intervals. Resolve an unknown sign on an axis to zero.
    x, y = map(abs, encoded)
    if x == 0 or y == 0:
        return [v/math.hypot(*encoded) for v in encoded]
    low = max(math.acos(min(1, x+.01)), math.asin(y))
    high = min(math.acos(x), math.asin(min(1, y+.01)))
    if low > high + 1e-7:
        raise ValueError(f"No unit vector in transmitted direction bins {encoded}")
    midpoint = (low + high)/2
    return [math.copysign(math.cos(midpoint), encoded[0]), math.copysign(math.sin(midpoint), encoded[1])]


def run_fixtures(room, game, fixtures):
    with tempfile.TemporaryDirectory() as directory:
        path = Path(directory) / "cases.json"
        path.write_text(json.dumps(fixtures), encoding="utf8")
        return [json.loads(line) for line in subprocess.check_output(
            [room, game, "--original-grand", path]).splitlines()]


def compare_flights(room, game, evidence):
    fixtures, cases, skipped = [], [], []
    for c in evidence["cases"]:
        reflected = any(t["owner"] != t["previousOwner"] for t in c["redirects"])
        if c["type"] != 1782236708 or reflected:
            skipped.append({"release":c["release"], "entity":c["entity"],
                            "reason":"illusion copy" if c["type"] != 1782236708 else "active opponent reflect required"})
            continue
        inputs = c["flightInputs"]
        opponents = inputs["opponents"]
        if len(opponents) != 2:
            raise ValueError(f"Missing 2v2 opponent tracks at {c['release']}")
        paths = [p["positions"] for p in opponents]
        aim = estimated_heading(c["direction"])
        source = [x - .5*d/math.hypot(*aim) for x, d in zip(c["origin"], aim)]
        bodies = [source, paths[0][0] or [40, 40], [40, 40], paths[1][0] or [40, 40]]
        fixture = dict(Map=evidence["map"], Bodies=bodies, Heading=aim, Bounce=982286593 in c["battlerites"],
                       OpponentPaths=paths)
        fixtures.extend((fixture, dict(fixture, Millis=inputs["millis"])))
        seats = {tuple(o["entity"]):i for o, i in zip(opponents, (1, 3))}
        cases.append({"release":c["release"], "expected":{
            "hits":[[h["tick"]-c["release"],seats.get(tuple(h["target"]))] for h in c["hits"]],
            "nearbyHealthChanges":[{"target":seats.get(tuple(h["target"])), "age":s["tick"]-c["release"],
                                    "before":s["before"],"after":s["after"]}
                                   for h in c["hits"] for s in h["nearbyObservedHealthChanges"]],
            "turns":[[t["tick"]-c["release"],t["origin"],t["direction"]] for t in c["redirects"]],
            "endAge":c["end"]-c["release"]}})
    results = iter(run_fixtures(room, game, fixtures))
    totals = {}
    for case in cases:
        expected = case["expected"]
        for mode in ("fixed30Hz","recordedClock"):
            r = next(results)
            flight = {"hits":[[h["age"],h["target"]] for h in r["hits"]],
                      "turns":[[t["age"],t["position"],t["heading"]] for t in r["turns"]],"endAge":r["endAge"]}
            case[mode] = flight
            tally = totals.setdefault(mode, {"casts":0,"exactHitSequences":0,"exactRemovalTicks":0,
                                             "exactTurnTicks":0,"turnPositionsWithin0_1":0,"turnsObserved":0})
            tally["casts"] += 1
            tally["exactHitSequences"] += flight["hits"] == expected["hits"]
            tally["exactRemovalTicks"] += flight["endAge"] == expected["endAge"]
            tally["exactTurnTicks"] += [t[0] for t in flight["turns"]] == [t[0] for t in expected["turns"]]
            tally["turnsObserved"] += len(expected["turns"])
            tally["turnPositionsWithin0_1"] += sum(math.dist(a[1],b[1]) <= .1 for a,b in zip(flight["turns"],expected["turns"]))
    measured = totals["recordedClock"]
    if measured["casts"] != 25 or measured["exactHitSequences"] < 24 or measured["exactRemovalTicks"] < 23:
        raise AssertionError(f"Original Grand Conjuration flight regression: {measured}")
    for case in cases:
        recorded, private = case["expected"]["turns"], case["recordedClock"]["turns"]
        if len(recorded) != len(private) or any(a[0] != b[0] or math.dist(a[1],b[1]) > .06
                                               or math.dist(a[2],b[2]) > .02 for a,b in zip(recorded, private)):
            raise AssertionError(f"Wall ricochet diverged at retail cast {case['release']}")
    return {"summary":totals,"cases":cases,"skipped":skipped,
            "scope":"Host casts originate from the transmitted projectile start. Aim is the midpoint of the unit-vector directions consistent with both transmitted components. Opponent positions and hitability come from the previous retail snapshot. Bodies use the shared 0.6 spell collision radius. Other simultaneous casts, summons and effects are omitted."}


def compare(room, game, evidence):
    cast = next(c for c in evidence["cases"] if c["release"] == 17200)
    victims = [positions(h["targetBefore"]) for h in cast["hits"]]
    encounter = [positions(cast["caster"]), victims[0], [-1, -5], victims[1]]
    lane = [[-3, 0], [1, 0], [0, 6], [3.5, 0]]
    def fixture(bodies, heading, bounce=False, guard=False):
        return dict(Map=evidence["map"], Bodies=bodies, Heading=heading, Bounce=bounce, Guard=guard)
    fixtures = [fixture(lane, [1, 0]), fixture(lane, [1, 0], guard=True),
                fixture(encounter, cast["direction"], bounce=True)]
    pierce, reflect, replay = run_fixtures(room, game, fixtures)

    assert [(h["target"], round(h["damage"], 1)) for h in pierce["hits"]] == [(1, 28), (3, 16.8)]
    assert pierce["energy"] == [16, 0, 0, 0] and pierce["range"] == 10 and not pierce["turns"]
    assert [h["target"] for h in reflect["hits"]] == [0] and reflect["hits"][0]["damage"] == 28
    assert reflect["energy"] == [0, 10, 0, 0] and reflect["ownerAtEnd"] == reflect["turns"][0]["owner"] == 1
    assert replay["range"] == cast["range"]
    expected_hits = [{"age": h["tick"] - cast["release"], "target": seat,
                      "damage": round(h["targetBefore"]["Health"] - h["targetAfter"]["Health"], 2)}
                     for seat, h in zip((1, 3), cast["hits"])]
    expected_turn, = cast["redirects"]
    differences = []
    for h in expected_hits:
        actual = next((a for a in replay["hits"] if a["target"] == h["target"]), None)
        if actual is None or actual["age"] != h["age"] or not math.isclose(actual["damage"], h["damage"]):
            differences.append({"age": min(h["age"], actual["age"]) if actual else h["age"],
                                "field": "hit", "retail": h, "private": actual})
    turn = {"age": expected_turn["tick"] - cast["release"], "heading": expected_turn["direction"],
            "position": expected_turn["origin"]}
    actual = next(iter(replay["turns"]), None)
    if not actual or actual["age"] != turn["age"] or any(
            math.dist(actual[k], turn[k]) > .03 for k in ("position", "heading")):
        differences.append({"age": min(turn["age"], actual["age"]) if actual else turn["age"],
                            "field": "wallRedirect", "retail": turn, "private": actual})
    end = cast["end"] - cast["release"]
    if end != replay["endAge"]:
        differences.append({"age": min(end, replay["endAge"]), "field": "removal", "retail": end, "private": replay["endAge"]})
    # Preserve the measured fidelity while retaining every remaining difference in the report.
    assert [h["target"] for h in replay["hits"]] == [h["target"] for h in expected_hits]
    for actual_hit, expected_hit in zip(replay["hits"], expected_hits):
        assert math.isclose(actual_hit["damage"], expected_hit["damage"])
        assert abs(actual_hit["age"] - expected_hit["age"]) <= 1
    assert replay["energy"] == [16, 0, 0, 0] and replay["ownerAtEnd"] == 0
    assert len(replay["turns"]) == 1 and actual["owner"] == 0
    assert math.dist(actual["heading"], turn["heading"]) < .02 and math.dist(actual["position"], turn["position"]) < .15
    assert abs(actual["age"] - turn["age"]) <= 1 and abs(replay["endAge"] - end) <= 1
    return {"recording": evidence["recording"], "gameplayVersion": evidence["gameplayVersion"],
            "retailRelease": cast["release"], "fixtures": fixtures, "openGround": pierce, "shieldReflect": reflect,
            "flightComparisons":compare_flights(room, game, evidence),
            "retailEncounter": {"private": replay, "expectedHits": expected_hits, "expectedRedirect": turn,
                                "expectedRemoval": end, "differences": sorted(differences, key=lambda d: d["age"])},
            "scope": "Targets are stationary Bakko stand-ins at the original pre-hit positions. Only Arcane Shenanigans is equipped. Aim uses the rounded replay heading."}


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("room", "game", "evidence", "output"):
        p.add_argument(name, type=Path)
    a = p.parse_args()
    result = compare(a.room, a.game, json.loads(a.evidence.read_bytes()))
    a.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf8")
    print("Piercing and shield reflection passed.", result["retailEncounter"]["differences"])
    print(result["flightComparisons"]["summary"])
