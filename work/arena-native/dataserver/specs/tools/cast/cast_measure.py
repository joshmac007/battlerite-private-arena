"""Measure cast timing for every attributed v410 original release.

Usage: cast_measure.py <gameplay.json> <out.json>

For each release (cast object spawn tick, owner champion entity, ability type) it reads the owner's
forward-filled Character fields around the release and records, in ticks:
  flagTicks      ticks with IsCasting/CastingAbilityType == ability before the release tick
  clockFirst/Last/Step   CastingAbilityCastTime samples (seconds, rounded by the wire to 0.01)
  postTicks      ticks IsPostCasting stays true after the release tick
  postClockStep  CastingAbilityPostCastTime step per tick
  countDelta     AbilityCastCount change on the release tick
  energyDelta    Energy change on the release tick
  nextCastGap    ticks from this release to the next IsCasting onset of any ability
and the retail constants (CastTime, PostCastTime, Cooldown, GlobalCooldown, ...) resolved from the data.
"""
import collections
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from gp_model import Gp
from replay_states import load_releases, timelines, REPLAYS

CONSTS = ("CastTime", "PostCastTime", "Cooldown", "GlobalCooldown", "IgnoreGlobalCooldown", "IgnorePostCasting",
          "EnergyCost", "IsUltimateAbility", "CanMoveWhileCasting", "MoveSpeedFractionCasting", "AbilityNext",
          "AbilityResetTime", "InterruptChanneling", "CastMode", "ForceReleaseInputBetweenCast", "EXAbility")


def fnum(v):
    try:
        return float(v)
    except (TypeError, ValueError):
        return None


def main():
    gp = Gp(sys.argv[1])
    out = []
    for rec in load_releases():
        if not (REPLAYS / rec["recording"]).exists():
            print("missing replay", rec["recording"])
            continue
        kinds = {e["champion"] for e in rec["releases"]}
        types, tl, ms = timelines(rec["recording"], kinds)
        dts = sorted(b - a for a, b in zip(sorted(ms.values()), sorted(ms.values())[1:]))
        seen = set()
        for e in rec["releases"]:
            key = (tuple(e["owner"]), e["ability"], e["tick"])
            if key in seen:
                continue
            seen.add(key)
            row = tl.get(tuple(e["owner"]))
            if not row:
                continue
            t = e["tick"]
            wire = str(types.index(e["ability"]))
            if t not in row or t - 1 not in row:
                continue
            at = lambda k: row.get(k, ({}, False))[0]
            n = 0
            while (at(t - 1 - n).get("CastingAbilityType") == wire and at(t - 1 - n).get("IsCasting") == "True"
                   and at(t - 1 - n).get("CastingAbilityIsCasting") == "True" and n < 80):
                n += 1
            clocks = [fnum(at(t - 1 - i).get("CastingAbilityCastTime")) for i in range(n)][::-1]
            post = 0
            while at(t + post).get("IsPostCasting") == "True" and post < 80:
                post += 1
            pclk = [fnum(at(t + i).get("CastingAbilityPostCastTime")) for i in range(post)]
            nxt = None
            for k in range(1, 120):
                s = at(t + k)
                if s.get("IsCasting") == "True" and s.get("IsPostCasting") != "True":
                    nxt = k
                    break
            c0, c1 = at(t - 1), at(t)
            out.append({
                "recording": rec["recording"], "tick": t, "owner": e["owner"], "champion": gp.name(e["champion"]),
                "ability": gp.name(e["ability"]), "abilityId": e["ability"], "clockFirst": clocks[0] if clocks else None,
                "clockLast": clocks[-1] if clocks else None, "clocks": clocks, "postClocks": pclk, "flagTicks": n,
                "postTicks": post, "postClockFirst": pclk[1] if len(pclk) > 1 else None,
                "postClockLast": pclk[-1] if pclk else None,
                "countDelta": (int(c1["AbilityCastCount"]) - int(c0["AbilityCastCount"]))
                if c0.get("AbilityCastCount") and c1.get("AbilityCastCount") else None,
                "energyDelta": (fnum(c1.get("Energy")) - fnum(c0.get("Energy")))
                if fnum(c0.get("Energy")) is not None and fnum(c1.get("Energy")) is not None else None,
                "energyBefore": fnum(c0.get("Energy")),
                "nextCastGap": nxt, "msPerTick": dts[len(dts) // 2] if dts else None,
                "consts": {c: (gp.const(e["ability"], c) or (None, None))[1] for c in CONSTS},
            })
    Path(sys.argv[2]).write_text(json.dumps(out), encoding="utf-8")
    print(len(out), "release rows")


main()
