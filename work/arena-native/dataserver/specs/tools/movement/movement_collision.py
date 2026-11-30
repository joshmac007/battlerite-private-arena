"""Map-collision checks for character motion against the retail arena geometry (SlideCheck.exe).

For every displacement tick k of Dash / TravelBuff / Knockback objects and for walking ticks, the step
is replayed from the recorded pose at k-1:
    desired = pos(k-1) + step,   step = model(k) - model(k-1)   (displacement objects; model = curve path)
                                  step = Velocity * dLastCommandTime (walking)
and pos(k) is compared with: the unconstrained desired point, the retail slide response
(StaticCollisionSolver.SolveSlideCollision) and the stop-at-wall response (MovingCircleInCollision +
CollisionResponse.GetFreePosition). Radius = character MapCollisionRadius (0.6), ignore mask = ~CollisionFlags.

Usage: python -I movement_collision.py <gameplay.json> <tracks.jsonl> <actors dir> <SlideCheck.exe> <Maps dir> <out.json>
"""
import glob
import json
import math
import os
import subprocess
import sys
from collections import Counter, defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parent))
from movement_family import family, load  # noqa: E402
from movement_measure import DUMMY, num, pct, pos_rows, sample, target_at  # noqa: E402

RADIUS = 0.6
TOL = 0.02


def ignore_mask(collision_flags):
    if collision_flags is None:
        return 511 & ~87
    bits = int(str(collision_flags).strip("{}").split()[-1])
    return 511 & ~bits


def displacement_queries(obj, meta):
    c = meta["constants"]
    kind = "knockback" if set(meta["templates"]) & {"Knockback", "KnockbackWallEffect"} else (
        "dash" if "Dash" in meta["templates"] else "travel")
    track = obj.get("targetTrack") if obj.get("target") and obj["target"] != obj["owner"] else obj.get("ownerTrack")
    if not track or any(p.get("fromPositionState") for p in track):
        return kind, []
    rows = pos_rows(track)
    s, end = obj["spawnTick"], obj["removalTick"]
    dur = obj["spawnState"].get("Duration")
    if s not in rows or end is None or not dur:
        return kind, []
    pre = num(c, "PreWaitTime") if kind != "knockback" else 0.0
    ms0 = rows[s]["ms"]
    start = max(t for t in rows if t <= end and rows[t]["ms"] - ms0 <= pre * 1000 + 0.5)
    P0 = (rows[start]["x"], rows[start]["y"])
    curve = meta["curves"].get(c.get("ForceCurve" if kind == "knockback" else "PositionCurve"))
    curve2 = meta["curves"].get(c.get("ForceCurve2")) if c.get("LerpBetweenCurves") == "True" else None
    lerp = obj["spawnState"].get("LerpFactor", 0.0)

    def model(t):
        tp = target_at(obj, t)
        age = (rows[t]["ms"] - ms0) / 1000 - pre
        u = min(1.0, max(0.0, age / (target_at(obj, t, "Duration") or dur)))
        f = sample(curve, u) if curve else u
        if curve2:
            f += (sample(curve2, u) - f) * lerp
        return (P0[0] + (tp[0] - P0[0]) * f, P0[1] + (tp[1] - P0[1]) * f), u

    out = []
    for t in sorted(rows):
        if t <= start or t > end or (t - 1) not in rows:
            continue
        (mx, my), u = model(t)
        if t - 1 > start:
            (px, py), _ = model(t - 1)
        else:
            px, py = P0
        step = (mx - px, my - py)
        if math.hypot(*step) < 1e-4:
            continue
        a = (rows[t - 1]["x"], rows[t - 1]["y"])
        mask = 511 if "IgnoreWalls" in options_during(meta, kind) else ignore_mask(rows[t - 1].get("CollisionFlags"))
        out.append({"a": a, "b": (a[0] + step[0], a[1] + step[1]), "actual": (rows[t]["x"], rows[t]["y"]), "mask": mask,
                    "u": u, "tick": t - s})
    return kind, out


def options_during(meta, kind):
    c = meta["constants"]
    key = "DashOptions" if kind == "dash" else "TravelOptions"
    if kind == "knockback" or key not in c:
        return []
    bits = int(str(c[key]).split()[-1])
    return ["IgnoreWalls"] if bits & 1 else []


def walking_queries(actor_dir, recording, limit=6000):
    d = json.load(open(os.path.join(actor_dir, recording + ".actors.json")))
    out = []
    for a, v in d["actors"].items():
        if v["type"] == DUMMY:
            continue
        st, rows = {}, []
        for t, fl in v["history"]:
            st = dict(st); st.update(fl)
            if rows and rows[-1][0] == t:
                rows[-1] = (t, st)
            else:
                rows.append((t, st))
        for (t1, s1), (t2, s2) in zip(rows, rows[1:]):
            if t2 - t1 != 1 or "x" not in s1 or "x" not in s2:
                continue
            if any(s.get(k) for s in (s1, s2) for k in ("IsTravelling", "IsMovementControlled", "IsDead")):
                continue
            v2 = s2.get("Velocity", [0, 0])
            c = s2.get("LastCommandTime", 0) - s1.get("LastCommandTime", 0)
            if math.hypot(*v2) < 0.5 or s1.get("Velocity") != v2 or c <= 0.02:
                continue
            a = (s1["x"], s1["y"])
            out.append({"a": a, "b": (a[0] + v2[0] * c, a[1] + v2[1] * c), "actual": (s2["x"], s2["y"]),
                        "mask": ignore_mask(s2.get("CollisionFlags"))})
    return out


