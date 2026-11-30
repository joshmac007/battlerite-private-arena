"""Score live isolated drills from what the caster's client received, against the offline drill expectations.

Usage: score_live_drills.py <live-drills json (LiveDrillObserve)> [<more json> ...] [--out <report json>]

Ticks: offline expectations count from the drill start with the press on its age tick; live presses travel through the
client and arrive a few ticks later, so every expected tick is shifted by (live cast start - offline cast start). The
shift itself is reported (client-path latency). Targets are real champions (offline: TutorialDummy), so health and
energy are compared as deltas, as the plan's conventions say.
"""
import argparse
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
PLAN = ROOT / "outputs" / "Data host - live drill plan.json"
OFFLINE = ROOT / "outputs" / "Data host - drills.json"
SEAT_HERO = {"caster": 0, "enemy": 1, "ally": 2}
F = {n: i for i, n in enumerate(["AbilityCastCount", "IsCasting", "IsPostCasting", "CastingAbilityType", "Energy", "Health", "Shield", "Rage", "X", "Y"])}


def parse_expected(text):
    text = text.strip()
    m = re.fullmatch(r"t(-?\d+)(?:\+-(\d+(?:\.\d+)?))?", text)
    if m:
        return ("tick", int(m.group(1)), float(m.group(2)) if m.group(2) else 1.0)
    m = re.fullmatch(r"(-?\d+(?:\.\d+)?)(?:\+-(\d+(?:\.\d+)?))?", text)
    if m:
        return ("num", float(m.group(1)), float(m.group(2)) if m.group(2) else 0.51)
    return ("word", text, None)


def series(d, hero, field):
    out = []
    for row in d["ticks"]:
        h = row[2 + hero]
        out.append((row[0], row[1], None if h is None else h[F[field]]))
    return out


def first_change(s, after=1):
    prev = None
    for rel, ms, v in s:
        if rel < after or v is None:
            prev = v if rel >= after - 1 else prev
            continue
        if prev is not None and v != prev:
            return rel
        prev = v
    return None


def value_at(s, rel):
    best = None
    for r, ms, v in s:
        if r <= rel and v is not None:
            best = v
    return best


