"""Secondary projectile measurements: spawn/aim per type, walls, blockers, reflections, bounces,
AOE/curve lifetimes, damage timing.

Usage: python -I projectile_extra.py <gameplay.json> <tracks.jsonl> <clock.json> <out.json>
"""
import json
import math
import sys
from collections import Counter, defaultdict
from pathlib import Path
from statistics import median

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from projectile_family import family, resolved_states  # noqa: E402
from projectile_measure import curve_fn, sub, add, mul, dot, norm, stats  # noqa: E402


def main():
    gp, tracks, clock, out = map(Path, sys.argv[1:5])
    fam, objs, _ = family(gp)
    clocks = {r: {int(t): m for t, m in m_.items()} for r, m_ in json.loads(clock.read_text()).items()}
    rows = [json.loads(l) for l in tracks.open(encoding="utf-8")]
    entity_types = {}
    for r in rows:
        entity_types[(r["recording"], tuple(r["entity"]))] = r["objectName"]
    spawn = defaultdict(lambda: defaultdict(list))
    walls, blocked, reflects, bounces, aoe, curves, damage = [], Counter(), [], [], [], [], Counter()
    for r in rows:
        meta = fam[r["objectTypeId"]]
        c = meta["constants"]
        s = r["spawnState"]
        clk = clocks[r["recording"]]
        name = r["objectName"]
        tpl = meta["template"]
        rem = r.get("removal") or {}
        if tpl in ("Projectile", "BouncingProjectile") and "StartPosition" in s and "Direction" in s:
            d = s["Direction"]
            dn = mul(d, 1 / norm(d))
            sx, sy = map(float, c["SpawnOffset"][1].split())
            o = r.get("ownerAtSpawn") or {}
            if o.get("x") is not None and o.get("sampleTick") == r["spawnTick"]:
                off = sub(s["StartPosition"], (o["x"], o["y"]))
                spawn[name]["fwd"].append(dot(off, dn) - sy)
                spawn[name]["side"].append(dot(off, (dn[1], -dn[0])) - sx)
                aim = o.get("AimDirection")
                if aim and norm(aim):
                    spawn[name]["aim"].append(math.degrees(math.atan2(d[0] * aim[1] - d[1] * aim[0], dot(d, aim))))
            # Walls: contact point vs path.
            if "wallPoint" in rem and r["removalTick"] is not None and "Range" in s:
                speed = float(c["Speed"][1])
                rng = s["Range"]
                dur = rng / speed
                curve = curve_fn(objs, r["objectTypeId"], c["PositionCurve"][1])
                st = resolved_states(objs, r["objectTypeId"])
                mr = float(st["MapCollisionRadius"]["default"])
                start = s["StartPosition"]
                wp = rem["wallPoint"]
                rel = sub(wp, start)
                along = dot(rel, dn)
                lateral = dot(rel, (dn[1], -dn[0]))
                ageT = (clk[r["removalTick"]] - clk[r["spawnTick"]]) / 1000
                ageP = (clk[r["removalTick"] - 1] - clk[r["spawnTick"]]) / 1000
                tT = rng * curve(min(ageT / dur, 1))
                tP = rng * curve(min(ageP / dur, 1))
                nrm = rem.get("wallNormal")
                walls.append({"name": name, "along": along, "lateral": lateral, "travelT": tT, "travelPrev": tP,
                              "mapRadius": mr, "normal": nrm,
                              "alongMinusTravelT": along - tT, "alongMinusTravelPrev": along - tP,
                              "elapsedMinusAge": (rem.get("elapsedSeconds") or 0) - ageT,
                              "hasNormal": nrm is not None,
                              "normalDotDir": dot(nrm, dn) if nrm else None})
        if "blockedBy" in rem:
            blocked[(name, entity_types.get((r["recording"], tuple(rem["blockedBy"])), "nonProjectileObject"))] += 1
        if r["removalClass"] == "hit" and "Target" in rem and r["removalTick"] is not None:
            tr = next((ch for ch in r.get("characterTrack", []) if ch["entity"] == rem["Target"]), None)
            if tr:
                hp = {p[0]: p[3] for p in tr["poses"]}
                T = r["removalTick"]
                if None not in (hp.get(T), hp.get(T - 1)):
                    damage[(tr["Team"] == s.get("Team"),
                            "drop@T" if hp[T] < hp[T - 1] else "rise@T" if hp[T] > hp[T - 1] else
                            ("drop@T+1" if hp.get(T + 1) is not None and hp[T + 1] < hp[T] else "noChange"))] += 1
        ups = r["updates"]
        refl = [u for u in ups if "ReflectTime" in u["fields"]]
        if refl:
            u = refl[-1]
            reflects.append({"name": name, "spawnTick": r["spawnTick"], "reflectUpdateTick": u["tick"], "fields": u["fields"],
                             "serverCreateTime": s.get("ServerCreateTime"),
                             "worldAtUpdate": clk[u["tick"]] / 1000, "worldAtUpdatePrev": clk[u["tick"] - 1] / 1000,
                             "removalTick": r["removalTick"], "removal": rem,
                             "elapsedMinusSinceUpdate": (rem.get("elapsedSeconds") or 0) - (clk[r["removalTick"]] - clk[u["tick"]]) / 1000 if r["removalTick"] else None,
                             "elapsedMinusSinceSpawn": (rem.get("elapsedSeconds") or 0) - (clk[r["removalTick"]] - clk[r["spawnTick"]]) / 1000 if r["removalTick"] else None})
        if tpl == "BouncingProjectile":
            bounces.append({"name": name, "attributed": r["attributed"], "spawnState": {k: v for k, v in s.items() if k in ("FiredFrom", "IsDelayingBounce", "Range")},
                            "updates": [(u["tick"] - r["spawnTick"], {k: v for k, v in u["fields"].items() if k in ("IsDelayingBounce", "Direction", "StartPosition", "ServerCreateTime")}) for u in ups if any(k in u["fields"] for k in ("IsDelayingBounce", "ServerCreateTime"))],
                            "ticks": None if r["removalTick"] is None else r["removalTick"] - r["spawnTick"],
                            "elapsedMinusWorld": None if not r["removalTick"] or "elapsedSeconds" not in rem else rem["elapsedSeconds"] - (clk[r["removalTick"]] - clk[r["spawnTick"]]) / 1000,
                            "class": r["removalClass"]})
        if tpl == "AOEProjectile" and r["removalTick"] is not None:
            life = s.get("LifeTime")
            world = (clk[r["removalTick"]] - clk[r["spawnTick"]]) / 1000
            dist = norm(sub(s["TargetPosition"], s["StartPosition"])) if "TargetPosition" in s and "StartPosition" in s else None
            first_reach = next((t for t in range(r["spawnTick"], r["spawnTick"] + 400) if t in clk and (clk[t] - clk[r["spawnTick"]]) / 1000 >= life - 1e-6), None) if life else None
            aoe.append({"name": name, "lifeTime": life, "world": world, "distance": dist, "speed": float(c["Speed"][1]),
                        "distOverSpeed": None if dist is None else dist / float(c["Speed"][1]),
                        "removalMinusFirstTickAgeGeLife": None if first_reach is None else r["removalTick"] - first_reach})
        if tpl in ("CurveProjectile", "CurveProjectile2") and r["removalTick"] is not None:
            curves.append({"name": name, "spawnState": s, "updates": [(u["tick"] - r["spawnTick"], u["fields"]) for u in ups],
                           "world": (clk[r["removalTick"]] - clk[r["spawnTick"]]) / 1000, "removal": rem, "class": r["removalClass"]})
    report = {
        "spawnPerType": {n: {"fwdErr": stats(v["fwd"]), "sideErr": stats(v["side"]), "aimAngleDeg": stats(v["aim"])} for n, v in sorted(spawn.items())},
        "walls": {"n": len(walls), "lateral": stats([w["lateral"] for w in walls]),
                  "alongMinusTravelT": stats([w["alongMinusTravelT"] for w in walls]),
                  "alongMinusTravelPrev": stats([w["alongMinusTravelPrev"] for w in walls]),
                  "betweenPrevAndCurrent": sum(w["travelPrev"] - 0.05 <= w["along"] <= w["travelT"] + 0.05 for w in walls),
                  "withNormal": sum(w["hasNormal"] for w in walls),
                  "elapsedMinusAge_ms": stats([w["elapsedMinusAge"] * 1000 for w in walls]),
                  "byType": dict(Counter(w["name"] for w in walls)), "samples": walls[:15]},
        "blockedBy": [{"projectile": k[0], "blocker": k[1], "n": n} for k, n in blocked.most_common()],
        "hitHealthChange": {f"{'ally' if k[0] else 'enemy'}:{k[1]}": n for k, n in damage.items()},
        "reflections": reflects,
        "bounces": {"n": len(bounces), "elapsedMinusWorld_ms": stats([b["elapsedMinusWorld"] * 1000 for b in bounces if b["elapsedMinusWorld"] is not None]),
                    "samples": bounces[:12]},
        "aoe": {"n": len(aoe), "worldMinusLife_ms": stats([(a["world"] - a["lifeTime"]) * 1000 for a in aoe if a["lifeTime"]]),
                "lifeMinusDistOverSpeed": stats([a["lifeTime"] - a["distOverSpeed"] for a in aoe if a["lifeTime"] and a["distOverSpeed"] is not None]),
                "removalMinusFirstTickAgeGeLife": dict(Counter(a["removalMinusFirstTickAgeGeLife"] for a in aoe)), "samples": aoe[:8]},
        "curves": curves[:9],
    }
    out.write_text(json.dumps(report, indent=1, default=str) + "\n", encoding="utf-8")
    print(json.dumps({k: report[k] for k in ("walls", "blockedBy", "hitHealthChange", "bounces", "aoe")}, indent=1, default=str)[:9000])


if __name__ == "__main__":
    main()
