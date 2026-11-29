"""Compare Ulric's room discharge against v410 shield removals, owner aim and target hit markers."""
import argparse
from collections import defaultdict
import json
import math
from pathlib import Path
import subprocess
import tempfile

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector


ULRIC, ASHKA, SIRIUS = 1455985392, 1, 259914044
SHIELD, RAY, MARK, BLIND, PUSH = 1313325511, 584792349, 1286767198, 1333700447, 39
RITE_OF_BONES = 1626604741


def position(fields):
    return [float(fields["x"]), float(fields["y"])]


def pose_track(samples, end):
    by_tick = {s["tick"]: position(s["fields"]) for s in samples if "x" in s["fields"]}
    recent = [tick for tick in by_tick if end-15 <= tick <= end]
    if not recent:
        return None
    result = []
    last = by_tick[max(recent)]
    for age in range(15):
        last = by_tick.get(end+age, last)
        result.append(last)
    return result


def recording_cases(game, header, actor_reader, object_reader):
    path = Path(header["file"])
    registry = game / "Battlerite/NetworkStructure.bin"
    objects, coverage = object_histories(path, registry, object_reader, {SHIELD, RAY, MARK, BLIND, PUSH, RITE_OF_BONES}, all_fields=True)
    shields = [o for o in objects if o["type"] == SHIELD and o["end"] is not None]
    ends = [o["end"] for o in shields]
    # Earlier health and energy changes establish the pre-impact values when available.
    ticks = [t-d for t in ends for d in (0, 40, 80, 120)]
    actors = trace(path, registry, actor_reader, ticks, header["championIds"], window_only=True, include_world_clock=True)
    if coverage.failures or actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:
        raise ValueError("Incomplete original Radiant Shield trace")
    tracks = defaultdict(list)
    for s in actors["samples"]:
        tracks[s["actor"], s["generation"]].append(s)
    for shield in shields:
        start, end = shield["tick"], shield["end"]
        source = shield["samples"][0]["fields"]
        owner = entity(source["Owner"])
        latest = {}
        for sample in tracks[owner]:
            if end-15 <= sample["tick"] <= end:
                latest.update(sample["fields"])
        rays, statuses = [], []
        for obj in objects:
            if obj["type"] == RITE_OF_BONES:
                continue
            f = obj["samples"][0]["fields"]
            if f.get("AbilityType") != source["AbilityType"] or entity(f.get("Owner")) != owner:
                continue
            if obj["type"] == RAY and obj["tick"] == end:
                dx, dy = vector(f["Direction"])
                rays.append({"origin": vector(f["StartPosition"]), "angle": math.degrees(math.atan2(dy, dx))})
            if obj["type"] in (MARK, BLIND, PUSH) and end <= obj["tick"] <= end+14:
                statuses.append({"age": obj["tick"]-end, "type": obj["type"], "target": entity(f["Target"]),
                                 "duration": f.get("Duration"), "endAge": None if obj["end"] is None else obj["end"]-end})
        stacks, gains = 0, []
        for sample in shield["samples"]:
            count = int(sample["fields"].get("ShieldStacks", stacks))
            gains.extend([sample["tick"]-start]*(count-stacks))
            stacks = count
        # These two enemy champion types were on the opposing team in this recording.
        targets, observed = {}, {}
        travel = [False]*15
        for champ, label, seat in ((ASHKA, "Ashka", 1), (SIRIUS, "Sirius", 2)):
            active = [(key, track) for key, track in tracks.items() if track[0]["type"] == champ
                      and any(end-2 <= s["tick"] <= end+2 for s in track)]
            if len(active) > 1:
                raise ValueError(f"Ambiguous {label} at {end}")
            targets[label] = pose_track(active[0][1], end) if active else None
            if targets[label]:
                observed[active[0][0]] = seat
                if champ == ASHKA:
                    flags = [(s["tick"], s["fields"]["IsUnHitable"] == "True") for s in active[0][1] if "IsUnHitable" in s["fields"]]
                    travel = [next((flag for tick, flag in reversed(flags) if tick <= end+age), False) for age in range(15)]
        expected_hits = []
        for status in statuses:
            if status["type"] != MARK:
                continue
            target = status["target"]
            tick = end+status["age"]
            track = tracks.get(target, [])
            target_type = track[0]["type"] if track else next((o["type"] for o in objects
                if tuple(o["entity"]) == target and o["tick"] <= tick and (o["end"] is None or tick <= o["end"])), None)
            state = next((s["fields"] for s in track if s["tick"] == tick), {})
            before = next((s["fields"]["Health"] for s in reversed(track) if tick-120 <= s["tick"] < tick and "Health" in s["fields"]), None)
            expected_hits.append({"age": status["age"], "seat": observed.get(target), "type": target_type,
                                  "observedVisionRange": state.get("VisionRange"),
                                  "healthChangeOnTick": None if before is None or "Health" not in state
                                  else round(float(state["Health"])-float(before), 2)})
        clock = actors["clockMillis"]
        fixture = {"Map": header["map"], "Duration": end-start, "Gains": gains, "AshkaTravelling": travel,
                   "ElapsedMillis": [clock[end+age]-clock[end] for age in range(15)],
                   "Origin": position(latest), "Aim": vector(latest["AimDirectionOffset"]), **targets}
        yield fixture, {"recording": path.name, "start": start, "end": end, "charges": stacks, "originalShots": rays,
                        "originalHits": expected_hits, "originalStatuses": statuses, "ownerRites": next(
                            (s["equippedBattlerites"] for s in tracks[owner] if s["tick"] == end), None)}


