"""Secondary movement rule checks: target clamps, travel duration, knockback parameters, stacking, after-effects.

Usage: python -I movement_extra.py <gameplay.json> <tracks.jsonl> <NetworkStructure.bin> <out.json>
"""
import json
import math
import sys
from collections import Counter, defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parent))
sys.path.insert(0, str(HERE.parents[3] / "combat"))
from movement_family import family, load, resolved_constants  # noqa: E402
from movement_measure import DUMMY, num, pct, pos_rows, target_at  # noqa: E402
from replay_world import stock_types  # noqa: E402

KB_KEYS = ("KnockbackType", "KnockbackDuration", "KnockbackRange", "KnockbackMoveFactor", "KnockbackCanCastAbilities",
           "KnockbackWallCollisionBuffType", "KnockbackWallCollisionBuffDuration")


def moved_rows(obj):
    tr = obj.get("targetTrack") if obj.get("target") and obj["target"] != obj["owner"] else obj.get("ownerTrack")
    return pos_rows(tr)


def knockback_sources(objs):
    """For every type that declares KnockbackDuration: (name, duration, range, type, movefactor) reachable from abilities."""
    out = defaultdict(list)
    for oid, row in objs.items():
        c = {k: v[1] for k, v in resolved_constants(objs, oid).items()}
        if "KnockbackDuration" in c:
            out[row["Name"]] = {k: c.get(k) for k in KB_KEYS}
    return out


def ability_links(objs, ability_id, depth=3):
    """Names of objects reachable from an ability through GameObjectTypeId constants."""
    seen, frontier = set(), [ability_id]
    for _ in range(depth):
        nxt = []
        for oid in frontier:
            if oid in seen or oid not in objs:
                continue
            seen.add(oid)
            for k, (vt, v) in resolved_constants(objs, oid).items():
                if vt == "GameObjectTypeId":
                    try:
                        nxt.append(int(v))
                    except ValueError:
                        pass
        frontier = nxt
    return {objs[o]["Name"] for o in seen if o in objs}


