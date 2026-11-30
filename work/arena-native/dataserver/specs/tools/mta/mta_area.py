"""AreaObject / PBAoE / Beam rules: lifetime, synced fields, pulse schedule from victim health changes.

Usage: python -I mta_area.py <gameplay.json> <tracks.jsonl> <clock.json> <out.json>

Pulse detection: on every tick k of the object's life (spawn .. removal+3) a character counts as "inside" if
dist(pose(k-1), area) <= Radius + its SpellCollisionRadius (circle areas: centre `Position`; line areas: segment
StartPosition -> Position, capsule radius `Radius`). For each age (ms since spawn, binned to the tick index) we count
inside enemies whose Health/Shield drops on k, and inside allies whose Health/Shield rises.
"""
import json
import math
import os
import sys
from collections import Counter, defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mta_common import family, pose_index, tracks, char_radius  # noqa: E402


def seg_dist(p, a, b):
    ax, ay = a
    bx, by = b
    dx, dy = bx - ax, by - ay
    L2 = dx * dx + dy * dy
    t = 0 if L2 < 1e-12 else max(0, min(1, ((p[0] - ax) * dx + (p[1] - ay) * dy) / L2))
    return math.hypot(p[0] - ax - t * dx, p[1] - ay - t * dy)


def ticks_schedule(fam, objs, path, clock, rad):
    """Objects with the Ticks component: pulse i fires at threshold T_i = i*Duration/TickCount (linear TickCurve).
    Models for the firing tick: A first k with age(k) >= T_i; B first k with age(k+1) >= T_i (age one tick ahead).
    Score: removal tick == k_N, and enemy damage events inside the area on k_i."""
    score = defaultdict(Counter)
    cases = []
    for d in tracks(path, {"AreaObject"}):
        f = fam[d["objectTypeId"]]
        if "Ticks" not in f["ancestry"] or d["removalTick"] is None:
            continue
        C = {k: v[1] for k, v in f["constants"].items()}
        N, D = int(C["TickCount"]), float(C["Duration"])
        ms = clock[d["recording"]]
        S, R, s0 = d["spawnTick"], d["removalTick"], d["spawnMillis"]
        age = lambda k: ms[str(k)] - s0 if str(k) in ms else 1e9
        models = {}
        for lab, fn in (("A_age(k)>=T", lambda k: age(k)), ("B_age(k+1)>=T", lambda k: age(k + 1))):
            ks = []
            for i in range(1, N + 1):
                k = S
                while fn(k) < i * D / N * 1000 - 0.5:
                    k += 1
                ks.append(k)
            models[lab] = ks
            score[lab]["removalIsLastPulse"] += ks[-1] == R
            score[lab]["objects"] += 1
        # damage events of inside enemies
        st = d["spawnState"]
        P = pose_index(d)
        own = tuple(d["owner"])
        if own not in P:
            continue
        team = P[own]["Team"]
        pos, start = st.get("Position"), st.get("StartPosition")
        radius = float(st.get("Radius", f["states"].get("Radius", {}).get("default", 0)))
        line = C.get("AreaType", "").endswith(" 0") and start is not None
        events = []
        for key, ch in P.items():
            if ch["Team"] == team:
                continue
            cr = rad(ch["type"])
            for k in range(S + 1, R + 1):
                a, b = ch["poses"].get(k - 1), ch["poses"].get(k)
                if not a or not b or "IsDead" in b[4]:
                    continue
                p = (a[1], a[2])
                dist = seg_dist(p, start, pos) if line else math.hypot(p[0] - pos[0], p[1] - pos[1])
                if dist > radius + cr:
                    continue
                if (b[3] or 0) - (a[3] or 0) < -0.05 or (b[7] or 0) - (a[7] or 0) < -0.05:
                    events.append(k)
        for lab, ks in models.items():
            for k in events:
                score[lab]["damageOnPulseTick" if k in ks else ("damageOneTickOff" if (k - 1 in ks or k + 1 in ks) else "damageElsewhere")] += 1
        cases.append({"name": d["objectName"], "rec": d["recording"], "S": S, "R": R, "pulseTicks": {k: [x - S for x in v] for k, v in models.items()},
                      "damageTicks": [x - S for x in events]})
    return {"score": {k: dict(v) for k, v in score.items()}, "cases": cases}