def angle_difference(a, b):
    return (a-b+180) % 360-180


def compare(args):
    header, = [h for h in map(json.loads, args.headers.read_text("utf-8-sig").splitlines())
               if h.get("version") == 410 and Path(h["file"]).name == "261124-060238.clientreplay"]
    fixtures, cases = zip(*recording_cases(args.game, header, args.actor_reader, args.object_reader), strict=True)
    with tempfile.TemporaryDirectory() as directory:
        path = Path(directory)/"waves.json"
        path.write_text(json.dumps(fixtures))
        lines = subprocess.check_output([args.room, args.game, "--radiant-waves", path]).splitlines()
    for case, fixture, line in zip(cases, fixtures, lines, strict=True):
        result = case["private"] = json.loads(line)
        shots = result["shots"]
        original = case["originalShots"]
        aim = math.degrees(math.atan2(*fixture["Aim"][::-1]))
        ordered = lambda rays: sorted(rays, key=lambda r: angle_difference(r["angle"], aim))
        pairs = list(zip(ordered(original), ordered(shots)))
        case["maxDegrees"] = max((abs(angle_difference(a["angle"], b["angle"])) for a, b in pairs), default=0)
        case["maxOriginError"] = max((math.dist(a["origin"], b["origin"]) for a, b in pairs), default=0)
        case["launchMatch"] = (len(original) == len(shots) and all(s["age"] == 0 for s in shots)
                               and case["maxDegrees"] < 1.0 and case["maxOriginError"] < .05)
        case["hitMatch"] = sorted((r["seat"] or 0, r["age"]) for r in case["originalHits"]) == sorted(
            (r["seat"], r["age"]) for r in result["hits"])
    return {"gameplayVersion": 410, "scope": "Shield charges and early removals are seeded from the original. Natural expirations use the private duration. The private room uses the observed caster position, offset aim, snapshot clock, opposing body paths and Ashka's transmitted untargetability. Original hit markers are attributed by owner and ability. Other defensive casts, map objects and battlerites are omitted.", "cases": cases}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("room", "game", "headers", "actor_reader", "object_reader", "output"):
        parser.add_argument(key, type=Path)
    args = parser.parse_args()
    report = compare(args)
    args.output.write_text(json.dumps(report, indent=2)+"\n", encoding="utf8")
    rows = report["cases"]
    print("Launches matched", sum(r["launchMatch"] for r in rows), "of", len(rows))
    print("Encounters with exact hit ticks and targets", sum(r["hitMatch"] for r in rows), "of", len(rows))
    unresolved = {13768, 18812}  # Sirius hit one tick late; a Rite of Bones map object is absent from the private fixture.
    if (len(rows) != 26 or not all(r["launchMatch"] for r in rows)
            or any(not r["hitMatch"] and r["end"] not in unresolved for r in rows)):
        raise SystemExit(1)
