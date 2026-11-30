"""Which clock does AbilityResetTime run on?  (chain link vs reset classification)

Usage: chain_window.py <gameplay.json> <cast_measure.json.gz or .json>
For each consecutive pair of releases by one champion where the first ability has AbilityNext that is NOT the
chain's first ability (so a link and a reset are distinguishable), classify the pair as linked (second ability ==
AbilityNext) or reset (anything else).  For each candidate start clock, report how many pairs the rule
"linked iff (next cast start - clock) <= AbilityResetTime" classifies correctly.
"""
import collections
import gzip
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from gp_model import Gp

HZ = 30


def load(p):
    return json.loads((gzip.open(p, "rt") if str(p).endswith(".gz") else open(p)).read())


def main():
    gp = Gp(sys.argv[1])
    rows = load(sys.argv[2])
    seq = collections.defaultdict(list)
    for r in rows:
        seq[(r["recording"], tuple(r["owner"]))].append(r)
    heads = set()
    nxt_of = {}
    for r in rows:
        a = r["abilityId"]
        n = gp.const(a, "AbilityNext")
        n = int(n[1]) if n and n[1] not in ("", "0") else 0
        nxt_of[a] = n
    targets = {n for n in nxt_of.values() if n}
    chain_heads = {a for a in nxt_of if nxt_of[a] and a not in targets}
    clocks = {
        "release": lambda p, q: (q["tick"] - q["flagTicks"]) - p["tick"],
        "postEnd": lambda p, q: (q["tick"] - q["flagTicks"]) - (p["tick"] + max(1, math.ceil(float(gp.f(p["abilityId"], "PostCastTime", 0)) * HZ - 1e-6))),
        "prevOnset": lambda p, q: (q["tick"] - q["flagTicks"]) - (p["tick"] - p["flagTicks"]),
        "nextRelease": lambda p, q: q["tick"] - p["tick"],
    }
    per = collections.defaultdict(lambda: collections.defaultdict(lambda: [0, 0]))
    tot = collections.defaultdict(lambda: [0, 0])
    for v in seq.values():
        v.sort(key=lambda r: r["tick"])
        for p, q in zip(v, v[1:]):
            a = p["abilityId"]
            n = nxt_of.get(a, 0)
            if not n or n not in nxt_of or nxt_of[n] == 0 and False:
                continue
            if n in chain_heads:  # wraps to the first link: indistinguishable
                continue
            win = float(gp.f(a, "AbilityResetTime", 0)) * HZ
            linked = q["abilityId"] == n
            for name, f in clocks.items():
                pred = f(p, q) <= win
                ok = pred == linked
                per[gp.name(a)][name][0] += ok
                per[gp.name(a)][name][1] += 1
                tot[name][0] += ok
                tot[name][1] += 1
    print("pairs where link != reset distinguishable; correct/total per start-clock hypothesis")
    for name, (ok, n) in tot.items():
        print("  %-12s %4d/%4d = %.1f%%" % (name, ok, n, 100.0 * ok / max(1, n)))
    for a, d in sorted(per.items()):
        print("  %-26s " % a + "  ".join("%s %d/%d" % (k, v[0], v[1]) for k, v in d.items()))
    out = {"totals": {k: v for k, v in tot.items()}, "perAbility": {a: {k: v for k, v in d.items()} for a, d in per.items()}}
    if len(sys.argv) > 3:
        Path(sys.argv[3]).write_text(json.dumps(out, indent=1))


main()
