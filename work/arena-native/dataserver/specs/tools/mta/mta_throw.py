"""Throw rules: spawn (StartPosition), target placement and range clamp, Duration, removal tick, landing effects.

Usage: python -I mta_throw.py <gameplay.json> <tracks.jsonl> <clock.json> <out.json>
"""
import json
import math
import os
import sys
from collections import Counter, defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mta_common import family, pose_index, tracks, unit, char_radius, clamp_batch, wall_batch, bool_batch, fmt  # noqa: E402


def q(x, n=3):
    return round(x, n)


def pct(xs, p):
    xs = sorted(xs)
    return xs[min(len(xs) - 1, int(p * (len(xs) - 1) + 0.5))] if xs else None


def main(gp, path, clockp, outp, indexp=None, mapsdir=None):
    fam, objs, _ = family(gp)
    clock = json.load(open(clockp))
    rad = char_radius(objs)
    all_tracks = list(tracks(path))
    by_rec_tick = defaultdict(list)
    for d in all_tracks:
        by_rec_tick[d["recording"], d["spawnTick"]].append(d)
    spawn = defaultdict(lambda: defaultdict(list))
    target = defaultdict(lambda: defaultdict(list))
    duration = defaultdict(Counter)
    removal = defaultdict(Counter)
    landing = defaultdict(Counter)
    effects = defaultdict(lambda: defaultdict(list))
    examples = defaultdict(list)
    conf = defaultdict(lambda: defaultdict(Counter))
    conf0 = defaultdict(lambda: defaultdict(Counter))
    targetMiss = []
    for d in all_tracks:
        if d["template"] != "Throw":
            continue
        name = d["objectName"]
        C = {k: v[1] for k, v in fam[d["objectTypeId"]]["constants"].items()}
        st = d["spawnState"]
        S = d["spawnTick"]
        ms = clock[d["recording"]]
        sp, tp = st.get("StartPosition"), st.get("TargetPosition")
        dur = st.get("Duration")
        tmin, tmax = float(C["TimeUntilHitMin"]), float(C["TimeUntilHitMax"])
        maxr, minr = float(C["MaxRange"]), float(C["MinRange"])
        dist = math.hypot(tp[0] - sp[0], tp[1] - sp[1]) if sp and tp else None
        # Duration vs constants
        if dur is not None:
            exp = tmin if tmin == tmax else None
            duration[name][("equalsTimeUntilHit" if exp is not None and abs(dur - exp) < 0.006 else f"dur={dur} min={tmin} max={tmax} dist={q(dist or 0, 2)}")] += 1
        else:
            duration[name]["absent(default 0)"] += 1
        # removal timing: first tick with age > Duration (client rule) / >= Duration
        if d["removalTick"] is not None and dur is not None:
            R = d["removalTick"]
            age = d["removalMillis"] - d["spawnMillis"]
            k = S + 1
            while ms.get(str(k)) is not None and ms[str(k)] - d["spawnMillis"] < dur * 1000 - 0.5:
                k += 1
            first_ge = k
            removal[name][f"R-firstAgeGeDuration={R - first_ge}"] += 1
        elif d["removalTick"] is not None:
            removal[name][f"noDuration ticks={d['removalTick'] - S}"] += 1
        else:
            removal[name]["notRemoved"] += 1
        # spawn position vs owner
        P = pose_index(d)
        own = tuple(d["owner"]) if d["owner"] else None
        if own in P and sp:
            for lab, dt in (("ownerS", 0), ("ownerS-1", -1)):
                p = P[own]["poses"].get(S + dt)
                if p:
                    spawn[name][lab].append(math.hypot(sp[0] - p[1], sp[1] - p[2]))
        # target vs aim: direction and length
        oa = d.get("ownerAtSpawn") or {}
        if own in P and sp and tp and dist is not None:
            for lab, dt in (("S", 0), ("S-1", -1)):
                p = P[own]["poses"].get(S + dt)
                if not p:
                    continue
                for fl, idx in (("AimDirectionOffset", 6), ("AimDirection", 5)):
                    a = p[idx]
                    if not a or dist < 0.05:
                        continue
                    a = unit(a)
                    dd = unit((tp[0] - sp[0], tp[1] - sp[1]))
                    ang = math.degrees(math.acos(max(-1, min(1, a[0] * dd[0] + a[1] * dd[1]))))
                    target[name][f"dirErrDeg {fl} {lab}"].append(ang)
                for fl, idx in (("AimLengthOffset", 9), ("AimLength", 8)):
                    L = p[idx]
                    if L is None:
                        continue
                    clamped = min(max(L, minr), maxr)
                    target[name][f"lenErr clamp({fl}) {lab}"].append(dist - clamped)
                    if fl == "AimLength" and lab == "S" and abs(dist - clamped) > 0.05:
                        targetMiss.append({"name": name, "rec": d["recording"], "S": S, "dist": q(dist), "aimLength": L, "clamped": clamped,
                                           "start": sp, "target": tp})
                    target[name][f"rawLen {fl} {lab}"].append(L)
            target[name]["dist"].append(dist)
            if dist >= maxr - 0.02:
                target[name]["atMaxRange"].append(1)
            if minr > 0 and dist <= minr + 0.02:
                target[name]["atMinRange"].append(1)
        # objects spawned on the removal tick with the same owner
        if d["removalTick"] is not None:
            kids = [k for k in by_rec_tick[d["recording"], d["removalTick"]] if k["owner"] == d["owner"] and k is not d]
            for k in kids:
                kp = k["spawnState"].get("Position") or k["spawnState"].get("StartPosition")
                off = math.hypot(kp[0] - tp[0], kp[1] - tp[1]) if kp and tp else None
                landing[name][f"{k['objectName']} offset={q(off, 2) if off is not None else None}"] += 1
            if not kids:
                landing[name]["(no MTA-family object spawned on removal tick)"] += 1
        # health/shield changes near landing: who, when, how far from TargetPosition
        if d["removalTick"] is not None and tp and own in P:
            R = d["removalTick"]
            team = P[own]["Team"]
            for kkey, ch in P.items():
                rel = "self" if kkey == own else ("ally" if ch["Team"] == team else "enemy")
                ps = ch["poses"]
                for dt in (-1, 0, 1, 2):
                    a, b = ps.get(R + dt - 1), ps.get(R + dt)
                    if not a or not b:
                        continue
                    dh = (b[3] or 0) - (a[3] or 0)
                    ds = (b[7] or 0) - (a[7] or 0)
                    p = ps.get(R - 1) or b
                    dd = math.hypot(p[1] - tp[0], p[2] - tp[1])
                    edge = dd - float(C["Radius"]) - rad(ch["type"])
                    tag = "up" if dh > 0.05 or ds > 0.05 else ("down" if dh < -0.05 or ds < -0.05 else None)
                    if dt == 0 and "IsDead" not in b[4] and "IsUnHitable" not in b[4]:
                        conf[name][rel][("changed" if tag else "unchanged", "inside" if edge <= 0 else "outside")] += 1
                        conf0[name][rel][("changed" if tag else "unchanged", "inside" if dd <= float(C["Radius"]) else "outside")] += 1
                    if tag:
                        effects[name][f"{rel} {tag} R{dt:+d}"].append(q(edge, 2))
                    elif dt == 0 and "IsDead" not in b[4] and "IsUnHitable" not in b[4]:
                        effects[name][f"{rel} none R+0"].append(q(edge, 2))
        if len(examples[name]) < 2:
            examples[name].append({"rec": d["recording"], "S": S, "R": d["removalTick"], "spawnState": st})
    summary = {}
    for name in sorted(set(duration) | set(spawn)):
        s = {"duration": dict(duration[name]), "removal": dict(removal[name]), "landingSpawns": dict(landing[name])}
        s["spawnResidual"] = {k: {"n": len(v), "median": q(pct(v, .5)), "p95": q(pct(v, .95)), "max": q(max(v))} for k, v in spawn[name].items()}
        t = {}
        for k, v in target[name].items():
            if k in ("atMaxRange", "atMinRange"):
                t[k] = len(v)
            elif k == "dist":
                t["distMax"] = q(max(v)); t["distMin"] = q(min(v)); t["n"] = len(v)
            else:
                av = [abs(x) for x in v]
                t[k] = {"median": q(pct(v, .5)), "absP90": q(pct(av, .9)), "within0.05": sum(x <= 0.05 for x in av)} if not k.startswith("rawLen") else {"max": q(max(v)), "min": q(min(v))}
        s["target"] = t
        e = {}
        for k, v in sorted(effects[name].items()):
            e[k] = {"n": len(v), "edgeMin": min(v), "edgeMax": max(v), "edgeLE0": sum(x <= 0 for x in v)}
        s["effectsVsEdge"] = e
        s["examples"] = examples[name]
        s["landingConfusion_RadiusPlusTargetRadius"] = {r: {f"{k[0]}/{k[1]}": v for k, v in c.items()} for r, c in conf[name].items()}
        s["landingConfusion_RadiusOnly"] = {r: {f"{k[0]}/{k[1]}": v for k, v in c.items()} for r, c in conf0[name].items()}
        summary[name] = s
    # full target rule incl. wall clamp (AimAssistance.GetValidPositionAlongLine with MapCollisionRadiusCheckSize)
    if indexp:
        maps = {r["recording"]: r["map"] for r in json.load(open(indexp, "rb"))["recordings"]}
        jobs = defaultdict(list)
        for d in all_tracks:
            if d["template"] != "Throw":
                continue
            C = {k: v[1] for k, v in fam[d["objectTypeId"]]["constants"].items()}
            st = d["spawnState"]
            P = pose_index(d)
            own = tuple(d["owner"]) if d["owner"] else None
            if own not in P or "StartPosition" not in st or "TargetPosition" not in st:
                continue
            p = P[own]["poses"].get(d["spawnTick"])
            if not p or p[5] is None or p[8] is None:
                continue
            a = unit(p[5])
            L = min(max(p[8], float(C["MinRange"])), float(C["MaxRange"]))
            raw = (p[1] + a[0] * L, p[2] + a[1] * L)
            r = float(C["MapCollisionRadiusCheckSize"])
            jobs[maps[d["recording"]]].append((d, C, raw, (p[1], p[2], raw[0], raw[1], r, float(C["MaxRange"]), 0.1, 0.1)))
        wall = defaultdict(Counter)
        wallCases = []
        TOL = 0.03
        for m, rows in jobs.items():
            clg = os.path.join(mapsdir, m + ".clg")
            res = clamp_batch(clg, [x[3] for x in rows])
            hits = wall_batch(clg, [x[3][:5] for x in rows])
            # validity of the raw target under two ignore masks: 424 = the mask AimAssistance uses
            # (NPCBlocker|Ice|Bush|QuestZone), 489 = 424 + LowBlock + SpawnBlock
            qs = []
            for (d, C, raw, job) in rows:
                for mask in (424, 489):
                    qs.append(f"incolm {fmt(raw[0])} {fmt(raw[1])} {fmt(job[4])} {mask}")
                    qs.append(f"inside {fmt(raw[0])} {fmt(raw[1])} {fmt(job[0])} {fmt(job[1])} {mask}")
            vb = bool_batch(clg, qs)
            for i, (d, C, raw, job) in enumerate(rows):
                Lw = math.hypot(d["spawnState"]["TargetPosition"][0] - d["spawnState"]["StartPosition"][0], d["spawnState"]["TargetPosition"][1] - d["spawnState"]["StartPosition"][1])
                Lraw = math.hypot(raw[0] - job[0], raw[1] - job[1])
                moved = abs(Lw - Lraw) > TOL
                for j, mask in enumerate((424, 489)):
                    valid = (not vb[4 * i + 2 * j]) and vb[4 * i + 2 * j + 1]
                    wall["_validity"][f"mask{mask}/" + ("validRaw" if valid else "invalidRaw") + "/" + ("wireMoved" if moved else "wireRaw")] += 1
            for (d, C, raw, job), v, h in zip(rows, res, hits):
                tp = d["spawnState"]["TargetPosition"]
                sp = d["spawnState"]["StartPosition"]
                o = (job[0], job[1])
                Lw = math.hypot(tp[0] - sp[0], tp[1] - sp[1])
                Lraw = math.hypot(raw[0] - o[0], raw[1] - o[1])
                Lgv = math.hypot(v[0] - o[0], v[1] - o[1])
                Lwall = Lraw if h is None else min(Lraw, math.hypot(h[0] - o[0], h[1] - o[1]))
                wallHit = h is not None and Lwall < Lraw - 0.02
                key = ("wallOnPath" if wallHit else "clearPath")
                for lab, L in (("noWall", Lraw), ("GetValidPositionAlongLine", Lgv), ("MovingCircleStop", Lwall)):
                    wall[d["objectName"]][f"{key}/{lab}/" + ("match" if abs(L - Lw) <= TOL else "miss")] += 1
                    wall["_all"][f"{key}/{lab}/" + ("match" if abs(L - Lw) <= TOL else "miss")] += 1
                if wallHit or abs(Lraw - Lw) > TOL:
                    wallCases.append({"name": d["objectName"], "rec": d["recording"], "S": d["spawnTick"], "wireLen": q(Lw), "rawLen": q(Lraw),
                                      "getValidLen": q(Lgv), "wallStopLen": q(Lwall), "wallHit": wallHit,
                                      "IgnoreMapCollision": C["IgnoreMapCollision"]})
        summary["_targetRuleWithWallClamp"] = {"perType": {k: dict(v) for k, v in wall.items()}, "clampedOrMissCases": wallCases}
        print(json.dumps(summary["_targetRuleWithWallClamp"], indent=0))
    summary["_targetMisses"] = targetMiss
    json.dump(summary, open(outp, "w"), indent=1)
    print(json.dumps(targetMiss))
    for n, s in summary.items():
        if n.startswith("_"):
            continue
        print("##", n, json.dumps(s["landingConfusion_RadiusPlusTargetRadius"]), "| radiusOnly", json.dumps(s["landingConfusion_RadiusOnly"]))
    return
    for n, s in summary.items():
        print("==", n, json.dumps({k: s[k] for k in ("duration", "removal", "landingSpawns", "spawnResidual")}))
        print("   target", json.dumps(s["target"]))
        print("   effects", json.dumps(s["effectsVsEdge"]))


if __name__ == "__main__":
    main(*sys.argv[1:7])
