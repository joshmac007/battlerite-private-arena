"""Verify Thorn's two Q casts, one Whiplash recast and its owner HUD in a native drill."""
import argparse
import csv
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from thorn_clutch import ABILITY, BARBS, HAND, PULL, RECAST, WHIPLASH, WHIPLASH_ABILITY
from trick_shot_impacts import actor_states

THORN = (214, 1)
TARGETS = {(200, 1), (212, 1)}


def check(condition, message):
    if not condition:
        raise ValueError(message)


def events(replay, registry, readers, moving_target):
    objects, coverage = object_histories(replay, registry, readers / "EntangleReadObjects.exe",
                                         {HAND, RECAST, WHIPLASH, PULL, BARBS}, all_fields=True)
    by_type = lambda kind: [o for o in objects if o["type"] == kind]
    fields = lambda o: o["samples"][0]["fields"]
    # The Spring drill adds a Bash knockback after Thorn's second pull.
    objects = [o for o in objects if o["type"] != PULL or entity(fields(o)["Owner"]) == THORN]
    check(all(entity(fields(o)["Owner"]) == THORN for o in objects), "Unexpected owner")
    first, second = by_type(HAND)
    used, unused = by_type(RECAST)
    spin, = by_type(WHIPLASH)
    start = spin["tick"]
    offsets = (1, 4, 8)
    ticks = [start + offset for offset in offsets]
    check(used["end"] == start + 3 and unused["end"] == unused["tick"] + 60, "Window lifetime")
    check(all(o["removal"] == {983730920: (1, 1)} for o in (used, unused)), "Window removal")
    check(spin["end"] == ticks[-1] and spin["removal"] == {-1711836732: (1, 1)}, "Spin lifetime")
    base, recast = [stock_wire(registry, ability) for ability in (ABILITY, WHIPLASH_ABILITY)]
    for hand, window in ((first, used), (second, unused)):
        pulls = [o for o in by_type(PULL) if hand["tick"] <= o["tick"] <= hand["end"]
                 and int(fields(o)["AbilityType"]) == base]
        check({entity(fields(o)["Target"]) for o in pulls} == TARGETS, "Missing Clutch target")
        check(min(o["tick"] for o in pulls) == window["tick"], "Recast failed to open on first hit")
    kinds = [467463015, 1606711539, 1463164578]
    state = actor_states(trace(replay, registry, readers / "GraspCastTrace.exe", [], kinds, full_history_types=kinds),
                         ("Health", "x", "y"))
    def position(actor, tick):
        p = state(actor, tick)
        return complex(p["x"], p["y"])

    endpoint_errors = []
    damage = {}
    for target in sorted(TARGETS):
        for kind in (PULL, BARBS):
            hits = [o for o in by_type(kind) if int(fields(o)["AbilityType"]) == recast
                    and entity(fields(o)["Target"]) == target]
            check([o["tick"] for o in hits] == ticks, "Whiplash pulse timing")
            if kind == PULL:
                for hit in hits:
                    tick = hit["tick"]
                    start_pos = position(target, tick)
                    radial = start_pos - position(THORN, tick)
                    input_offset = .175 if moving_target and target == (212, 1) else 0
                    expected = start_pos + .35 * radial / abs(radial) + input_offset
                    actual = complex(*vector(fields(hit)["TargetPosition"]))
                    error = abs(actual - expected)
                    check(error < .012, "Knockback endpoint disagrees with target's movement input")
                    endpoint_errors.append(error)
            if kind == BARBS:
                for old, new in zip(hits, hits[1:]):
                    check(old["end"] == new["tick"] and old["removal"] ==
                          {-103042966: (1, 1), 236468642: (6, tuple(new["entity"]))}, "Barbs refresh")
                check(hits[-1]["end"] == ticks[-1] + 120 and hits[-1]["removal"] ==
                      {-1711836732: (1, 1)}, "Barbs expiry")
        initial = state(target, start)["Health"]
        loss = lambda tick: round(initial - state(target, tick)["Health"], 1)
        for count, tick in enumerate(ticks, 1):
            check(math.isclose(loss(tick), 14 * count / 3, abs_tol=0.11), "Spin damage")
        for count in range(1, 5):
            tick = ticks[-1] + count * 30
            check(loss(tick - 1) == 14 + 1.5 * (count - 1) and loss(tick) == 14 + 1.5 * count, "Barbs damage")
        damage[target[0]] = {"spin": loss(ticks[-1]), "withBarbs": loss(ticks[-1] + 120)}
    return dict(hands=[first["tick"], second["tick"]], windows=[[o["tick"], o["end"]] for o in (used, unused)],
                spin=start, impacts=ticks, damage=damage, movingFreya=moving_target,
                maxPushEndpointError=round(max(endpoint_errors), 5)), coverage.decoded


def owner_slots(folder, result):
    with (folder / "mixed-owner-slots.csv").open() as f:
        rows = [r for r in csv.DictReader(f) if r["viewer"] == r["hero"] == str(THORN[0]) and r["slot"] == "3"]
    changes = []
    for row in rows:
        value = int(row["abilityType"])
        if not changes or changes[-1][1] != value:
            changes.append((int(row["tick"]), value))
        check(float(row["cooldown"]) == {ABILITY: 8, WHIPLASH_ABILITY: 1}[value], "Owner Q cooldown")
    check([v for _, v in changes] == [ABILITY, WHIPLASH_ABILITY, ABILITY, WHIPLASH_ABILITY, ABILITY], "Owner Q swaps")
    for (tick, _), event in zip(changes[1:], sum(result["windows"], []), strict=True):
        check(0 <= tick - event <= 4, "Owner Q switch outside observation interval")
    for release, (opened, closed) in zip(result["hands"], result["windows"], strict=True):
        before = [float(r["end"]) for r in rows if release < int(r["tick"]) < opened]
        after = next(float(r["end"]) for r in rows if int(r["tick"]) >= closed and int(r["abilityType"]) == ABILITY)
        check(before and abs(before[-1] - release / 30 - 8) < .1 and before[-1] == after, "Parent cooldown changed")
    return changes


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("run", "readers", "output"):
        parser.add_argument(key, type=Path)
    parser.add_argument("--moving-target", action="store_true", help="Expect Freya to hold right through all three hits.")
    args = parser.parse_args()
    registry = Path((args.run / "guest-source.txt").read_text()) / "Battlerite/NetworkStructure.bin"
    clients, reference = [], None
    for folder in sorted(args.run.glob("client-*")):
        replay, = (folder / "Battlerite/ClientReplays").glob("*.clientreplay")
        result, decoded = events(replay, registry, args.readers, args.moving_target)
        check(reference is None or result == reference, "Client replays disagree")
        reference = result
        clients.append(dict(client=folder.name, replay=replay.name, decodedSnapshots=decoded))
    check(len(clients) == 4, "Expected four independent replays")
    hud = owner_slots(args.run / "client-4", reference)
    report = dict(run=args.run.name, hostSha256=(args.run / "host-sha256.txt").read_text().strip(),
                  clients=clients, ownerSlotChanges=hud, **reference)
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