def run_slide(exe, clg, queries):
    if not queries:
        return
    text = "\n".join(f"{i} {q['a'][0]!r} {q['a'][1]!r} {q['b'][0]!r} {q['b'][1]!r} {RADIUS} {q['mask']}"
                     for i, q in enumerate(queries)) + "\n"
    res = subprocess.run([exe, clg], input=text, capture_output=True, text=True, check=True).stdout.splitlines()
    for line in res:
        if line.startswith("#"):
            continue
        i, col, sx, sy, fx, fy, nx, ny = line.split()
        q = queries[int(i)]
        q["colliding"] = col == "1"
        q["slide"], q["free"] = (float(sx), float(sy)), (float(fx), float(fy))


def score(queries):
    def d(p, q):
        return math.hypot(p[0] - q[0], p[1] - q[1])
    col = [q for q in queries if q.get("colliding")]
    free = [q for q in queries if "colliding" in q and not q["colliding"]]
    res = {"queries": len(queries), "colliding": len(col),
           "nonColliding_actualEqualsDesired": sum(d(q["actual"], q["b"]) <= TOL for q in free),
           "nonColliding": len(free),
           "colliding_actualEqualsSlide": sum(d(q["actual"], q["slide"]) <= TOL for q in col),
           "colliding_actualEqualsStopAtWall": sum(d(q["actual"], q["free"]) <= TOL for q in col),
           "colliding_actualEqualsDesired": sum(d(q["actual"], q["b"]) <= TOL for q in col),
           "colliding_errorToSlide": pct([d(q["actual"], q["slide"]) for q in col], (.5, .75, .9)),
           "colliding_errorToStop": pct([d(q["actual"], q["free"]) for q in col], (.5, .75, .9)),
           "nonColliding_errorToDesired": pct([d(q["actual"], q["b"]) for q in free], (.5, .75, .9, .99))}
    blocked = [q for q in queries if "colliding" in q and d(q["actual"], q["b"]) > TOL]
    res["blocked(actual!=desired)"] = {
        "n": len(blocked), "mapReportsCollision": sum(q["colliding"] for q in blocked),
        "equalsSlide": sum(d(q["actual"], q["slide"]) <= TOL for q in blocked),
        "equalsStopAtWall": sum(d(q["actual"], q["free"]) <= TOL for q in blocked),
        "equalsSlideOrStop": sum(min(d(q["actual"], q["slide"]), d(q["actual"], q["free"])) <= TOL for q in blocked),
        "slideOrStopWithin0.05": sum(min(d(q["actual"], q["slide"]), d(q["actual"], q["free"])) <= 0.05 for q in blocked)}
    return res


def main():
    gp, tracks, actor_dir, exe, maps, out_path = sys.argv[1:7]
    fam = family(load(gp))
    maps_by_rec = {}
    for f in glob.glob(os.path.join(actor_dir, "*.actors.json")):
        with open(f) as fh:
            head = fh.read(200)
        rec = os.path.basename(f)[:-len(".actors.json")]
        maps_by_rec[rec] = json.loads(head[:head.index(', "tickMillis"')] + "}")["map"]
    by_map = defaultdict(lambda: defaultdict(list))
    for line in open(tracks, encoding="utf-8"):
        obj = json.loads(line)
        kind, qs = displacement_queries(obj, fam[obj["objectTypeId"]])
        for q in qs:
            q["object"] = obj["objectName"]
        by_map[maps_by_rec[obj["recording"]]][kind].extend(qs)
    for rec, m in maps_by_rec.items():
        if rec.startswith("261124"):
            by_map[m]["walking"].extend(walking_queries(actor_dir, rec))
    report = {"radius": RADIUS, "tolerance": TOL, "maps": {}}
    per_object = defaultdict(list)
    for m, kinds in by_map.items():
        clg = os.path.join(maps, m + ".clg")
        if not os.path.exists(clg):
            continue
        report["maps"][m] = {}
        for kind, qs in kinds.items():
            run_slide(exe, clg, qs)
            report["maps"][m][kind] = score(qs)
            for q in qs:
                if "object" in q:
                    per_object[q["object"]].append(q)
    report["perObject"] = {k: score(v) for k, v in sorted(per_object.items())}
    Path(out_path).write_text(json.dumps(report, indent=1) + "\n", encoding="utf-8")
    print(json.dumps(report["maps"], indent=1))


if __name__ == "__main__":
    main()
