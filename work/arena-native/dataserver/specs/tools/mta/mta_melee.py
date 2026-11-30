"""Melee rules: lifetime/removal, hit tick, hit shape, target filter, single vs multi target.

Usage: python -I mta_melee.py <gameplay.json> <tracks.jsonl> <clock.json> <out.json>
"""
import itertools
import json
import math
import re
import sys
from collections import Counter, defaultdict

sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from mta_common import Geom, family, pose_index, tracks, unit, char_radius


def entities(v):
    if v in (None, ""):
        return []
    if isinstance(v, list):
        return [tuple(v)]
    return [(int(a), int(b)) for a, b in re.findall(r"Id:\s*(\d+)\s+Gen:\s*(\d+)", v)]


FILTERS = {
    "enemyAliveHittable": lambda c, f, t: t != c["team"] and "IsDead" not in f and "IsUnHitable" not in f,
    "enemyAlive": lambda c, f, t: t != c["team"] and "IsDead" not in f,
    "enemyAny": lambda c, f, t: t != c["team"],
    "allButOwner": lambda c, f, t: True,
}
OWN = {"ownS": 0, "ownS-1": -1}
AIM = {"aimS": ("ownerAt", "AimDirection"), "aimS-1": ("ownerPrev", "AimDirection"),
       "offS": ("ownerAt", "AimDirectionOffset"), "offS-1": ("ownerPrev", "AimDirectionOffset")}
TGT = {"tgtS": 0, "tgtS-1": -1}
ANG = {"angleFull": 1.0, "angleHalf": 2.0}
RAD = {"plusTargetRadius": 1, "centerOnly": 0}


def collect(gp, path, clockp):
    fam, objs, _ = family(gp)
    clock = json.load(open(clockp))
    out = {"hitTick": Counter(), "healthTick": Counter()}
    life = defaultdict(Counter)
    cases = []
    for d in tracks(path, {"Melee"}):
        C = {k: v[1] for k, v in fam[d["objectTypeId"]]["constants"].items()}
        name = d["objectName"]
        ms = clock[d["recording"]]
        S = d["spawnTick"]
        lt = float(C["MeleeLifeTime"])
        if d["removalTick"] is not None:
            R = d["removalTick"]
            age = d["removalMillis"] - d["spawnMillis"]
            prev = ms[str(R - 1)] - d["spawnMillis"]
            ok = age >= lt * 1000 - 0.5 and (prev < lt * 1000 - 0.5 or R == S + 1)
            life[name][("firstTickAgeGeLifeTime" if ok else "other", R - S if ok else (R - S, age, prev))] += 1
        seq = [(S, d["spawnState"].get("TargetsHit"))] + [(u["tick"], u["fields"]["TargetsHit"]) for u in d["updates"] if "TargetsHit" in u["fields"]]
        hit, firstHit, changes = [], None, 0
        for t, v in seq:
            e = entities(v)
            if e and e != hit:
                if hit:
                    changes += 1
                hit = e
                firstHit = t if firstHit is None else firstHit
        out["hitTick"][f"{name} " + ("none" if firstHit is None else f"+{firstHit - S}") + (" changed" if changes else "")] += 1
        if not d["owner"] or not d.get("ownerAtSpawn"):
            continue
        P = pose_index(d)
        own = tuple(d["owner"])
        if own not in P or S not in P[own]["poses"] or (S - 1) not in P[own]["poses"]:
            continue
        team = P[own]["Team"]
        chars = {k: v for k, v in P.items() if k != own}
        hitChars = [h for h in hit if h in chars]
        nonChar = [h for h in hit if h not in chars]
        for h in hitChars:
            ps = chars[h]["poses"]
            for dt in range(0, 4):
                a, b = ps.get(S + dt - 1), ps.get(S + dt)
                if a and b and ((a[3] or 0) - (b[3] or 0) > 0.05 or (a[7] or 0) - (b[7] or 0) > 0.05):
                    out["healthTick"][f"{name} +{dt}"] += 1
                    break
            else:
                out["healthTick"][f"{name} none"] += 1
        cases.append({"name": name, "C": C, "S": S, "own": own, "team": team, "op": P[own]["poses"], "chars": chars,
                      "hit": hitChars, "nonChar": nonChar, "refTypes": d["refTypes"], "rec": d["recording"],
                      "ownerAt": d["ownerAtSpawn"], "ownerPrev": d["ownerAtPreviousTick"]})
    out["lifetime"] = {k: {str(kk): vv for kk, vv in v.items()} for k, v in life.items()}
    return out, cases, objs


