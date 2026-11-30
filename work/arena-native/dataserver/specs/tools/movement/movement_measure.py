"""Rule checks for the movement spec (locomotion, Dash, TravelBuff, Knockback, KnockbackWallEffect).

Usage: python -I movement_measure.py <gameplay.json> <movement tracks.jsonl> <actors dir> <out.json>

Curve sampling here is a Python re-implementation of Unity's Hermite AnimationCurve, used only to score
replays. The server must call the retail sampler (`#vNb.#W7b.Sample`, see retail-client-reuse.md).
"""
import glob
import json
import math
import os
import sys
from collections import Counter, defaultdict
from pathlib import Path
from statistics import median

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parent))
from movement_family import by_name, family, load  # noqa: E402

DUMMY = 402645651
FLAG_MAP = {1: "IgnoreWalls", 2: "Immaterial", 4: "Interrupted", 8: "InvisibleHud", 16: "InvisibleModel",
            32: "Invulnerable", 64: "LockRotations", 128: "Unhittable"}
# TravelOptions flag -> character state it is expected to set
FLAG_STATE = {"Immaterial": "IsImmaterial", "Interrupted": "IsInterrupted", "InvisibleHud": "IsHudInvisible",
              "InvisibleModel": "IsModelInvisible", "Invulnerable": "IsInvulnerable", "LockRotations": "IsRotationImpaired",
              "Unhittable": "IsUnHitable"}


def pct(values, qs=(.5, .9, .99, 1.0)):
    v = sorted(values)
    if not v:
        return None
    return {f"p{int(q * 100)}": round(v[min(len(v) - 1, max(0, math.ceil(q * len(v)) - 1))], 4) for q in qs} | {"n": len(v)}


def sample(curve, t):
    """Unity AnimationCurve Hermite evaluation, clamped (Pre/PostInfinity 8)."""
    keys = curve["Nodes"]
    if t <= keys[0]["X"]:
        return keys[0]["Y"]
    if t >= keys[-1]["X"]:
        return keys[-1]["Y"]
    for a, b in zip(keys, keys[1:]):
        if a["X"] <= t <= b["X"]:
            dx = b["X"] - a["X"]
            s = (t - a["X"]) / dx
            m0, m1 = a["OutSlope"] * dx, b["InSlope"] * dx
            s2, s3 = s * s, s * s * s
            return (2 * s3 - 3 * s2 + 1) * a["Y"] + (s3 - 2 * s2 + s) * m0 + (-2 * s3 + 3 * s2) * b["Y"] + (s3 - s2) * m1
    return keys[-1]["Y"]


def flags(value):
    bits = int(str(value).split()[-1])
    return [n for b, n in FLAG_MAP.items() if bits & b]


def num(c, k, default=0.0):
    try:
        return float(c.get(k, default))
    except (TypeError, ValueError):
        return default


