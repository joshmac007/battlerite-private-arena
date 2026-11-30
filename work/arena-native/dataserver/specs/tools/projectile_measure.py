"""Measure the generic Projectile rules against the v410 track dataset.

Usage: python -I projectile_measure.py <gameplay.json> <tracks.jsonl> <clock.json> <out.json>
clock.json: {recording: {tick: worldMillis}} as written by projectile_tracks.py --clock.
"""
import json
import math
import sys
from collections import Counter, defaultdict
from pathlib import Path
from statistics import median

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from projectile_family import family, load, resolved_states  # noqa: E402


def f(v):
    return float(v)


def vec(text):
    x, y = text.split()
    return float(x), float(y)


def sub(a, b): return (a[0] - b[0], a[1] - b[1])
def add(a, b): return (a[0] + b[0], a[1] + b[1])
def mul(a, k): return (a[0] * k, a[1] * k)
def dot(a, b): return a[0] * b[0] + a[1] * b[1]
def norm(a): return math.hypot(*a)


def curve_fn(objs, oid, guid):
    """Unity AnimationCurve (Hermite keys, clamped) looked up by GUID in the object's ancestry."""
    from projectile_family import chain
    for anc in chain(objs, oid):
        for cv in objs[anc].get("Curves", []):
            if cv["GUID"] == guid:
                keys = cv["Nodes"]

                def ev(t, keys=keys):
                    if t <= keys[0]["X"]:
                        return keys[0]["Y"]
                    if t >= keys[-1]["X"]:
                        return keys[-1]["Y"]
                    for a, b in zip(keys, keys[1:]):
                        if a["X"] <= t <= b["X"]:
                            dx = b["X"] - a["X"]
                            u = (t - a["X"]) / dx
                            h00 = 2 * u ** 3 - 3 * u ** 2 + 1
                            h10 = u ** 3 - 2 * u ** 2 + u
                            h01 = -2 * u ** 3 + 3 * u ** 2
                            h11 = u ** 3 - u ** 2
                            return h00 * a["Y"] + h10 * dx * a["OutSlope"] + h01 * b["Y"] + h11 * dx * b["InSlope"]
                return ev
    return lambda t: max(0.0, min(1.0, t))


def seg_dist(p, a, b):
    ab = sub(b, a)
    L = dot(ab, ab)
    t = 0 if L == 0 else max(0, min(1, dot(sub(p, a), ab) / L))
    return norm(sub(p, add(a, mul(ab, t))))


def stats(xs):
    xs = [x for x in xs if x is not None]
    if not xs:
        return None
    a = sorted(abs(x) for x in xs)
    return {"n": len(xs), "min": min(xs), "max": max(xs), "median": median(xs),
            "maxAbs": a[-1], "p95Abs": a[int(0.95 * (len(a) - 1))]}