def main(gp, path, clockp, outp):
    fam, objs, _ = family(gp)
    clock = json.load(open(clockp))
    rad = char_radius(objs)
    out = {}
    per = defaultdict(lambda: {"objects": 0, "lifetime": Counter(), "synced": Counter(), "pulse": defaultdict(Counter),
                               "insideAtSpawn": Counter(), "removalPayload": Counter(), "examples": []})
    for d in tracks(path, {"AreaObject", "PBAoE", "Beam"}):
        name = d["objectName"]
        C = {k: v[1] for k, v in fam[d["objectTypeId"]]["constants"].items()}
        Sx = fam[d["objectTypeId"]]["states"]
        st = d["spawnState"]
        s = per[name]
        s["objects"] += 1
        s["template"] = d["template"]
        s["synced"][",".join(sorted(st))] += 1
        S, R = d["spawnTick"], d["removalTick"]
        ms = clock[d["recording"]]
        dur = float(C.get("Duration", "0") or 0)
        if d["template"] == "Beam" and "Duration" in st:
            dur = float(st["Duration"])
        if R is not None:
            age = d["removalMillis"] - d["spawnMillis"]
            k = S + 1
            while ms.get(str(k)) is not None and ms[str(k)] - d["spawnMillis"] < dur * 1000 - 0.5:
                k += 1
            s["lifetime"][f"ticks={R - S} ageMs={age} R-firstAgeGeDuration={R - k}"] += 1
            s["removalPayload"][json.dumps(d["removal"], sort_keys=True)] += 1
        else:
            s["lifetime"]["notRemoved"] += 1
        if len(s["examples"]) < 2:
            s["examples"].append({"rec": d["recording"], "S": S, "R": R, "spawnState": st, "updates": d["updates"][:3]})
        # geometry
        radius = st.get("Radius", Sx.get("Radius", {}).get("default"))
        try:
            radius = float(radius)
        except (TypeError, ValueError):
            radius = float(C.get("Radius", 0) or 0)
        pos = st.get("Position")
        start = st.get("StartPosition")
        line = C.get("AreaType", "").endswith(" 0") and start is not None and pos is not None
        P = pose_index(d)
        own = tuple(d["owner"]) if d["owner"] else None
        if own not in P or (pos is None and d["template"] != "Beam"):
            continue
        team = P[own]["Team"]
        end = (R if R is not None else S + 90) + 3
        for key, ch in P.items():
            rel = "self" if key == own else ("ally" if ch["Team"] == team else "enemy")
            ps = ch["poses"]
            cr = rad(ch["type"])
            for k in range(S, end + 1):
                a, b = ps.get(k - 1), ps.get(k)
                if not a or not b or "IsDead" in b[4]:
                    continue
                p = (a[1], a[2])
                if d["template"] == "Beam":
                    continue
                dist = seg_dist(p, start, pos) if line else math.hypot(p[0] - pos[0], p[1] - pos[1])
                if dist > radius + cr:
                    continue
                dh = (b[3] or 0) - (a[3] or 0)
                ds = (b[7] or 0) - (a[7] or 0)
                tag = "down" if (dh < -0.05 or ds < -0.05) else ("up" if (dh > 0.05 or ds > 0.05) else "none")
                agems = (ms.get(str(k), 0) - d["spawnMillis"])
                s["pulse"][f"{rel}"][(k - S, tag)] += 1
        s.setdefault("geometry", {"line": line, "radius": radius})
    for name, s in per.items():
        pulses = {}
        for rel, c in s["pulse"].items():
            ticks = sorted({t for t, _ in c})
            rows = []
            for t in ticks:
                n = sum(c[(t, x)] for x in ("down", "up", "none"))
                rows.append([t, n, c[(t, "down")], c[(t, "up")]])
            pulses[rel] = rows
        out[name] = {"template": s.get("template"), "objects": s["objects"], "geometry": s.get("geometry"),
                     "synced": dict(s["synced"]), "lifetime": dict(s["lifetime"]), "removalPayload": dict(s["removalPayload"]),
                     "pulseRows[tickSinceSpawn, insideCount, down, up]": pulses, "examples": s["examples"]}
    out["_ticksSchedule"] = ticks_schedule(fam, objs, path, clock, rad)
    print(json.dumps(out["_ticksSchedule"]["score"], indent=0))
    json.dump(out, open(outp, "w"), indent=1)
    for name, s in out.items():
        if name.startswith("_"):
            continue
        print("==", name, s["template"], s["objects"], s["geometry"], json.dumps(s["lifetime"]), json.dumps(s["removalPayload"]))
        for rel, rows in s["pulseRows[tickSinceSpawn, insideCount, down, up]"].items():
            hot = [r for r in rows if r[1] and (r[2] + r[3]) / r[1] >= 0.4 and r[1] >= 2]
            print("   ", rel, "ticks with >=40% of inside chars changing:", [(r[0], r[1], r[2], r[3]) for r in hot])


if __name__ == "__main__":
    main(*sys.argv[1:5])