# ---------------------------------------------------------------- locomotion
def locomotion(actor_dir, gp_names):
    out = {"steady": [], "speedByChampion": defaultdict(Counter), "decel": [], "accelFirst": [], "slide": [], "speedVsState": Counter(),
           "lctDelta": Counter(), "frictionValues": Counter(), "missingEntityTicks": 0, "entityTicks": 0}
    for f in sorted(glob.glob(os.path.join(actor_dir, "261124*.json"))):
        d = json.load(open(f))
        for a, v in d["actors"].items():
            if v["type"] == DUMMY:
                continue
            st, rows = {}, []
            for t, fl in v["history"]:
                st = dict(st); st.update(fl)
                if rows and rows[-1][0] == t:
                    rows[-1] = (t, st, rows[-1][2] | set(fl))
                else:
                    rows.append((t, st, set(fl)))
                if "Friction" in fl:
                    out["frictionValues"][str(fl["Friction"])] += 1
            if rows:
                out["entityTicks"] += len(rows)
                out["missingEntityTicks"] += rows[-1][0] - rows[0][0] + 1 - len(rows)
            for i in range(1, len(rows)):
                (t1, s1, _), (t2, s2, f2) = rows[i - 1], rows[i]
                if t2 - t1 != 1 or "x" not in s1 or "x" not in s2:
                    continue
                if any(s.get(k) for s in (s1, s2) for k in ("IsTravelling", "IsMovementControlled", "IsCasting",
                                                             "IsMovementImpaired", "IsDead", "IsPostCasting")):
                    continue
                v1, v2 = s1.get("Velocity", [0, 0]), s2.get("Velocity", [0, 0])
                L1, L2 = math.hypot(*v1), math.hypot(*v2)
                c = s2.get("LastCommandTime", 0) - s1.get("LastCommandTime", 0)
                dx, dy = s2["x"] - s1["x"], s2["y"] - s1["y"]
                i1, i2 = s1.get("InputDirection", [0, 0]), s2.get("InputDirection", [0, 0])
                if L2 > 0.5 and v1 == v2 and i1 == i2 and math.hypot(*i2) > 0:
                    out["lctDelta"][round(c, 3)] += 1
                    err = math.hypot(dx - v2[0] * c, dy - v2[1] * c)
                    out["steady"].append(err)
                    out["speedByChampion"][gp_names.get(v["type"], str(v["type"]))][round(L2, 2)] += 1
                    ms = s2.get("MovementSpeed")
                    if ms is not None:
                        out["speedVsState"][round(L2 - ms, 2)] += 1
                    # wall slide: displacement shorter than V*c and orthogonal to the removed part
                    ex, ey = v2[0] * c, v2[1] * c
                    disp, exp = math.hypot(dx, dy), math.hypot(ex, ey)
                    if exp > 0.05 and disp < 0.9 * exp:
                        rx, ry = ex - dx, ey - dy
                        cos = (rx * dx + ry * dy) / (math.hypot(rx, ry) * disp) if disp > 1e-4 else None
                        expect_proj = (dx * ex + dy * ey) / exp if disp > 1e-4 else 0
                        out["slide"].append({"ratio": disp / exp, "cosRemovedVsDisp": cos,
                                             "dispEqualsProjection": abs(disp * disp - (dx * ex + dy * ey)) / (exp * exp)})
                # deceleration: input released, same direction, velocity drop per command second
                if math.hypot(*i2) == 0 and L1 > 0.3 and c > 0.02:
                    out["decel"].append((L1 - L2) / c)
                if math.hypot(*i1) == 0 and math.hypot(*i2) > 0 and L1 == 0 and c > 0.02 and s2.get("MovementSpeed") and L2 < s2["MovementSpeed"] - 0.02:
                    out["accelFirst"].append(L2 / c)
    lct = out.pop("lctDelta")
    slide = out.pop("slide")
    res = {
        "steadyStateResidual_disp_minus_Velocity_x_dLastCommandTime": pct(out.pop("steady"), (.5, .75, .9, .95, .99)),
        "lastCommandTimeDeltaTop": lct.most_common(10),
        "speedByChampionTop": {k: c.most_common(5) for k, c in out.pop("speedByChampion").items()},
        "abs(|Velocity|-MovementSpeed)_top": out.pop("speedVsState").most_common(8),
        "decelerationPerSecond": pct(out.pop("decel"), (.1, .25, .5, .75, .9)),
        "firstAccelerationTickPerSecond": pct(out.pop("accelFirst"), (.1, .25, .5, .75, .9)),
        "slideCandidates": len(slide),
        "slideDispIsProjection(|d|^2 - d.e)/|e|^2": pct([s["dispEqualsProjection"] for s in slide], (.25, .5, .75, .9)),
        "frictionValuesSent": dict(out.pop("frictionValues")),
        "entityTicks": out["entityTicks"], "ticksWithoutCharacterEntry": out["missingEntityTicks"],
    }
    return res


# ---------------------------------------------------------------- displacement objects
def pos_rows(track):
    rows = {}
    for p in track or []:
        if p.get("x") is not None:
            rows[p["t"]] = p
    return rows


def target_at(obj, tick, key="TargetPosition"):
    val = obj["spawnState"].get(key)
    for u in obj["updates"]:
        if u["tick"] <= tick and key in u["fields"]:
            val = u["fields"][key]
    return val


