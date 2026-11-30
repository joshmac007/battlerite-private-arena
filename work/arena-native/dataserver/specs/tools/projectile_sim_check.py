"""Replay the generic straight-projectile rule against the v410 tracks and score it.

Rule under test (see specs/projectile.md):
  * position(age) = StartPosition + dir * Range * PositionCurve(age / (Range / Speed)), age from the
    recorded world clock (snapshot millis), spawn tick age 0;
  * at each tick k > spawn, swept segment P(k-1)->P(k) vs every candidate character's pose at tick k-1
    with distance <= Radius(state) + character SpellCollisionRadius; nearest along the path wins;
  * if age(k) >= Range/Speed the object ends on tick k (a contact found on tick k wins first).

Usage: python -I projectile_sim_check.py <gameplay.json> <tracks.jsonl> <clock.json> <out.json>
"""
import json
import math
import sys
from collections import Counter, defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from projectile_family import family, resolved_states  # noqa: E402
from projectile_measure import curve_fn, sub, add, mul, dot, norm  # noqa: E402

SKIP_FLAGS = {"IsDead", "IsUnHitable"}


def first_contact(a, b, p, R):
    """Smallest t in [0,1] with |a + t(b-a) - p| <= R, or None."""
    ab = sub(b, a)
    ap = sub(a, p)
    A = dot(ab, ab)
    B = 2 * dot(ab, ap)
    C = dot(ap, ap) - R * R
    if C <= 0:
        return 0.0
    if A == 0:
        return None
    disc = B * B - 4 * A * C
    if disc < 0:
        return None
    t = (-B - math.sqrt(disc)) / (2 * A)
    return t if 0 <= t <= 1 else None


def simulate(r, meta, st, objs, clk, radius_of, team_mode, pose_offset=-1, swept=True, check_spawn_tick=False, skip=SKIP_FLAGS, radius_field="Radius", priority_allies=None):
    c = meta["constants"]
    s = r["spawnState"]
    speed = float(c["Speed"][1])
    rng = s["Range"]
    dur = rng / speed
    d = s["Direction"]
    dn = mul(d, 1 / norm(d))
    start = tuple(s["StartPosition"])
    curve = curve_fn(objs, r["objectTypeId"], c["PositionCurve"][1])
    R = float(st[radius_field]["default"])
    owner = tuple(r["owner"]) if r["owner"] else None
    owner_team = s.get("Team")
    poses = {}
    cands = []
    for ch in r.get("characterTrack", []):
        key = tuple(ch["entity"])
        if key == owner:
            continue
        mode = team_mode
        if mode == "auto":
            mode = "all" if "PriorityCollision" in meta["ancestry"] else "enemies"
        if mode == "enemies" and ch["Team"] == owner_team:
            continue
        if mode == "allies" and ch["Team"] != owner_team:
            continue
        poses[key] = {p[0]: p for p in ch["poses"]}
        extra = 0.0
        if priority_allies and "PriorityCollision" in meta["ancestry"] and ch["Team"] == owner_team:
            extra = float(st["PriorityCollisionRadius"]["default"]) - R if priority_allies == "ally" else 0.0
        cands.append((key, radius_of(ch["type"]) + extra))
    S = r["spawnTick"]

    def pos(k):
        age = (clk[k] - clk[S]) / 1000
        return add(start, mul(dn, rng * curve(min(age / dur, 1.0)))), age

    prev = start
    k = S if check_spawn_tick else S + 1
    while k in clk and k <= S + 400:
        cur, age = pos(k)
        best = None
        for key, rc in cands:
            pose = poses[key].get(k + pose_offset)
            if pose is None or skip & set(pose[4]):
                continue
            p = (pose[1], pose[2])
            if swept:
                t = first_contact(prev, cur, p, R + rc)
            else:
                t = 1.0 if norm(sub(cur, p)) <= R + rc else None
            if t is not None and (best is None or t < best[0]):
                best = (t, key)
        if best is not None:
            return {"tick": k, "cls": "hit", "target": list(best[1])}
        if age >= dur - 1e-9:
            return {"tick": k, "cls": "rangeEnd", "target": None}
        prev = cur
        k += 1
    return {"tick": None, "cls": "unfinished", "target": None}