def shape_queries(cases, objs, g, override=None):
    """override(case) -> dict of constant overrides (Radius/Angle/Range/Width) for sweeps."""
    rad = char_radius(objs)
    queries = []
    for ci, c in enumerate(cases):
        C = dict(c["C"])
        if override:
            C.update(override(c) or {})
        line = C.get("UseLineCollision") == "True"
        for (ok, od), (ak, (src, fld)), (tk, td), (gk, gm), (rk, rm) in itertools.product(OWN.items(), AIM.items(), TGT.items(), ANG.items(), RAD.items()):
            if line and gk == "angleHalf":
                continue
            o = c["op"].get(c["S"] + od)
            aim = c[src].get(fld)
            if not o or not aim:
                continue
            aim = unit(aim)
            pos = (o[1], o[2])
            for k, ch in c["chars"].items():
                p = ch["poses"].get(c["S"] + td)
                if not p:
                    continue
                cr = rad(ch["type"]) * rm
                tp = (p[1], p[2])
                if line:
                    L = float(C.get("Range", C["Radius"]))
                    w = float(C.get("Width", C["Radius"]))
                    b = (pos[0] + aim[0] * L, pos[1] + aim[1] * L)
                    qid = g.thick(tp, cr, pos, b, w, True)
                else:
                    qid = g.cone(pos, float(C["Radius"]), aim, float(C["Angle"]) * gm, tp, cr)
                dist = math.hypot(tp[0] - pos[0], tp[1] - pos[1])
                queries.append((ci, (ok, ak, tk, gk, rk), k, qid, dist, p[4], ch["Team"]))
    return queries


def predict(c, inside_list, fk, sk):
    cand = sorted((x for x in inside_list if FILTERS[fk](c, x[2], x[3])), key=lambda x: x[0])
    pred = [x[1] for x in cand]
    if sk == "closest" and c["C"].get("AreaMelee") != "True":
        pred = pred[:1]
    return pred


def score_all(cases, queries, res):
    inside = defaultdict(list)
    for ci, vk, k, qid, dist, flags, team in queries:
        if res[qid]:
            inside[ci, vk].append((dist, k, flags, team))
    variants = sorted({q[1] for q in queries})
    score = {}
    for vk in variants:
        for fk in FILTERS:
            for sk in ("all", "closest"):
                m = Counter()
                for ci, c in enumerate(cases):
                    if c["nonChar"]:
                        continue
                    pred = predict(c, inside.get((ci, vk), []), fk, sk)
                    okk = set(pred) == set(c["hit"])
                    m["match" if okk else "miss"] += 1
                    if c["hit"]:
                        m["hitCases"] += 1
                        m["hitMatch"] += okk
                    if len([x for x in inside.get((ci, vk), []) if FILTERS["enemyAliveHittable"](c, x[2], x[3])]) >= 2:
                        m["multiCandidate"] += 1
                        m["multiCandidateMatch"] += okk
                    m["falseHitTicks"] += len(set(pred) - set(c["hit"]))
                    m["missedHits"] += len(set(c["hit"]) - set(pred))
                score["|".join(vk) + "|" + fk + "|" + sk] = dict(m)
    return inside, score


