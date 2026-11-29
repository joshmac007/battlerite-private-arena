"""Reproduce the base v410 Molten Fist encounter against the recorded training dummy."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import tempfile

from cast_trace import trace
from compare_fireball import vector


def free_dashes(args, records, effects, early=False):
    fixtures, cases, skipped = [], [], []
    for record in records:
        for case in record["cases"]:
            if case["ability"] != 64240820 or case["removal"] or case["end"] is None:
                continue
            duration = case["end"]-case["release"]
            if (duration < 9) != early or duration > 9:
                continue
            reference = {"recording": record["recording"], "release": case["release"], "originalTravelTicks": duration, "rites": case["rites"]}
            if early:
                reference["originalShieldImpacts"] = effects[record["recording"], case["release"]]["sameTickDivineShieldImpacts"]
            poses = {s["age"]: s["fields"]["position"] for s in case["actor"]
                     if 0 <= s["age"] <= duration and "position" in s["fields"]}
            if 0 not in poses or duration not in poses:
                skipped.append(reference)
                continue
            endpoint = vector(case["initialState"]["TargetPosition"])
            fixtures.append({"Map": record["map"], "Origin": poses[0], "Endpoint": endpoint})
            cases.append((reference, poses))
    with tempfile.TemporaryDirectory() as temp:
        inputs = Path(temp) / "cases.json"
        inputs.write_text(json.dumps(fixtures))
        rows = subprocess.check_output([str(args.room), str(args.game), "--original-free-fists", str(inputs)]).splitlines()
    comparisons = []
    for (reference, poses), line in zip(cases, rows, strict=True):
        private = json.loads(line)
        errors = {i: math.dist(point, private["poses"][i]) for i, point in poses.items()}
        comparisons.append({**reference, "privateTravelTicks": private["duration"], "finalError": errors[reference["originalTravelTicks"]],
                            "maximumError": max(errors.values()), "firstAgeOver0.1": next((i for i,e in sorted(errors.items()) if e>.1), None)})
    return {"scope": "Original dashes without a hit removal payload. The private fixture uses the original map and starting pose, the base ability, and no defender in range. Shield impacts are observations from the original cast.",
            "cases": comparisons, "skippedWithoutBothEndpointPoses": skipped}


def compare(args):
    lines = subprocess.check_output([str(args.room), str(args.game), "--molten-fist"]).splitlines()
    sim = json.loads(lines[-1])
    name = "260623-093850.clientreplay"
    records = [r for r in json.loads(args.travel.read_bytes())["recordings"] if r["gameplayVersion"] == 410]
    record, = [r for r in records if r["recording"] == name]
    case, = [c for c in record["cases"] if c["release"] == sim["originalRelease"] and c["ability"] == 64240820 and c["rites"] == []]
    release = case["release"]
    retail = {"caster": {s["age"]: s["fields"]["position"] for s in case["actor"] if "position" in s["fields"]}}
    path, = [Path(h["file"]) for h in map(json.loads, args.headers.read_text("utf-8-sig").splitlines()) if Path(h["file"]).name == name]
    push, = case["knockbacksInWindow"]
    target = tuple(push["target"])
    dump = trace(path, args.game / "Battlerite/NetworkStructure.bin", args.dummy_reader, [case["end"]],
                 [402645651], window_only=True, full_history_actors=(target,))
    if dump["unparsedActorEntries"] or dump["unparsedWorldSnapshots"]:
        raise ValueError("Incomplete retail dummy trace")
    retail["target"] = {s["tick"] - release: [float(s["fields"][k]) for k in ("x", "y")]
                        for s in dump["samples"] if (s["actor"], s["generation"]) == target and "x" in s["fields"] and "y" in s["fields"]}
    poses = {s["age"]: s for s in sim["poses"]}
    comparisons = {}
    for actor, track in retail.items():
        samples = [{"age": age, "original": pos, "private": poses[age][actor],
                    "error": math.dist(pos, poses[age][actor])} for age, pos in track.items() if age in poses]
        if not samples:
            raise ValueError("Missing comparable poses for " + actor)
        comparisons[actor] = {"samples": samples, "maximumError": max(s["error"] for s in samples),
                              "firstErrorOver0.1": next((s["age"] for s in samples if s["error"] > .1), None)}
    effects = {(c["recording"], c["release"]): c for c in json.loads(args.effects.read_bytes())["cases"]}
    rebound, = [e for e in effects[name, release]["effectsOnRemoval"] if e["kind"] == "rebound"]
    observed_end = next(s["age"] for s in case["actor"] if s["age"] > 0 and s["fields"].get("IsTravelling") == "False")
    first_grounded = next(s["age"] for s in sim["poses"] if not s["travelling"])
    clocks = {"windup": [release-case["firstObservedCast"], sim["pressToRelease"]],
              "impact": [case["end"]-release, sim["impactAge"]], "endOfTravel": [observed_end, first_grounded]}
    return {"gameplayVersion": 410, "recording": name, "release": release, "map": record["map"], "rites": [],
            "scope": "Original caster and dummy poses at transmitted ticks, aligned at release. Private target has the dummy's 0.6 spell radius. Each clock lists original then private ticks. Position error uses arena units.",
            "clocks": clocks, "originalReboundRemovalAge": rebound["end"]-release, "positions": comparisons,
            "fullLengthTravel": free_dashes(args, records, effects), "earlyTravelEndings": free_dashes(args, records, effects, early=True)}


def regressions(report):
    for clock, (retail, private) in report["clocks"].items():
        if retail != private:
            yield f"Dummy encounter {clock}: expected {retail} ticks, got {private}"
    for actor, data in report["positions"].items():
        if data["firstErrorOver0.1"] is not None:
            yield f"Dummy encounter {actor} position diverged at release +{data['firstErrorOver0.1']}"
    cases = report["fullLengthTravel"]["cases"]
    if len(cases) < 17:
        yield f"Only {len(cases)} full-length travel cases compared; expected at least 17"
    for case in cases:
        label = f"{case['recording']} at tick {case['release']}"
        if case["privateTravelTicks"] != case["originalTravelTicks"]:
            yield f"{label} travel duration diverged"
        if case["firstAgeOver0.1"] is not None:
            yield f"{label} caster position diverged at release +{case['firstAgeOver0.1']}"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("room", "game", "headers", "travel", "effects", "dummy_reader", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    report = compare(args)
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print(report["clocks"], {actor: data["maximumError"] for actor, data in report["positions"].items()})
    failures = list(regressions(report))
    if failures:
        raise SystemExit("\n".join(failures))