def analyse_motion(obj, meta, curves, kind):
    """Score pos(k) = P0 + (TP - P0) * curve(age/Duration) for one object."""
    c = meta["constants"]
    moved = obj["target"] if obj["target"] else obj["owner"]
    track = obj.get("targetTrack") if obj.get("target") and obj["target"] != obj["owner"] else obj.get("ownerTrack")
    rows = pos_rows(track)
    s = obj["spawnTick"]
    if s not in rows:
        return None
    pre = num(c, "PreWaitTime") if kind != "knockback" else 0.0
    dur = obj["spawnState"].get("Duration")
    if dur is None:
        return None
    end = obj["removalTick"]
    ms0 = rows[s]["ms"]
    # motion start: last tick whose age (after PreWait) <= 0
    start_tick = max(t for t in rows if t <= end and rows[t]["ms"] - ms0 <= pre * 1000 + 0.5) if end else s
    P0 = (rows[start_tick]["x"], rows[start_tick]["y"])
    curve_key = "ForceCurve" if kind == "knockback" else "PositionCurve"
    curve = curves.get(c.get(curve_key))
    curve2 = curves.get(c.get("ForceCurve2")) if c.get("LerpBetweenCurves") == "True" else None
    lerp = obj["spawnState"].get("LerpFactor", 0.0)
    res, lin_res, out_of_flight = [], [], []
    last_tp = None
    diverge = None
    prev_actual = prev_pred = None
    for t in sorted(rows):
        if t <= start_tick or end is None or t > end:
            continue
        tp = target_at(obj, t)
        if tp is None:
            continue
        last_tp = tp
        age = (rows[t]["ms"] - ms0) / 1000 - pre
        dur_t = target_at(obj, t, "Duration") or dur
        u = min(1.0, max(0.0, age / dur_t)) if dur_t > 0 else 1.0
        f = sample(curve, u) if curve else u
        if curve2:
            f = f + (sample(curve2, u) - f) * lerp
        px, py = P0[0] + (tp[0] - P0[0]) * f, P0[1] + (tp[1] - P0[1]) * f
        lx, ly = P0[0] + (tp[0] - P0[0]) * u, P0[1] + (tp[1] - P0[1]) * u
        e = math.hypot(rows[t]["x"] - px, rows[t]["y"] - py)
        if diverge is None and e > 0.1:
            a_step = math.hypot(rows[t]["x"] - prev_actual[0], rows[t]["y"] - prev_actual[1]) if prev_actual else None
            p_step = math.hypot(px - prev_pred[0], py - prev_pred[1]) if prev_pred else None
            diverge = {"tick": t - s, "age": round(age, 3), "u": round(u, 3), "actualStep": a_step, "predictedStep": p_step,
                       "stopped": bool(a_step is not None and p_step and a_step < 0.3 * p_step)}
        if diverge is None:
            res.append(e)
        lin_res.append(math.hypot(rows[t]["x"] - lx, rows[t]["y"] - ly))
        prev_actual, prev_pred = (rows[t]["x"], rows[t]["y"]), (px, py)
    if last_tp is None:
        return None
    first_tp = obj["spawnState"].get("TargetPosition")
    D = math.hypot(last_tp[0] - P0[0], last_tp[1] - P0[1])
    D_first = math.hypot(first_tp[0] - P0[0], first_tp[1] - P0[1]) if first_tp else None
    endpos = rows.get(end) if end else None
    end_err = math.hypot(endpos["x"] - last_tp[0], endpos["y"] - last_tp[1]) if endpos else None
    end_age = (rows[end]["ms"] - ms0) / 1000 - pre if end in rows else None
    # removal tick relative to the first tick with age >= Duration
    dur = target_at(obj, end if end else s, "Duration") or dur
    full = [t for t in sorted(rows) if t > start_tick and (rows[t]["ms"] - ms0) / 1000 - pre >= dur - 1e-6]
    removal_vs_full = (end - full[0]) if (end and full) else None
    hit_removal = obj["removal"] is not None and len(obj["removal"]) > 0
    return {"moved": moved, "P0": P0, "startTick": start_tick, "startOffsetTicks": start_tick - s, "Duration": dur,
            "distance": D, "distanceSpawnTarget": D_first, "residuals": res, "linearResiduals": lin_res,
            "endError": end_err, "endAge": end_age, "removalVsFullTick": removal_vs_full, "removalPayload": obj["removal"],
            "hasPayload": hit_removal, "targetUpdates": sum(1 for u in obj["updates"] if "TargetPosition" in u["fields"]),
            "curveUsed": curve is not None, "diverge": diverge,
            "forcedStop": next(({"tick": u["tick"] - s, "StoppedAge": u["fields"].get("StoppedAge")} for u in obj["updates"]
                                if u["fields"].get("ForcedStop")), None)}