def main():
    gp, tracks, clock, out = map(Path, sys.argv[1:5])
    fam, objs, _ = family(gp)
    clocks = {r: {int(t): m for t, m in m_.items()} for r, m_ in json.loads(clock.read_text()).items()}
    char_radius = {}

    def creature_radius(type_id):
        if type_id not in char_radius:
            st = resolved_states(objs, type_id) if type_id in objs else {}
            r = st.get("SpellCollisionRadius", {}).get("default")
            char_radius[type_id] = float(r) if r else None
        return char_radius[type_id]

    rows = [json.loads(l) for l in tracks.open(encoding="utf-8")]
    per_type = defaultdict(lambda: defaultdict(list))
    report = {"objects": len(rows), "rules": {}, "perObjectType": {}, "exceptions": []}
    spawn_rows, end_rows, hit_rows, clock_rows, change_rows = [], [], [], [], []
    sync_presence = defaultdict(Counter)

    for r in rows:
        meta = fam[r["objectTypeId"]]
        c = meta["constants"]
        st = resolved_states(objs, r["objectTypeId"])
        tpl = meta["template"]
        name = r["objectName"]
        s = r["spawnState"]
        clk = clocks[r["recording"]]
        for k in s:
            if not k.startswith("_"):
                sync_presence[tpl][k] += 1
        for u in r["updates"]:
            ch = [k for k in u["fields"] if not k.startswith("_")]
            if ch:
                change_rows.append({"name": name, "tpl": tpl, "tick": u["tick"] - r["spawnTick"], "fields": sorted(ch)})
        # Clock rule: elapsed payload vs world clock.
        rem = r.get("removal") or {}
        if "elapsedSeconds" in rem and r["removalTick"] is not None:
            reflect = [u["tick"] for u in r["updates"] if "ReflectTime" in u["fields"]]
            start_tick = reflect[-1] if reflect else r["spawnTick"]
            world = (clk[r["removalTick"]] - clk[start_tick]) / 1000
            clock_rows.append({"name": name, "tpl": tpl, "err": rem["elapsedSeconds"] - world, "reflected": bool(reflect),
                               "ticks": r["removalTick"] - r["spawnTick"]})
        if tpl not in ("Projectile", "BouncingProjectile") or "StartPosition" not in s or "Direction" not in s:
            continue
        speed = f(c["Speed"][1])
        crange = f(c["Range"][1])
        sx, sy = vec(c["SpawnOffset"][1])
        radius = f(st["Radius"]["default"])
        spell_r = f(st["SpellCollisionRadius"]["default"])
        start = tuple(s["StartPosition"])
        d = tuple(s["Direction"])
        rng = s.get("Range")
        # Spawn geometry.
        for label in ("ownerAtSpawn", "ownerAtPreviousTick"):
            o = r.get(label) or {}
            if o.get("x") is None:
                continue
            off = sub(start, (o["x"], o["y"]))
            dn = mul(d, 1 / norm(d)) if norm(d) else d
            fwd = dot(off, dn)
            side = dot(off, (dn[1], -dn[0]))
            row = {"name": name, "label": label, "fwd": fwd, "side": side, "constFwd": sy, "constSide": sx,
                   "errFwd": fwd - sy, "errSide": side - sx, "sampleAge": r["spawnTick"] - (o["sampleTick"] or -999),
                   "range": rng, "constRange": crange, "dirLen": norm(d)}
            aim = o.get("AimDirection")
            if aim and norm(aim) > 0:
                row["aimAngleDeg"] = math.degrees(math.atan2(d[0] * aim[1] - d[1] * aim[0], dot(d, aim)))
            spawn_rows.append(row)
        # End conditions.
        if r["removalTick"] is None or rng is None:
            continue
        el = rem.get("elapsedSeconds")
        world = (clk[r["removalTick"]] - clk[r["spawnTick"]]) / 1000
        reflected = any("ReflectTime" in u["fields"] for u in r["updates"])
        # First tick at which world-clock age * speed >= range.
        expected_end = None
        t = r["spawnTick"]
        while t in clk and t < r["spawnTick"] + 400:
            if (clk[t] - clk[r["spawnTick"]]) / 1000 * speed >= rng - 1e-6:
                expected_end = t
                break
            t += 1
        dt_last = (clk[r["removalTick"]] - clk[r["removalTick"] - 1]) / 1000
        er = {"name": name, "tpl": tpl, "cls": r["removalClass"], "speed": speed, "range": rng, "elapsed": el,
              "world": world, "travel": None if el is None else el * speed, "rangeOverSpeed": rng / speed,
              "removalTick": r["removalTick"], "expectedEndTick": expected_end, "reflected": reflected,
              "ticksBeforeExpected": None if expected_end is None else expected_end - r["removalTick"],
              "recording": r["recording"], "entity": r["entity"], "spawnTick": r["spawnTick"]}
        end_rows.append(er)
        if r["removalClass"] == "hit" and not reflected and el is not None:
            target = tuple(rem["Target"])
            curve = curve_fn(objs, r["objectTypeId"], c["PositionCurve"][1])
            dur = rng / speed
            dn = mul(d, 1 / norm(d))
            age_end = (clk[r["removalTick"]] - clk[r["spawnTick"]]) / 1000
            age_prev = (clk[r["removalTick"] - 1] - clk[r["spawnTick"]]) / 1000
            pend = add(start, mul(dn, rng * curve(age_end / dur)))
            pprev = add(start, mul(dn, rng * curve(max(0.0, age_prev) / dur)))
            for ch in r.get("charactersAtRemoval", []):
                if tuple(ch["entity"]) != target or ch["x"] is None:
                    continue
                cr = creature_radius(ch["type"])
                p = (ch["x"], ch["y"])
                hit_rows.append({"name": name, "lastTick": r["removalTick"] == expected_end, "ticks": r["removalTick"] - r["spawnTick"],
                                 "alongTarget": dot(sub(p, start), dn), "range": rng, "atTickOffset": ch["atTick"] - r["removalTick"], "charRadius": cr,
                                 "radius": radius, "spellRadius": spell_r,
                                 "endDist": norm(sub(p, pend)), "segDist": seg_dist(p, pprev, pend),
                                 "prevDist": norm(sub(p, pprev)),
                                 "sampleLag": ch["atTick"] - (ch["sampleTick"] if ch["sampleTick"] is not None else -999),
                                 "endMinusR": norm(sub(p, pend)) - (cr + radius),
                                 "segMinusR": seg_dist(p, pprev, pend) - (cr + radius),
                                 "prevMinusR": norm(sub(p, pprev)) - (cr + radius),
                                 "recording": r["recording"], "entity": r["entity"]})

    rules = report["rules"]
    rules["syncedFieldsAtSpawn"] = {k: dict(v) for k, v in sync_presence.items()}
    rules["laterChanges"] = {"total": len(change_rows),
                             "fieldSets": Counter(",".join(x["fields"]) for x in change_rows).most_common(20)}
    rules["flightClock"] = {grp: stats([x["err"] * 1000 for x in clock_rows if x["reflected"] == grp])
                            for grp in (False, True)}
    for label in ("ownerAtSpawn", "ownerAtPreviousTick"):
        sel = [x for x in spawn_rows if x["label"] == label]
        rules["spawnOffset_" + label] = {"errFwd": stats([x["errFwd"] for x in sel]),
                                         "errSide": stats([x["errSide"] for x in sel]),
                                         "aimAngleDeg": stats([x.get("aimAngleDeg") for x in sel]),
                                         "dirLen": stats([x["dirLen"] for x in sel]),
                                         "sampleAgeTicks": Counter(x["sampleAge"] for x in sel).most_common(5)}
    sel = [x for x in spawn_rows if x["label"] == "ownerAtSpawn"]
    rules["syncedRange"] = {
        "equalsConstRange": sum(abs(x["range"] - x["constRange"]) < 0.006 for x in sel if x["range"] is not None),
        "equalsConstRangeMinusFwdOffset": sum(abs(x["range"] - (x["constRange"] - x["constFwd"])) < 0.006 for x in sel if x["range"] is not None),
        "n": sum(x["range"] is not None for x in sel),
        "others": Counter((x["name"], x["range"], x["constRange"], x["constFwd"]) for x in sel
                          if x["range"] is not None and abs(x["range"] - x["constRange"]) >= 0.006
                          and abs(x["range"] - (x["constRange"] - x["constFwd"])) >= 0.006).most_common(20)}
    rangeend = [x for x in end_rows if x["cls"] == "rangeEnd" and not x["reflected"]]
    rules["rangeEnd"] = {"n": len(rangeend),
                         "removalTickMinusExpected": Counter(-x["ticksBeforeExpected"] for x in rangeend if x["ticksBeforeExpected"] is not None).most_common(),
                         "travelMinusRange": stats([x["travel"] - x["range"] for x in rangeend if x["travel"] is not None]),
                         "elapsedMinusWorld_ms": stats([(x["elapsed"] - x["world"]) * 1000 for x in rangeend if x["elapsed"] is not None])}
    rules["removalVsExpectedEnd"] = {cls: Counter(x["ticksBeforeExpected"] for x in end_rows if x["cls"] == cls and not x["reflected"]).most_common(8)
                                     for cls in sorted({x["cls"] for x in end_rows})}
    for off in (0, -1):
        sel = [x for x in hit_rows if x["atTickOffset"] == off]
        rules[f"hitGeometry_charactersAtTick{off:+d}"] = {
            "n": len(sel),
            "endMinusRadii": stats([x["endMinusR"] for x in sel]),
            "segMinusRadii": stats([x["segMinusR"] for x in sel]),
            "prevMinusRadii": stats([x["prevMinusR"] for x in sel]),
            "endInside": sum(x["endMinusR"] <= 0.02 for x in sel),
            "segInsideOnly": sum(x["segMinusR"] <= 0.02 < x["endMinusR"] for x in sel),
            "neitherInside": sum(x["segMinusR"] > 0.02 for x in sel),
            "prevInside": sum(x["prevMinusR"] <= 0.02 for x in sel)}
    # Per type summaries.
    by = defaultdict(list)
    for x in end_rows:
        by[x["name"]].append(x)
    for name, xs in sorted(by.items()):
        sp = [y for y in spawn_rows if y["name"] == name and y["label"] == "ownerAtSpawn"]
        hs = [y for y in hit_rows if y["name"] == name and y["atTickOffset"] == 0]
        report["perObjectType"][name] = {
            "objects": len(xs), "classes": dict(Counter(x["cls"] for x in xs)),
            "speed": xs[0]["speed"], "syncedRanges": dict(Counter(x["range"] for x in xs)),
            "spawnFwdErrMedian": median([y["errFwd"] for y in sp]) if sp else None,
            "spawnSideErrMedian": median([y["errSide"] for y in sp]) if sp else None,
            "rangeEndTickDelta": dict(Counter(-x["ticksBeforeExpected"] for x in xs if x["cls"] == "rangeEnd" and x["ticksBeforeExpected"] is not None)),
            "removedAfterExpectedEnd": sum(1 for x in xs if x["ticksBeforeExpected"] is not None and x["ticksBeforeExpected"] < 0),
            "hitEndMinusRadiiMax": max((y["endMinusR"] for y in hs), default=None),
            "hitSegMinusRadiiMax": max((y["segMinusR"] for y in hs), default=None)}
    for name in sorted({x["name"] for x in hit_rows}):
        for off in (0, -1):
            sel = [x for x in hit_rows if x["name"] == name and x["atTickOffset"] == off]
            report["perObjectType"].setdefault(name, {})[f"hitResiduals_tick{off:+d}"] = {
                "n": len(sel), "radius": sel[0]["radius"], "spellRadius": sel[0]["spellRadius"],
                "endMinusRadiiMax": max(x["endMinusR"] for x in sel), "segMinusRadiiMax": max(x["segMinusR"] for x in sel),
                "segMinusRadiiP90": sorted(x["segMinusR"] for x in sel)[int(0.9 * (len(sel) - 1))],
                "prevMinusRadiiMin": min(x["prevMinusR"] for x in sel),
                "endInside": sum(x["endMinusR"] <= 0.03 for x in sel), "segInside": sum(x["segMinusR"] <= 0.03 for x in sel)}
    report["samples"] = {"hits": hit_rows[:40], "spawn": spawn_rows[:20],
                         "lateRemovals": [x for x in end_rows if x["ticksBeforeExpected"] is not None and x["ticksBeforeExpected"] < 0][:40],
                         "clockOutliers": sorted(clock_rows, key=lambda x: -abs(x["err"]))[:10]}
    out.write_text(json.dumps(report, indent=1, default=str) + "\n", encoding="utf-8")
    print(json.dumps(rules, indent=1, default=str)[:12000])


if __name__ == "__main__":
    main()