def main(gp, path, clockp, outp):
    out, cases, objs = collect(gp, path, clockp)
    g = Geom()
    queries = shape_queries(cases, objs, g)
    res = g.run()
    inside, score = score_all(cases, queries, res)
    ranked = sorted(score.items(), key=lambda kv: -kv[1].get("match", 0))
    out["variants"] = {"scored": sum(1 for c in cases if not c["nonChar"]), "nonCharHit": sum(1 for c in cases if c["nonChar"]),
                       "top": ranked[:30], "all": dict(ranked)}
    best = ranked[0][0]
    parts = best.split("|")
    vk, fk, sk = tuple(parts[:5]), parts[5], parts[6]
    per = defaultdict(Counter)
    misses = []
    for ci, c in enumerate(cases):
        pred = predict(c, inside.get((ci, vk), []), fk, sk)
        if c["nonChar"]:
            per[c["name"]]["nonChar" + ("+predChar" if pred else "")] += 1
            continue
        okk = set(pred) == set(c["hit"])
        per[c["name"]]["match" if okk else "miss"] += 1
        if not okk:
            o = c["op"][c["S"] + OWN[vk[0]]]
            diag = []
            aim = unit(c[AIM[vk[1]][0]][AIM[vk[1]][1]])
            for k in set(pred) | set(c["hit"]) | set(c["chars"]):
                p = c["chars"][k]["poses"].get(c["S"] + TGT[vk[2]])
                if not p:
                    continue
                dx, dy = p[1] - o[1], p[2] - o[2]
                dist = math.hypot(dx, dy)
                if dist > 4 and k not in c["hit"]:
                    continue
                ang = math.degrees(math.acos(max(-1, min(1, (dx * aim[0] + dy * aim[1]) / max(dist, 1e-9)))))
                diag.append({"char": list(k), "team": c["chars"][k]["Team"], "inHit": k in c["hit"], "inPred": k in pred,
                             "dist": round(dist, 3), "angleOffAim": round(ang, 1), "flags": p[4]})
            misses.append({"rec": c["rec"], "S": c["S"], "name": c["name"], "ownerTeam": c["team"],
                           "hit": [list(h) for h in c["hit"]], "pred": [list(h) for h in pred], "diag": diag})
    # one-axis-at-a-time comparison around the best variant
    axes = {0: OWN, 1: AIM, 2: TGT, 3: ANG, 4: RAD}
    cmp = {}
    for i, opts in axes.items():
        for alt in opts:
            k = list(parts)
            k[i] = alt
            cmp["|".join(k)] = score.get("|".join(k))
    for alt in FILTERS:
        k = list(parts); k[5] = alt; cmp["|".join(k)] = score.get("|".join(k))
    for alt in ("all", "closest"):
        k = list(parts); k[6] = alt; cmp["|".join(k)] = score.get("|".join(k))
    out["axisComparison"] = cmp
    print(json.dumps(cmp, indent=0))
    # single-target selection: which ordering picks the recorded target among >=2 shape candidates
    sel = Counter()
    selCases = []
    for ci, c in enumerate(cases):
        if c["nonChar"] or c["C"].get("AreaMelee") == "True":
            continue
        cand = [x for x in inside.get((ci, vk), []) if FILTERS[fk](c, x[2], x[3])]
        if len(cand) < 2 or len(c["hit"]) != 1:
            continue
        o = c["op"][c["S"] + OWN[vk[0]]]
        aim = unit(c[AIM[vk[1]][0]][AIM[vk[1]][1]])
        R = float(c["C"]["Radius"])
        keys = {}
        for x in cand:
            p = c["chars"][x[1]]["poses"][c["S"] + TGT[vk[2]]]
            dx, dy = p[1] - o[1], p[2] - o[2]
            dist = math.hypot(dx, dy)
            along = dx * aim[0] + dy * aim[1]
            perp = abs(dx * aim[1] - dy * aim[0])
            ang = math.degrees(math.acos(max(-1, min(1, along / max(dist, 1e-9)))))
            k = {"distance": dist, "angle": ang, "perpendicular": perp}
            for f in (0.25, 0.5, 0.75, 1.0):
                sp = (o[0] + aim[0] * R * f, o[1] + aim[1] * R * f)
                k[f"distToPoint{f}R"] = math.hypot(p[1] - sp[0], p[2] - sp[1])
            keys[x[1]] = k
        rad = char_radius(objs)
        g2 = Geom()
        ids = {}
        for x in cand:
            ch = c["chars"][x[1]]
            p = ch["poses"][c["S"] + TGT[vk[2]]]
            ids[x[1]] = g2.cone((o[1], o[2]), R, aim, float(c["C"]["InnerAngle"]), (p[1], p[2]), rad(ch["type"]))
        r2 = g2.run()
        for k in keys:
            keys[k]["innerConeThenDistance"] = (0 if r2[ids[k]] else 1, keys[k]["distance"])
            keys[k]["inInner"] = r2[ids[k]]
        names = [n for n in next(iter(keys.values())).keys() if n != "inInner"]
        row = {"rec": c["rec"], "S": c["S"], "name": c["name"], "hit": list(c["hit"][0]),
               "cands": {f"{k[0]}:{k[1]}": {n: (round(v, 3) if isinstance(v, float) else v) for n, v in kk.items()} for k, kk in keys.items()}}
        for n in names:
            pick = min(keys, key=lambda k: keys[k][n])
            sel[n] += pick == c["hit"][0]
        sel["cases"] += 1
        selCases.append(row)
    out["singleTargetSelection"] = {"score": dict(sel), "cases": selCases}
    print("selection", dict(sel))
    out["best"] = best
    out["perType"] = {k: dict(v) for k, v in per.items()}
    out["misses"] = misses
    out["hitTick"] = dict(out["hitTick"])
    out["healthTick"] = dict(out["healthTick"])
    json.dump(out, open(outp, "w"), indent=1)
    print(json.dumps({"scored": out["variants"]["scored"], "nonChar": out["variants"]["nonCharHit"], "top": ranked[:14],
                      "perType": out["perType"]}, indent=0))


if __name__ == "__main__":
    main(*sys.argv[1:5])