def tick_seconds(d):
    """Median envelope ms step between consecutive recorded ticks (the live server tick length), in seconds."""
    steps = sorted(b[1] - a[1] for a, b in zip(d["ticks"], d["ticks"][1:]) if b[0] == a[0] + 1)
    return steps[len(steps) // 2] / 1000.0 if steps else 1 / 30


def ms_at(d, rel):
    for row in d["ticks"]:
        if row[0] >= rel:
            return row[1]
    return d["ticks"][-1][1] if d["ticks"] else 0


def observe(d, check, seat, offline_meta):
    """Returns observed value for one check kind (None = not observable)."""
    hero = SEAT_HERO.get(seat or "caster", 0)
    cc = series(d, 0, "AbilityCastCount")
    ic = series(d, 0, "IsCasting")
    ab = offline_meta.get("ability")
    co = offline_meta.get("castObject")
    ct = series(d, 0, "CastingAbilityType")
    # The tested ability: its casting-ability field (windup/post), else its cast object (instant casts), else the first cast
    # of a single-input drill (prefix casts of chain drills are not the tested ability).
    start = next((r for r, ms, v in ct if r >= 1 and v == ab), None)
    if start is None and co:
        sp = [r for r, i, t in d["spawns"] if t == co]
        firsts = [x for x in (first_change(cc), next((r for r, ms, v in ic if r >= 1 and v == 1), None)) if x is not None]
        if sp and (offline_meta.get("_inputs", 1) == 1 or not firsts):
            start = sp[0]
        elif sp:
            start = sp[0]
    if start is None and offline_meta.get("_inputs", 1) == 1:
        cands = [x for x in (first_change(cc), next((r for r, ms, v in ic if r >= 1 and v == 1), None)) if x is not None]
        start = min(cands) if cands else None
    if check == "cast.started":
        return ("word", "yes" if start is not None else "no", start)
    if check == "cast.rejected":
        return ("word", "rejected" if start is None else "cast", start)
    post = next((r for (r, ms, v), (_, _, t) in zip(series(d, 0, "IsPostCasting"), ct) if start is not None and r >= start and v == 1 and (t == ab or not t)), None)
    spawn = next((r for r, i, t in d["spawns"] if t == co and (start is None or r >= start)), None)
    release = post if post is not None else spawn
    if check == "cast.release":
        return ("tick", release, start)
    if check == "energy.release":
        # offline energy.release = the energy change on the release tick (cost negative)
        en = series(d, 0, "Energy")
        # offline = the Released event's cost; live sees the client's energy delta, which also carries an on-hit EnergyGain
        # landing on the release tick (melee: Freya Bash, Thorn Root Claw +5), so only the decrease is the cost
        delta = (value_at(en, release) - value_at(en, release - 1)) if release is not None and value_at(en, release - 1) is not None else None
        # the server's Released event carries the cost exactly as offline reads it (kit-paid costs such as Astral Beam's
        # channel drain change the energy on the release tick without being the cast's cost)
        rel = [a for r, t, a in d.get("releases") or [] if t == ab and (start is None or r >= start)]
        if rel and delta is not None:
            return ("num", rel[0], start)
        return ("num", None if delta is None else min(0, delta), start)
    if check == "spawn.castObject":
        return ("tick", spawn, start)
    if check in ("hit", "hit.tick", "damage", "shield", "knockback", "knockback.distance"):
        hp = series(d, hero, "Health")
        sh = series(d, hero, "Shield")
        xs, ys = series(d, hero, "X"), series(d, hero, "Y")
        after = start if start is not None else 1
        # chain drills: offline excludes the prefix cast's hits (DrillRunner "prefix"); live, the prefix projectile can land
        # after the tested cast started, so count hits only from the tested cast object's spawn on
        if offline_meta.get("_inputs", 1) > 1 and spawn is not None and spawn - 1 > after:
            after = spawn - 1
        h0, s0 = value_at(hp, after), value_at(sh, after)
        x0, y0 = value_at(xs, after), value_at(ys, after)
        hit_tick = None
        for (r, ms, h), (_, _, s), (_, _, x), (_, _, y) in zip(hp, sh, xs, ys):
            if r <= after or h is None:
                continue
            moved = x is not None and x0 is not None and ((x - x0) ** 2 + (y - y0) ** 2) ** .5 > 0.3
            if h != h0 or (s or 0) != (s0 or 0) or moved:
                hit_tick = r
                break
        # A status spawned on the target (Target field, LiveDrillObserve) is a hit too: offline Hit events include hits
        # that change no health, shield or position (Molten Chains' Petrify).
        entity = (d.get("heroes") or [200, 210, 212, 214])[hero] if hero < 4 else None
        tagged = [sp[0] for sp, tg in zip(d["spawns"], d.get("targets") or []) if tg == entity and sp[0] > after]
        if tagged and (hit_tick is None or tagged[0] < hit_tick):
            hit_tick = tagged[0]
        # chain drills: the prefix link's projectile can still land after the tested cast object spawned (Jade RevolverShot at the
        # range edge); offline excludes prefix hits by type, so take the tested cast object's own first hit from the server log
        if offline_meta.get("_inputs", 1) > 1 and co and d.get("hits"):
            own = [r for r, t, src, tgt, a, note in d["hits"] if tgt == hero and t == co and r > after - 1]
            if own:
                hit_tick = own[0]
        if check == "hit":
            return ("word", "yes" if hit_tick is not None else "no", start)
        if check == "hit.tick":
            return ("tick", hit_tick, start)
        if check == "damage":
            lows = [h for r, ms, h in hp if r > after and h is not None]
            if not lows or h0 is None:
                return ("num", None, start)
            drop = h0 - min(lows)
            # offline damage = the tested cast object's direct hits only (DrillRunner: Note != "tick", isCo, no prefix):
            # take the client-observed drop and remove the server-logged DoT ticks and other sources (LiveDrillObserve hits)
            if d.get("hits") is not None:
                excl = sum(a for r, t, src, tgt, a, note in d["hits"]
                           if tgt == hero and r > after and (note == "tick" or src != 0 or (co and t != co)))
                drop = max(0.0, drop - excl)
            return ("num", round(drop, 2), start)
        if check == "shield":
            vals = [s for r, ms, s in sh if r > after and s is not None]
            return ("num", max(vals) if vals else None, start)
        dist = [((x - x0) ** 2 + (y - y0) ** 2) ** .5 for (r, ms, x), (_, _, y) in zip(xs, ys) if r > after and x is not None and x0 is not None]
        if check == "knockback":
            # offline counts the Knockback the hit installs even when it moves the target 0 m (Wind Bomb on its landing point):
            # a Knockback object spawned on the hero is a knockback too
            kb = any(t == "Knockback" and tg == entity for (r, i, t), tg in zip(d["spawns"], d.get("targets") or []) if r > after)
            return ("word", "yes" if (dist and max(dist) > 0.3) or kb else "no", start)
        return ("num", round(max(dist), 2) if dist else None, start)
    if check == "caster.displacement":
        xs, ys = series(d, 0, "X"), series(d, 0, "Y")
        # offline measures from the final press pose (a recast's source may have moved the caster: FrogLeap, Displace)
        p0 = start if (start is not None and offline_meta.get("_inputs", 1) > 1) else 1
        x0, y0 = value_at(xs, p0), value_at(ys, p0)
        last = [(x, y) for (r, ms, x), (_, _, y) in zip(xs, ys) if x is not None]
        return ("num", round(((last[-1][0] - x0) ** 2 + (last[-1][1] - y0) ** 2) ** .5, 2) if last and x0 is not None else None, start)
    if check == "energy.final":
        return ("num", value_at(series(d, hero, "Energy"), 10 ** 9), start)
    if check.startswith("remove:"):
        name = check.split(":", 1)[1]
        # the removal of the object spawned by the tested cast (offline: spawn at/after the final press, then its removal), not a
        # prefix link's object of the same type (Alysia Splinter chain)
        sp = next((i for r, i, t in d["spawns"] if t == name and (start is None or r >= start)), None)
        if sp is not None:
            return ("tick", next((r for r, i, t in d["removes"] if i == sp and (start is None or r >= start)), None), start)
        return ("tick", next((r for r, i, t in d["removes"] if t == name and (start is None or r >= start)), None), start)
    if check.startswith("buff:"):
        name = check.split(":", 1)[1]
        # on the checked seat's hero when the spawn carries a Target (RootClawControlBuff lands on the caster, not the enemy)
        entity = (d.get("heroes") or [200, 210, 212, 214])[hero] if hero < 4 else None
        targets = d.get("targets") or [-1] * len(d["spawns"])
        return ("word", "yes" if any(t == name and tg in (-1, entity) for (r, i, t), tg in zip(d["spawns"], targets)) else "no", start)
    if check.startswith("duration:"):
        name = check.split(":", 1)[1]
        # offline (DrillRunner) takes the first spawn at/after the final press, so a precondition buff that the tested cast
        # replaces (prebuff:Ignite, MaxPerOwnerOnTarget 1) is not the measured one
        sp = next(((r, i) for r, i, t in d["spawns"] if t == name and (start is None or r >= start)), None)
        if sp is None:
            return ("num", None, start)
        rm = next((r for r, i, t in d["removes"] if i == sp[1] and r >= sp[0]), None)
        return ("num", None if rm is None else round((ms_at(d, rm) - ms_at(d, sp[0])) / 1000.0, 3), start)
    return (None, None, start)


def score(live_files, out=None):
    plan = {d["id"]: d for d in json.loads(PLAN.read_text(encoding="utf-8"))["drills"]}
    offline = {s["id"]: s for s in json.loads(OFFLINE.read_text(encoding="utf-8"))["scenarios"]}
    results = []
    for f in live_files:
        live = json.loads(Path(f).read_text(encoding="utf-8"))
        for d in live["drills"]:
            # spawns: [rel, index, type] plus, from newer LiveDrillObserve builds, the Target hero index
            d["targets"] = [sp[3] if len(sp) > 3 else -1 for sp in d["spawns"]]
            d["spawns"] = [sp[:3] for sp in d["spawns"]]
            d["heroes"] = live.get("heroes")
            did = d["id"] if d["id"] in plan else d["id"].replace("_", " ")   # schedules write "Shen_Rao" for "Shen Rao"
            p, o = plan.get(did), offline.get(did, {})
            if not p:
                continue
            own = [i for i in p["inputs"] if i["seat"] == 0]
            tested = [i for i in own if (i.get("note") or "").startswith("cast ")]
            press = (tested[-1] if tested else own[-1])["ageTicks"] if own else 0
            o = dict(o); o["_inputs"] = len(own)
            # client shift = live cast start - offline cast start (offline "cast.started" observed "yes tNN"); the offline sim
            # buffers an early chain press, so its cast start can be later than the press tick
            off_start = next((c.get("observed") for c in o.get("checks", []) if c["check"] == "cast.started"), None)
            m = re.match(r"yes t(-?\d+)", str(off_start or ""))
            if m:
                press = int(m.group(1))
            checks, shift = [], None
            for e in p["expect"]:
                lhs, rhs = e.split(" = ", 1)
                check, _, seat = lhs.partition("@")
                kind, exp, tol = parse_expected(rhs)
                okind, obs, start = observe(d, check, seat, o)
                if start is not None:
                    shift = start - press
                status = "unscored"
                if okind is not None and obs is not None:
                    if kind == "tick":
                        status = "pass" if abs(obs - (exp + (shift or 0))) <= tol else "fail"
                    elif kind == "num":
                        # Offline durations are the buff's nominal Duration (spawn event amount); live durations are measured
                        # spawn-to-removal on the client's tick clock, so they carry up to one server tick of quantisation.
                        if check.startswith("duration:"):
                            tol = tol + tick_seconds(d)
                        status = "pass" if abs(float(obs) - exp) <= tol else "fail"
                    else:
                        status = "pass" if (str(obs) == exp or (check == "cast.rejected" and obs == "rejected")) else "fail"
                elif okind is not None:
                    status = "fail" if not (kind == "word" and exp == "no") else "pass"
                off = next((c["status"] for c in o.get("checks", []) if c["check"] == check and (c.get("seat") or "") == (seat or "")), None)
                checks.append({"check": lhs, "expected": rhs, "observed": obs, "live": status, "offline": off})
            scored = [c for c in checks if c["live"] != "unscored"]
            live_status = "pass" if scored and all(c["live"] == "pass" for c in scored) else "fail" if scored else "unscored"
            results.append({"id": d["id"], "run": live["run"], "clientShiftTicks": shift, "live": live_status, "offline": o.get("status"), "checks": checks})
    summary = {
        "drills": len(results),
        "livePass": sum(r["live"] == "pass" for r in results),
        "offlinePass": sum(r["offline"] == "pass" for r in results),
        "bothPass": sum(r["live"] == "pass" and r["offline"] == "pass" for r in results),
        "offlinePassLiveFail": [r["id"] for r in results if r["offline"] == "pass" and r["live"] != "pass"],
        "offlineFailLivePass": [r["id"] for r in results if r["offline"] != "pass" and r["live"] == "pass"],
    }
    diff = {}
    for r in results:
        for c in r["checks"]:
            if c["offline"] == "pass" and c["live"] == "fail":
                k = re.sub(r"[:@].*", "", c["check"])
                diff[k] = diff.get(k, 0) + 1
    summary["checksOfflinePassLiveFailByKind"] = dict(sorted(diff.items(), key=lambda kv: -kv[1]))
    shifts = [r["clientShiftTicks"] for r in results if r["clientShiftTicks"] is not None]
    summary["clientShiftTicks"] = {s: shifts.count(s) for s in sorted(set(shifts))}
    report = {"summary": summary, "drills": results}
    if out:
        Path(out).write_text(json.dumps(report, indent=1), encoding="utf-8")
    return report


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("live", nargs="+", type=Path)
    ap.add_argument("--out", type=Path)
    a = ap.parse_args()
    r = score(a.live, a.out)
    print(json.dumps(r["summary"], indent=1)[:4000])