def main():
    gp, tracks, registry, out_path = sys.argv[1:5]
    objs = load(gp)
    fam = family(objs)
    types = stock_types(Path(registry))
    kb_sources = knockback_sources(objs)
    objects = [json.loads(l) for l in open(tracks, encoding="utf-8")]
    report = {}

    # ---- target clamp and duration rules for Dash / TravelBuff
    clamp = defaultdict(lambda: defaultdict(list))
    for o in objects:
        meta = fam[o["objectTypeId"]]
        if not set(meta["templates"]) & {"Dash", "TravelBuff"}:
            continue
        c = meta["constants"]
        rows = moved_rows(o)
        s = o["spawnTick"]
        if s not in rows or o["removalTick"] is None:
            continue
        pre = num(c, "PreWaitTime")
        ms0 = rows[s]["ms"]
        start = max(t for t in rows if t <= o["removalTick"] and rows[t]["ms"] - ms0 <= pre * 1000 + 0.5)
        P0 = (rows[start]["x"], rows[start]["y"])
        tp_first = o["spawnState"].get("TargetPosition")
        tp_last = target_at(o, o["removalTick"])
        if not tp_last:
            continue
        D = math.hypot(tp_last[0] - P0[0], tp_last[1] - P0[1])
        D_spawn = math.hypot(tp_first[0] - P0[0], tp_first[1] - P0[1]) if tp_first else None
        dur_last = target_at(o, o["removalTick"], "Duration")
        dur_first = o["spawnState"].get("Duration")
        C = clamp[o["objectName"]]
        C["D"].append(round(D, 3))
        if D_spawn is not None:
            C["Dspawn"].append(round(D_spawn, 3))
        C["durFirst"].append(dur_first); C["durLast"].append(dur_last)
        if "Dash" in meta["templates"]:
            lo = num(c, "DashMinRange") if c.get("UseMinRange") == "True" else 0.0
            hi = num(c, "Range", 10)
            C["DwithinRange"].append(lo - 0.02 <= D <= hi + 0.02)
            C["durEqualsConstant"].append(abs(dur_last - num(c, "Duration")) < 0.006)
        else:
            lo, hi = num(c, "MinRange"), num(c, "MaxRange", 5)
            if hi > 0:
                C["DwithinRange"].append(lo - 0.02 <= D <= hi + 0.02)
            if c.get("UseDistanceFraction") == "True" and hi > lo:
                frac = min(1.0, max(0.0, (D - lo) / (hi - lo)))
                pred = num(c, "MinDuration") + (num(c, "Duration") - num(c, "MinDuration")) * frac
                C["durLerpError"].append(round(abs(pred - dur_last), 3))
                pred2 = max(num(c, "MinDuration"), num(c, "Duration") * min(1.0, D / hi))
                C["durRatioError"].append(round(abs(pred2 - dur_last), 3))
            else:
                C["durEqualsConstant"].append(abs(dur_last - num(c, "Duration")) < 0.006)
        C["targetUpdateTicks"].append(tuple(sorted({u["tick"] - s for u in o["updates"] if "TargetPosition" in u["fields"]}))[:3])
    report["targetAndDuration"] = {
        n: {"objects": len(C["D"]), "distance": pct(C["D"], (0.0, .5, 1.0)), "distanceToSpawnTarget": pct(C["Dspawn"], (0.0, .5, 1.0)),
            "withinRangeClamp": f"{sum(C['DwithinRange'])}/{len(C['DwithinRange'])}" if C["DwithinRange"] else None,
            "durationEqualsConstant": f"{sum(C['durEqualsConstant'])}/{len(C['durEqualsConstant'])}" if C["durEqualsConstant"] else None,
            "durationLerpMinDurationToDuration_byRangeFraction_err": pct(C["durLerpError"], (.5, .9, 1.0)) if C["durLerpError"] else None,
            "durationRatioRule_err": pct(C["durRatioError"], (.5, .9, 1.0)) if C["durRatioError"] else None,
            "targetPositionUpdateTicks": Counter(C["targetUpdateTicks"]).most_common(4)}
        for n, C in clamp.items()}

    # ---- knockback parameters, direction, stacking and after effects
    kb = [o for o in objects if set(fam[o["objectTypeId"]]["templates"]) & {"Knockback", "KnockbackWallEffect"}]
    by_target = defaultdict(list)
    for o in kb:
        by_target[(o["recording"], tuple(o["target"] or ()))].append(o)
    per_source = defaultdict(lambda: defaultdict(list))
    overlap = Counter()
    after = Counter()
    for o in kb:
        rows = moved_rows(o)
        s = o["spawnTick"]
        ability = types[o["spawnState"]["AbilityType"]] if o["spawnState"].get("AbilityType", 0) < len(types) else None
        aname = objs[ability]["Name"] if ability in objs else str(ability)
        tp = o["spawnState"].get("TargetPosition")
        dur = o["spawnState"].get("Duration")
        key = o["objectName"] + " <- " + aname
        P = per_source[key]
        P["n"].append(1)
        P["duration"].append(dur)
        if o.get("targetChampion") == DUMMY:
            P["dummyTarget"].append(1)
        if s in rows and tp:
            P0 = (rows[s]["x"], rows[s]["y"])
            D = math.hypot(tp[0] - P0[0], tp[1] - P0[1])
            P["distance"].append(round(D, 2))
            own = {p["t"]: p for p in o.get("ownerTrack", [])}
            op = own.get(s - 1) or own.get(s)
            if op and op.get("x") is not None and D > 0.05 and o["owner"] != o["target"]:
                away = (P0[0] - op["x"], P0[1] - op["y"])
                la = math.hypot(*away)
                if la > 0.05:
                    cos = ((tp[0] - P0[0]) * away[0] + (tp[1] - P0[1]) * away[1]) / (D * la)
                    P["angleFromOwnerToTarget_deg"].append(round(math.degrees(math.acos(max(-1, min(1, cos)))), 1))
        reach = ability_links(objs, ability) if ability in objs else set()
        cands = [n for n in reach if n in kb_sources]
        match = [n for n in cands if abs(num(kb_sources[n], "KnockbackDuration", -1) - (dur or 0)) < 0.006]
        P["declaredBy"].append(",".join(sorted(match)) or ("candidates:" + ",".join(sorted(cands)) if cands else "none"))
        if match:
            src = kb_sources[match[0]]
            if "distance" in P and P["distance"]:
                P["distanceMinusKnockbackRange"].append(round(P["distance"][-1] - num(src, "KnockbackRange"), 2))
            P["knockbackTypeIsThisObject"].append(str(src.get("KnockbackType")) == str(o["objectTypeId"]))
        # stacking: another displacement on the same target that overlaps this one
        for other in by_target[(o["recording"], tuple(o["target"] or ()))]:
            if other is o or other["removalTick"] is None or o["removalTick"] is None:
                continue
            if s < other["spawnTick"] <= o["removalTick"]:
                ended_at_new = o["removalTick"] == other["spawnTick"]
                overlap["newerSpawnsWhileActive"] += 1
                overlap["olderRemovedOnNewerSpawnTick" if ended_at_new else "olderContinues"] += 1
                if ended_at_new:
                    overlap["olderRemovalPayload:" + ",".join(sorted((o["removal"] or {}).keys()))] += 1
        # stun / flags right after
        tr = {p["t"]: p for p in (o.get("targetTrack") or [])}
        e = o["removalTick"]
        if e is not None and e + 1 in tr:
            after["IsStunnedAfter" if tr[e + 1].get("IsStunned") else "notStunnedAfter"] += 1
            after["IsMovementControlledAfter" if tr[e + 1].get("IsMovementControlled") else "controlFreedAfter"] += 1
        if s + 1 in tr:
            for k in ("IsMovementControlled", "IsTravelling", "IsInterrupted", "IsUnHitable", "IsStunned", "IsMovementImpaired"):
                after[f"duringTick1:{k}={bool(tr[s + 1].get(k))}"] += 1
    report["knockbackBySource"] = {
        k: {"objects": len(P["n"]), "dummyTargets": len(P["dummyTarget"]), "durations": Counter(P["duration"]).most_common(4),
            "distance": pct(P["distance"], (0.0, .5, 1.0)) if P["distance"] else None,
            "angleBetweenPushAndOwnerToTarget_deg": pct(P["angleFromOwnerToTarget_deg"], (.5, .9, 1.0)) if P["angleFromOwnerToTarget_deg"] else None,
            "declaredBy": Counter(P["declaredBy"]).most_common(3),
            "distanceMinusKnockbackRange": pct(P["distanceMinusKnockbackRange"], (0.0, .5, 1.0)) if P["distanceMinusKnockbackRange"] else None,
            "knockbackTypeIsThisObject": f"{sum(P['knockbackTypeIsThisObject'])}/{len(P['knockbackTypeIsThisObject'])}"}
        for k, P in sorted(per_source.items(), key=lambda kv: -len(kv[1]["n"]))}
    report["knockbackStacking"] = dict(overlap)
    report["knockbackAfter"] = dict(after)
    report["knockbackSourcesDeclared"] = {n: v for n, v in sorted(kb_sources.items())}
    Path(out_path).write_text(json.dumps(report, indent=1, default=str) + "\n", encoding="utf-8")
    print(json.dumps({k: report[k] for k in ("targetAndDuration", "knockbackStacking", "knockbackAfter")}, indent=1, default=str)[:6000])
    for k, v in report["knockbackBySource"].items():
        print(k, v["objects"], v["durations"], v["distance"], v["angleBetweenPushAndOwnerToTarget_deg"], v["declaredBy"], v["distanceMinusKnockbackRange"], v["knockbackTypeIsThisObject"])


if __name__ == "__main__":
    main()
