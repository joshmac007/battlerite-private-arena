"""Interrupted casts, movement during casts and energy accounting from v410 original replays.

Usage: cast_extra.py <gameplay.json> <out.json>
"""
import collections
import json
import math
import re
import statistics as st
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from gp_model import Gp
from replay_states import load_releases, timelines, REPLAYS

VEC = re.compile(r"X:([-0-9.eE+]+) Y:([-0-9.eE+]+)")


def speed(s):
    m = VEC.search(s.get("Velocity") or "")
    return math.hypot(float(m.group(1)), float(m.group(2))) if m else None


def main():
    gp = Gp(sys.argv[1])
    cancels = []
    movement = collections.defaultdict(lambda: collections.defaultdict(list))  # ability -> k -> speeds
    base_speed = {}
    energy = collections.defaultdict(list)
    for rec in load_releases():
        if not (REPLAYS / rec["recording"]).exists():
            continue
        kinds = {e["champion"] for e in rec["releases"]}
        types, tl, ms = timelines(rec["recording"], kinds)
        for key, row in tl.items():
            ticks = sorted(row)
            # baseline run speed when not casting and moving
            free = [speed(row[t][0]) for t in ticks if row[t][0].get("IsCasting") == "False" and (speed(row[t][0]) or 0) > 1]
            if len(free) < 20:
                continue
            run = st.median(free)
            base_speed[(rec["recording"], key)] = run
            run_tick = None
            prev = None
            wind = None  # (onset, wire, countAtStart)
            for t in ticks:
                s = row[t][0]
                casting = s.get("IsCasting") == "True" and s.get("CastingAbilityIsCasting") == "True"
                wire = s.get("CastingAbilityType")
                cnt = s.get("AbilityCastCount")
                if casting and wind is None:
                    wind = [t, wire, cnt]
                if wind is not None:
                    k = t - wind[0] + 1
                    sp = speed(s)
                    ability = types[int(wind[1])] if wind[1] and int(wind[1]) < len(types) else None
                    if casting and sp is not None and ability and k <= 40:
                        movement[ability][k].append(sp / run)
                    ended = not casting or wire != wind[1]
                    if ended:
                        released = cnt != wind[2] or s.get("CastingAbilityIsPostCasting") == "True"
                        if not released:
                            before = row.get(t - 1, ({}, 0))[0]
                            cancels.append({"recording": rec["recording"], "tick": t, "ability": ability,
                                            "windupTicks": t - wind[0], "castTime": gp.f(ability, "CastTime", None) if ability else None,
                                            "after": {k2: s.get(k2) for k2 in ("IsCasting", "CastingAbilityType", "IsMovementImpaired",
                                                                               "IsMovementControlled", "IsTravelling", "IsDead", "IsImmaterial")},
                                            "healthDrop": (float(before.get("Health", 0) or 0) - float(s.get("Health", 0) or 0)) if s.get("Health") and before.get("Health") else None})
                        wind = None
                        if casting:
                            wind = [t, wire, cnt]
            # energy
        for e in rec["releases"]:
            pass
    out_move = {}
    for ab, ks in movement.items():
        n = len(ks.get(1, []))
        if n < 15:
            continue
        curve = [round(st.median(ks[k]), 2) for k in sorted(ks) if len(ks[k]) >= 8][:14]
        out_move[gp.name(ab)] = {"n": n, "castTime": gp.f(ab, "CastTime", None), "canMove": gp.f(ab, "CanMoveWhileCasting", False),
                                 "fracCasting": gp.f(ab, "MoveSpeedFractionCasting", None),
                                 "in": gp.f(ab, "MoveSpeedFractionInDuration", None), "out": gp.f(ab, "MoveSpeedFractionOutDuration", None),
                                 "dur": gp.f(ab, "MoveSpeedFractionDuration", None), "medianSpeedFractionByTick": curve}
    cancel_summary = collections.Counter()
    for c in cancels:
        cancel_summary[(c["ability"] and gp.name(c["ability"]), c["after"]["IsMovementImpaired"], c["after"]["IsMovementControlled"], c["after"]["IsDead"])] += 1
    out = {"cancelCount": len(cancels), "cancels": cancels, "movement": out_move}
    Path(sys.argv[2]).write_text(json.dumps(out, indent=1), encoding="utf-8")
    print(len(cancels), "interrupted windups")
    for k, v in cancel_summary.most_common(25):
        print(" ", v, k)
    for ab, m in sorted(out_move.items()):
        print("%-26s n=%3d CT=%s canMove=%s frac=%s in=%s out=%s dur=%s curve=%s" % (
            ab, m["n"], m["castTime"], m["canMove"], m["fracCasting"], m["in"], m["out"], m["dur"], m["medianSpeedFractionByTick"]))


main()