def main():
    gp, tracks, clock, out = map(Path, sys.argv[1:5])
    fam, objs, _ = family(gp)
    clocks = {r: {int(t): m for t, m in m_.items()} for r, m_ in json.loads(clock.read_text()).items()}
    radii = {}

    def radius_of(t):
        if t not in radii:
            radii[t] = float(resolved_states(objs, t)["SpellCollisionRadius"]["default"])
        return radii[t]

    variants = {"auto_swept_poseT-1": dict(team_mode="auto"),
                "auto_point_poseT-1": dict(team_mode="auto", swept=False),
                "auto_swept_poseT": dict(team_mode="auto", pose_offset=0),
                "auto_swept_poseT-1_SpellCollisionRadius": dict(team_mode="auto", radius_field="SpellCollisionRadius"),
                "auto_swept_poseT-1_priorityRadiusAllies": dict(team_mode="auto", priority_allies="ally"),
                "enemies_swept_poseT-1": dict(team_mode="enemies"),
                "all_swept_poseT-1": dict(team_mode="all"),
                "enemies_point_poseT-1": dict(team_mode="enemies", swept=False),
                "enemies_swept_poseT": dict(team_mode="enemies", pose_offset=0),
                "enemies_swept_poseT-1_spawnTickChecked": dict(team_mode="enemies", check_spawn_tick=True),
                "enemies_swept_poseT-1_skipDeadOnly": dict(team_mode="enemies", skip={"IsDead"}),
                "enemies_swept_poseT-1_skipImmaterialToo": dict(team_mode="enemies", skip={"IsDead", "IsUnHitable", "IsImmaterial"})}
    score = {v: defaultdict(Counter) for v in variants}
    mismatches = defaultdict(list)
    hit_team = defaultdict(Counter)
    n = 0
    for line in tracks.open(encoding="utf-8"):
        r = json.loads(line)
        meta = fam[r["objectTypeId"]]
        if meta["template"] not in ("Projectile", "BouncingProjectile"):
            continue
        s = r["spawnState"]
        if "StartPosition" not in s or "Range" not in s or r["removalTick"] is None:
            continue
        if any("ReflectTime" in u["fields"] or u["fields"].get("StartPosition", s["StartPosition"]) != s["StartPosition"]
               or u["fields"].get("Direction", s["Direction"]) != s["Direction"] for u in r["updates"]):
            continue  # redirected/bounced: initial straight segment only, scored elsewhere
        n += 1
        st = resolved_states(objs, r["objectTypeId"])
        clk = clocks[r["recording"]]
        actual_cls = r["removalClass"]
        tgt = (r["removal"] or {}).get("Target")
        if tgt:
            team = next((c["Team"] for c in r["characterTrack"] if c["entity"] == tgt), None)
            hit_team[r["objectName"]]["ally" if team == s.get("Team") else ("enemy" if team is not None else "nonCharacter")] += 1
        for vname, kw in variants.items():
            pred = simulate(r, meta, st, objs, clk, radius_of, **kw)
            name = r["objectName"]
            if actual_cls in ("hit", "rangeEnd"):
                ok = pred["tick"] == r["removalTick"] and pred["cls"] == actual_cls and pred["target"] == tgt
                if actual_cls == "hit" and tgt is not None and not any(c["entity"] == tgt for c in r["characterTrack"]):
                    key = "hitNonCharacter_" + ("consistent" if pred["tick"] is None or pred["tick"] >= r["removalTick"] else "earlyContact")
                else:
                    key = actual_cls + ("_match" if ok else "_mismatch")
            else:
                # wall / blocked / pierce / guide: rule must not predict an earlier end.
                early = pred["tick"] is not None and pred["tick"] < r["removalTick"]
                same = pred["tick"] == r["removalTick"]
                key = actual_cls + ("_earlyPrediction" if early else "_sameTick" if same else "_consistent")
            score[vname][name][key] += 1
            if vname == "auto_swept_poseT-1" and ("mismatch" in key or "early" in key) and len(mismatches[name]) < 12:
                mismatches[name].append({"recording": r["recording"], "entity": r["entity"], "spawnTick": r["spawnTick"],
                                         "actual": {"tick": r["removalTick"], "cls": actual_cls, "target": tgt},
                                         "predicted": pred})
    totals = {}
    for vname, per in score.items():
        t = Counter()
        for c in per.values():
            t.update(c)
        totals[vname] = dict(sorted(t.items()))
    # Generic straight set: no PriorityCollision component, not piercing, no bespoke spawn (duplicates/decks).
    generic = {m["name"] for m in fam.values() if m["template"] == "Projectile" and "PriorityCollision" not in m["ancestry"]
               and m["constants"].get("PiercingProjectile", ("", "False"))[1] == "False"
               and not any(x in m["name"] for x in ("Duplicate", "StackedDeck", "TrickShot", "PolarBarrier"))}
    generic_totals = {}
    for vname, per in score.items():
        t = Counter()
        for name, cnt in per.items():
            if name in generic:
                t.update(cnt)
        generic_totals[vname] = dict(sorted(t.items()))
    report = {"scope": __doc__, "objectsScored": n, "totals": totals,
              "genericStraightTypes": sorted(generic & set(score["auto_swept_poseT-1"])), "genericTotals": generic_totals,
              "perObjectType": {v: {k: dict(c) for k, c in sorted(per.items())} for v, per in score.items()},
              "hitTargetTeam": {k: dict(v) for k, v in sorted(hit_team.items())},
              "mismatchSamples": mismatches}
    out.write_text(json.dumps(report, indent=1) + "\n", encoding="utf-8")
    print(json.dumps(totals, indent=1))


if __name__ == "__main__":
    main()