def state_timeline(obj, moved_track_key):
    """Tick offsets (relative to spawn) at which character flags switch on/off during the object."""
    track = obj.get(moved_track_key) or []
    s, e = obj["spawnTick"], obj["removalTick"]
    out = {}
    for k in ("IsTravelling", "IsMovementControlled", "IsUnHitable", "IsImmaterial", "IsInvulnerable", "IsInterrupted",
              "IsMovementImpaired", "IsRotationImpaired", "IsHudInvisible", "IsModelInvisible", "IsStunned"):
        on = [p["t"] - s for p in track if p.get(k) is True]
        before = [p for p in track if p["t"] == s - 1]
        out[k] = {"on": (min(on), max(on)) if on else None, "trueBefore": bool(before and before[0].get(k))}
    sent_xy = [p["sentXY"] for p in track if s <= p["t"] <= (e or s)]
    vel = [p.get("Velocity") for p in track if s < p["t"] < (e or s)]
    return out, sent_xy, vel


def main():
    gp, tracks, actor_dir, out_path = sys.argv[1:5]
    objs = load(gp)
    fam = family(objs)
    names = by_name(objs)
    id_name = {int(k): v["Name"] for k, v in objs.items()}
    report = {"locomotion": locomotion(actor_dir, id_name)}

    per_type = defaultdict(lambda: defaultdict(list))
    flag_checks = defaultdict(Counter)
    sync_counts = defaultdict(Counter)
    objects = [json.loads(l) for l in open(tracks, encoding="utf-8")]
    for obj in objects:
        meta = fam[obj["objectTypeId"]]
        kind = "knockback" if set(meta["templates"]) & {"Knockback", "KnockbackWallEffect"} else (
            "dash" if "Dash" in meta["templates"] else "travel")
        r = analyse_motion(obj, meta, meta["curves"], kind)
        T = per_type[obj["objectName"]]
        T["kind"] = kind
        T["objects"].append(1)
        if r is None:
            T["unscored"].append(1)
            continue
        T["residualMedian"].append(median(r["residuals"]) if r["residuals"] else 0)
        T["residualMax"].append(max(r["residuals"]) if r["residuals"] else 0)
        T["linearResidualMedian"].append(median(r["linearResiduals"]) if r["linearResiduals"] else 0)
        T["allResiduals"].extend(r["residuals"])
        dv = r["diverge"]
        if dv is None:
            T["clean"].append(1)
        else:
            cls = ("stopped" if dv["stopped"] else "deviated") + ("+forcedStop" if r["forcedStop"] else "") + ("+payload" if r["hasPayload"] else "")
            T["divergeClass"].append(cls)
            T["divergeU"].append(dv["u"])
        if r["forcedStop"]:
            fs = r["forcedStop"]
            T["forcedStopAgeVsTick"].append(round((fs["StoppedAge"] or 0) - r["endAge"], 2) if r["endAge"] is not None else None)
        T["distance"].append(round(r["distance"], 2))
        if r["distanceSpawnTarget"] is not None:
            T["distanceSpawnTarget"].append(round(r["distanceSpawnTarget"], 2))
        T["Duration"].append(r["Duration"])
        T["startOffsetTicks"].append(r["startOffsetTicks"])
        T["targetUpdates"].append(r["targetUpdates"])
        T["removalVsFullTick"].append(r["removalVsFullTick"])
        T["payloadKeys"].append(",".join(sorted((r["removalPayload"] or {}).keys())) or "none")
        if r["endError"] is not None and not r["hasPayload"]:
            T["endErrorNoPayload"].append(r["endError"])
        if r["hasPayload"]:
            T["endAgeWithPayload"].append(round(r["endAge"], 3) if r["endAge"] is not None else None)
        # flags while travelling
        key = "targetTrack" if obj.get("target") and obj["target"] != obj["owner"] else "ownerTrack"
        tl, sent_xy, vel = state_timeline(obj, key)
        for k, v in tl.items():
            if v["on"] is not None:
                flag_checks[obj["objectName"]][f"{k}:on{v['on'][0]}..{v['on'][1]}"] += 1
            else:
                flag_checks[obj["objectName"]][f"{k}:never"] += 1
        sync_counts[kind]["ticks"] += len(sent_xy)
        sync_counts[kind]["xySent"] += sum(sent_xy)
        sync_counts[kind]["velocityNonZeroInFlight"] += sum(1 for v in vel if v and math.hypot(*v) > 0.01)
        sync_counts[kind]["velocitySamplesInFlight"] += len(vel)

    def summarise(name, T):
        c = fam[names[name]]["constants"]
        opt_keys = ("DashOptions", "PreDashOptions", "PostDashOptions") if T["kind"] == "dash" else (
            "PreTravelOptions", "TravelOptions", "PostTravelOptions")
        out = {"kind": T["kind"], "objects": len(T["objects"]), "unscored": len(T["unscored"]),
               "constants": {k: c.get(k) for k in ("Duration", "Range", "MaxRange", "MinRange", "DashMinRange", "UseMinRange",
                                                     "PreWaitTime", "PostWaitTime", "MinDuration", "UseDistanceFraction",
                                                     "CalculateTargetOnSpawn", "IsPiercing", "StopRange", "ForceCurve",
                                                     "LerpBetweenCurves", "PositionCurve") if k in c},
               "options": {k: flags(c[k]) for k in opt_keys if k in c},
               "residualPerTick(untilDivergence)": pct(T["allResiduals"]),
               "cleanObjects(maxResidual<=0.1)": len(T["clean"]),
               "divergedClasses": Counter(T["divergeClass"]).most_common(8),
               "divergeAtCurveFraction": pct(T["divergeU"], (0.0, .5, 1.0)) if T["divergeU"] else None,
               "objectMedianResidual(curve)": pct(T["residualMedian"], (.5, .9, 1.0)),
               "objectMedianResidual(linear)": pct(T["linearResidualMedian"], (.5, .9, 1.0)),
               "distance": pct(T["distance"], (0.0, .5, 1.0)) if T["distance"] else None,
               "distanceToSpawnTarget": pct(T["distanceSpawnTarget"], (0.0, .5, 1.0)) if T["distanceSpawnTarget"] else None,
               "durationsSynced": Counter(T["Duration"]).most_common(6),
               "startOffsetTicks": Counter(T["startOffsetTicks"]).most_common(4),
               "targetPositionUpdates": Counter(T["targetUpdates"]).most_common(4),
               "removalTickMinusFirstFullAgeTick": Counter(T["removalVsFullTick"]).most_common(6),
               "removalPayloadKeys": Counter(T["payloadKeys"]).most_common(5),
               "endErrorWithoutPayload": pct(T["endErrorNoPayload"]),
               "endAgeWhenPayload": Counter(T["endAgeWithPayload"]).most_common(6),
               "characterFlags": dict(sorted(flag_checks[name].items(), key=lambda kv: -kv[1])[:30])}
        return out

    report["objects"] = {n: summarise(n, T) for n, T in sorted(per_type.items(), key=lambda kv: -len(kv[1]["objects"]))}
    report["characterSyncDuringMotion"] = {k: dict(v) for k, v in sync_counts.items()}
    Path(out_path).write_text(json.dumps(report, indent=1, default=str) + "\n", encoding="utf-8")
    for n, o in report["objects"].items():
        print(n, o["objects"], "clean", o["cleanObjects(maxResidual<=0.1)"], o["residualPerTick(untilDivergence)"], o["divergedClasses"])


if __name__ == "__main__":
    main()
