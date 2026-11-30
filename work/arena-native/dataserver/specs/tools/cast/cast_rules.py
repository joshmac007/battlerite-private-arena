"""Derive cast-pipeline rule evidence from cast_measure.py output (per-release rows).

Usage: cast_rules.py <gameplay.json> <meas.json> <out.json>
Each section prints a compact table and stores the numbers in <out.json>.
Ticks are 30 Hz world ticks (world millis step 33.3-34).
"""
import collections
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from gp_model import Gp

HZ = 30


def ceil_t(x):
    return int(math.ceil(x * HZ - 1e-6))


def main():
    gp = Gp(sys.argv[1])
    rows = json.loads(Path(sys.argv[2]).read_text())
    rep = {}
    # ---- R2 windup: T = ticks from cast start to release = flagTicks+1 --------------------------
    res = collections.Counter()
    per_ct = collections.defaultdict(collections.Counter)
    for r in rows:
        ct = float(r["consts"]["CastTime"] or 0)
        if r["flagTicks"] >= 60 or ct <= 0.12:
            continue
        T = r["flagTicks"] + 1
        base = ceil_t(ct) - 2
        res[T - base] += 1
        per_ct[ct][T] += 1
    rep["windupResidualVsCeil30CTminus2"] = dict(sorted(res.items()))
    rep["windupTicksByCastTime"] = {str(k): dict(sorted(v.items())) for k, v in sorted(per_ct.items())}
    print("R2 windup residual T-(ceil(30CT)-2):", dict(sorted(res.items())), "n=", sum(res.values()))
    for ct, v in sorted(per_ct.items()):
        print("  CT", ct, dict(sorted(v.items())))
    # ---- normalized cast clock: clock_k vs CT*k/T ---------------------------------------------
    err = []
    for r in rows:
        ct = float(r["consts"]["CastTime"] or 0)
        cl = r["clocks"]
        if ct <= 0.12 or r["flagTicks"] >= 60 or len(cl) < 3 or None in cl:
            continue
        T = r["flagTicks"] + 1
        for k, c in enumerate(cl, 1):
            err.append(round((c - ct * k / T) / 0.01))
    rep["clockNormalisedErrorCentiseconds"] = dict(sorted(collections.Counter(err).items()))
    print("clock_k - CT*k/T (units 0.01):", dict(sorted(collections.Counter(err).items())), "n=", len(err))
    # ---- R3 post cast ----------------------------------------------------------------------
    res = collections.Counter()
    for r in rows:
        pc = float(r["consts"]["PostCastTime"] or 0)
        if r["postTicks"] >= 60:
            continue
        res[r["postTicks"] - max(1, ceil_t(pc))] += 1
    rep["postTicksResidualVsCeil30Post"] = dict(sorted(res.items()))
    print("R3 post ticks - max(1,ceil(30*Post)):", dict(sorted(res.items())), "n=", sum(res.values()))
    res = collections.Counter()
    for r in rows:
        pc = float(r["consts"]["PostCastTime"] or 0)
        c = r["postClocks"]
        if pc <= 0 or len(c) < 3 or None in c[1:] or r["postTicks"] >= 60:
            continue
        for k, v in enumerate(c[1:], 1):
            res[round((v - k / HZ) / 0.01)] += 1
    rep["postClockErrorCentiseconds"] = dict(sorted(res.items()))
    print("post clock_k - k/30 (0.01):", dict(sorted(res.items())))
    # ---- sequences per owner ------------------------------------------------------------------
    seq = collections.defaultdict(list)
    for r in rows:
        seq[(r["recording"], tuple(r["owner"]))].append(r)
    for v in seq.values():
        v.sort(key=lambda r: r["tick"])
    # ---- R5 cooldown: same-ability release-to-release gaps -----------------------------------
    gaps = collections.defaultdict(list)
    for v in seq.values():
        last = {}
        for r in v:
            a = r["abilityId"]
            if a in last:
                gaps[a].append(r["tick"] - last[a])
            last[a] = r["tick"]
    out = []
    for a, g in gaps.items():
        cd = float(gp.f(a, "Cooldown", 0))
        ct = float(gp.f(a, "CastTime", 0))
        post = float(gp.f(a, "PostCastTime", 0))
        if len(g) < 5 or cd < 1.5:
            continue
        mg = min(g)
        out.append({"ability": gp.name(a), "n": len(g), "minGapTicks": mg, "cooldownTicks": cd * HZ,
                    "residual_vs_cd": mg - cd * HZ, "post": post * HZ, "cast": ct * HZ,
                    "isEX": gp.f(a, "EnergyCost", 0) > 0})
    out.sort(key=lambda x: x["ability"])
    rep["cooldownMinGaps"] = out
    print("R5 cooldown: min release->release gap (ticks) vs 30*Cooldown (abilities with Cooldown>=1.5s, n>=5 gaps)")
    for o in out:
        print("  %-28s n=%3d min=%4d cd=%6.1f diff=%6.1f post=%4.1f ex=%s" % (
            o["ability"], o["n"], o["minGapTicks"], o["cooldownTicks"], o["residual_vs_cd"], o["post"], o["isEX"]))
    diffs = collections.Counter(round(o["residual_vs_cd"]) for o in out)
    rep["cooldownResidualHistogram"] = dict(sorted(diffs.items()))
    print("  residual histogram", dict(sorted(diffs.items())))
    # ---- chain: next link vs reset ----------------------------------------------------------
    chain = []
    for v in seq.values():
        for p, q in zip(v, v[1:]):
            nxt = gp.const(p["abilityId"], "AbilityNext")
            nxt = int(nxt[1]) if nxt and nxt[1] not in ("0", "") else 0
            if not nxt:
                continue
            reset = gp.f(p["abilityId"], "AbilityResetTime", 0)
            q_onset = q["tick"] - q["flagTicks"]
            gap_rel = q_onset - p["tick"]
            p_post_end = p["tick"] + max(1, ceil_t(float(gp.f(p["abilityId"], "PostCastTime", 0))))
            chain.append({"from": gp.name(p["abilityId"]), "to": gp.name(q["abilityId"]), "linked": q["abilityId"] == nxt,
                          "gapFromRelease": gap_rel, "gapFromPostEnd": q_onset - p_post_end,
                          "resetTicks": reset * HZ, "cd": gp.f(p["abilityId"], "Cooldown", 0) * HZ})
    rep["chainPairs"] = len(chain)
    agg = collections.defaultdict(lambda: {"linkedMaxGapRel": -1, "unlinkedMinGapRel": 10 ** 9, "nLinked": 0, "nReset": 0,
                                           "resetTicks": None, "linkedMaxFromPost": -10 ** 9, "unlinkedMinFromPost": 10 ** 9})
    for c in chain:
        a = agg[c["from"]]
        a["resetTicks"] = c["resetTicks"]
        if c["linked"]:
            a["nLinked"] += 1
            a["linkedMaxGapRel"] = max(a["linkedMaxGapRel"], c["gapFromRelease"])
            a["linkedMaxFromPost"] = max(a["linkedMaxFromPost"], c["gapFromPostEnd"])
        else:
            a["nReset"] += 1
            a["unlinkedMinGapRel"] = min(a["unlinkedMinGapRel"], c["gapFromRelease"])
            a["unlinkedMinFromPost"] = min(a["unlinkedMinFromPost"], c["gapFromPostEnd"])
    rep["chainBoundary"] = agg
    print("R7 chain: AbilityResetTime window vs observed link/reset gaps (ticks)")
    for k, a in sorted(agg.items()):
        print("  %-26s reset=%5.1f linked n=%3d maxGapFromRelease=%4d (fromPostEnd %4d) | not-linked n=%3d minGapFromRelease=%s (fromPostEnd %s)" % (
            k, a["resetTicks"], a["nLinked"], a["linkedMaxGapRel"], a["linkedMaxFromPost"], a["nReset"],
            a["unlinkedMinGapRel"] if a["nReset"] else "-", a["unlinkedMinFromPost"] if a["nReset"] else "-"))
    # ---- GCD / back-to-back: release -> next cast start --------------------------------------
    gcd = collections.defaultdict(list)
    for v in seq.values():
        for p, q in zip(v, v[1:]):
            q_on = q["tick"] - q["flagTicks"]
            gcd[(p["abilityId"], q["abilityId"] == p["abilityId"])].append(q_on - p["tick"])
    g_rows = []
    for (a, same), g in gcd.items():
        if len(g) < 6:
            continue
        g_rows.append({"ability": gp.name(a), "sameAbility": same, "n": len(g), "minOnsetGap": min(g),
                       "post": max(1, ceil_t(float(gp.f(a, "PostCastTime", 0)))),
                       "gcd": ceil_t(float(gp.f(a, "GlobalCooldown", 0.2))), "ignoreGCD": gp.f(a, "IgnoreGlobalCooldown", False),
                       "ignorePost": gp.f(a, "IgnorePostCasting", False)})
    rep["backToBack"] = g_rows
    print("R6 back-to-back: min (next cast onset - release) vs post ticks / GCD ticks")
    for g in sorted(g_rows, key=lambda x: (x["ability"], x["sameAbility"])):
        print("  %-26s same=%-5s n=%3d minOnsetGap=%2d post=%2d gcd=%2d ignoreGCD=%s ignorePost=%s" % (
            g["ability"], g["sameAbility"], g["n"], g["minOnsetGap"], g["post"], g["gcd"], g["ignoreGCD"], g["ignorePost"]))
    Path(sys.argv[3]).write_text(json.dumps(rep, indent=1), encoding="utf-8")


main()
