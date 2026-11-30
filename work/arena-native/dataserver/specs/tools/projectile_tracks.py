"""Extract ground-truth tracks for every original v410 projectile-family object.

One JSON line per object whose type inherits Projectile / CurveProjectile / CurveProjectile2 /
BouncingProjectile / AOEProjectile. Attributed releases (from the v410 release index) carry
owner/ability/battlerites; other family spawns (sub-projectiles, bounces, channel missiles)
are emitted with "attributed": false.

Only SyncType.All fields are on the wire. Position, LastPosition, Duration, Radius, TargetPosition
(Projectile), CharacterTargetHit and IsReflected are *not* transmitted; the replay holds the spawn
state, every later change of a synced field, and the typed/untyped removal payload.

Usage (from repo root):
  python -I projectile_tracks.py <gameplay.json> <headers.ndjson> <release index.json> <NetworkStructure.bin>
         <ProjectileTrace.exe> <out.jsonl> [--summary <summary.json>] [--workers N]
"""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ProcessPoolExecutor
import json
from pathlib import Path
import re
import struct
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parents[2] / "combat"))
from projectile_family import family  # noqa: E402
from replay_world import Coverage, resolved_snapshots, stock_types  # noqa: E402

DUMMY = 402645651
# Untyped removal-payload keys observed on projectiles (hash -> role). Only "Target" has a
# recovered name; the others are labeled by the role established in combat/ArenaStockFrames.cs.
REMOVAL_KEYS = {
    -2094430326: "Target", -845891075: "elapsedSeconds", -1913042087: "missFlag",
    -6723727: "wallFlag", 262886846: "wallPoint", -1404948945: "wallNormal",
    -1157246415: "pierceTarget", 1661145854: "pierceCount", -613507725: "guideContact",
    1826388739: "blockedFlagA", 2083703273: "blockedFlagB", -1242974177: "blockedBy",
}
FLAGS = ("IsDead", "IsUntargetable", "IsInvulnerable", "IsUnHitable", "IsImmaterial", "IsHidden", "IsTravelling")
VEC = re.compile(r"^\{X:(\S+) Y:(\S+)\}$")
ENT = re.compile(r"^\{\s*Id:\s*(\d+)\s+Gen:\s*(\d+)\s*\}$")


def value(text):
    m = VEC.match(text)
    if m:
        return [float(m.group(1)), float(m.group(2))]
    m = ENT.match(text)
    if m:
        return [int(m.group(1)), int(m.group(2))]
    for cast in (int, float):
        try:
            return cast(text)
        except ValueError:
            pass
    return {"True": True, "False": False}.get(text, text)


def removal_json(payload):
    if payload is None:
        return None
    out = {}
    for key, (kind, val) in payload.items():
        name = REMOVAL_KEYS.get(key, str(key))
        out[name] = list(val) if isinstance(val, tuple) else val
    return out


def classify(rem):
    if rem is None:
        return "noPayload"
    if "Target" in rem:
        return "hit"
    if "pierceTarget" in rem:
        return "pierceHit"
    if "wallFlag" in rem or "wallPoint" in rem:
        return "wall"
    if "blockedBy" in rem:
        return "blocked"
    if "guideContact" in rem:
        return "guideContact"
    if "missFlag" in rem:
        return "rangeEnd"
    return "other"


def process(job):
    header, index, registry, tracer, fam = job
    path = Path(header["file"])
    types = stock_types(registry)
    champions = set(header["championIds"]) | {DUMMY}
    releases = {(tuple(e["entity"]), e["tick"]): e for e in index["releases"] if e["object"] in fam}
    coverage = Coverage()
    millis = {}
    objects, live = [], {}
    order = []  # one item per emitted entry: (obj, tick, ms) or None for an actor entry
    actor_kind = {}
    with tempfile.TemporaryDirectory() as tmp:
        batch = Path(tmp) / "entries.bin"
        with batch.open("wb") as out:
            def emit(tick, e, g, kind, bits):
                out.write(struct.pack("<6i", tick, e, g, kind, bits.n, bits.b))
                out.write(bits.p)
            for _, tick, ms, removed, changes in resolved_snapshots(path.read_bytes(), coverage, registry):
                millis[tick] = ms
                for e, g, payload in removed:
                    obj = live.pop((e, g), None)
                    if obj is not None:
                        obj.update(removalTick=tick, removalMillis=ms, removal=removal_json(payload))
                for e, g, w, b in changes:
                    if w:
                        kind = types[w] if w < len(types) else None
                        if kind in champions:
                            actor_kind[e, g] = kind
                        if kind in fam and (e, g) not in live:
                            rel = releases.get(((e, g), tick))
                            obj = {"entity": [e, g], "objectTypeId": kind, "spawnTick": tick, "spawnMillis": ms,
                                   "release": rel, "removalTick": None, "removalMillis": None, "removal": None,
                                   "updates": []}
                            objects.append(obj)
                            live[e, g] = obj
                    if (e, g) in live:
                        order.append((live[e, g], tick, ms))
                        emit(tick, e, g, live[e, g]["objectTypeId"], b)
                    elif (e, g) in actor_kind:
                        order.append(None)
                        emit(tick, e, g, actor_kind[e, g], b)
        if coverage.failures:
            raise ValueError(f"{path.name}: snapshot errors {dict(coverage.failures)}")
        kinds = sorted({o["objectTypeId"] for o in objects} | set(actor_kind.values()))
        subprocess.run([str(tracer), str(registry), str(batch), *map(str, kinds)], check=True)
        rows = [json.loads(line) for line in Path(str(batch) + ".jsonl").open()]
    if len(rows) != len(order):
        raise ValueError("decoded row count mismatch")
    history = defaultdict(list)  # actor -> [(tick, fields)]
    errors = Counter()
    for row, item in zip(rows, order):
        if row.get("trailing"):
            errors[("actor" if item is None else "object") + " trailing:" + row["trailing"]] += 1
        if item is None:
            if row["error"]:
                errors["actor:" + row["error"]] += 1
                continue
            history[row["ent"], row["gen"]].append((row["tick"], {k: value(v) for k, v in row["fields"].items()}))
            continue
        obj, tick, ms = item
        if row["error"]:
            errors["object:" + row["error"]] += 1
            continue
        fields = {k: value(v) for k, v in row["fields"].items()}
        # Projectile entries end with a single component-presence bit (1) and no transform payload.
        if not obj["updates"]:
            obj["spawnState"] = fields
        obj["updates"].append({"tick": tick, "millis": ms, "fields": fields})

    # Last-known actor state at a tick (delta-synced; carry forward).
    import bisect
    cumulative = {}
    for actor, hist in history.items():
        ticks, states, last_pos = [], [], []
        st, last = {}, None
        for t, f in hist:
            st = dict(st); st.update(f)
            if "x" in f:
                last = t
            if ticks and ticks[-1] == t:
                states[-1], last_pos[-1] = st, last
            else:
                ticks.append(t); states.append(st); last_pos.append(last)
        cumulative[actor] = (ticks, states, last_pos)

    def state_at(actor, tick):
        ticks, states, last_pos = cumulative.get(actor, ([], [], []))
        i = bisect.bisect_right(ticks, tick) - 1
        return (states[i], last_pos[i]) if i >= 0 else ({}, None)

    lines = []
    for obj in objects:
        meta = fam[obj["objectTypeId"]]
        rel = obj.pop("release")
        spawn = obj.get("spawnState", {})
        owner = tuple(rel["owner"]) if rel else (tuple(spawn["Owner"]) if isinstance(spawn.get("Owner"), list) else None)
        line = {"recording": path.name, "entity": obj["entity"], "objectTypeId": obj["objectTypeId"],
                "objectName": meta["name"], "template": meta["template"], "attributed": rel is not None,
                "owner": list(owner) if owner else None,
                "champion": rel["champion"] if rel else actor_kind.get(owner),
                "ability": rel["ability"] if rel else None,
                "equippedBattlerites": rel["equippedBattlerites"] if rel else None,
                "spawnTick": obj["spawnTick"], "spawnMillis": obj["spawnMillis"],
                "removalTick": obj["removalTick"], "removalMillis": obj["removalMillis"],
                "removal": obj["removal"], "removalClass": classify(obj["removal"]) if obj["removalTick"] is not None else "notRemoved",
                "spawnState": spawn, "updates": obj["updates"][1:]}
        if owner:
            for label, t in (("ownerAtSpawn", obj["spawnTick"]), ("ownerAtPreviousTick", obj["spawnTick"] - 1)):
                st, last = state_at(owner, t)
                line[label] = {"sampleTick": last, "x": st.get("x"), "y": st.get("y"),
                               "AimDirection": st.get("AimDirection"), "Team": st.get("Team"),
                               "CastingAbilityType": st.get("CastingAbilityType")}
        if obj["removalTick"] is not None:
            chars = []
            for actor, kind in actor_kind.items():
                hist = history.get(actor)
                if not hist or hist[0][0] > obj["removalTick"]:
                    continue
                for t in (obj["removalTick"], obj["removalTick"] - 1):
                    st, last = state_at(actor, t)
                    chars.append({"entity": list(actor), "type": kind, "atTick": t, "sampleTick": last,
                                  "x": st.get("x"), "y": st.get("y"), "Team": st.get("Team"),
                                  "Health": st.get("Health"), "IsDead": st.get("IsDead")})
            line["charactersAtRemoval"] = chars
        # Per-tick character poses during the flight (carried-forward deltas):
        # [tick, x, y, Health, flags] where flags lists the true collision-relevant booleans.
        last_tick = obj["removalTick"] if obj["removalTick"] is not None else obj["spawnTick"] + 90
        track = []
        for actor, kind in actor_kind.items():
            hist = history.get(actor)
            if not hist or hist[0][0] > last_tick:
                continue
            poses = []
            for t in range(obj["spawnTick"] - 1, last_tick + 1):
                st, last = state_at(actor, t)
                if st.get("x") is None:
                    continue
                flags = [k for k in FLAGS if st.get(k) is True]
                poses.append([t, st["x"], st["y"], st.get("Health"), flags])
            if poses:
                st, _ = state_at(actor, last_tick)
                track.append({"entity": list(actor), "type": kind, "Team": st.get("Team"), "poses": poses})
        line["characterTrack"] = track
        lines.append(line)
    missing = len(releases) - sum(1 for l in lines if l["attributed"])
    return {"recording": path.name, "lines": lines, "missingReleases": missing, "decodeErrors": dict(errors),
            "snapshots": coverage.snapshots, "tickMillis": {str(k): v for k, v in millis.items()}}


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ("gameplay", "headers", "index", "registry", "tracer", "output"):
        cli.add_argument(name, type=Path)
    cli.add_argument("--summary", type=Path)
    cli.add_argument("--clock", type=Path, help="write per-recording tick->millis map here")
    cli.add_argument("--workers", type=int, default=5)
    a = cli.parse_args()
    fam, _, _ = family(a.gameplay)
    headers = {Path(h["file"]).name: h for h in map(json.loads, a.headers.read_text("utf-8-sig").splitlines()) if h}
    index = json.loads(a.index.read_bytes())["recordings"]
    jobs = [(headers[r["recording"]], r, a.registry, a.tracer, fam) for r in index]
    with ProcessPoolExecutor(max_workers=a.workers) as pool:
        results = list(pool.map(process, jobs))
    counts = Counter()
    classes = defaultdict(Counter)
    with a.output.open("w", encoding="utf-8") as out:
        for r in results:
            for line in r["lines"]:
                out.write(json.dumps(line, separators=(",", ":")) + "\n")
                key = (line["objectTypeId"], line["objectName"], line["template"], line["attributed"])
                counts[key] += 1
                classes[key][line["removalClass"]] += 1
    summary = {"output": a.output.name,
               "recordings": [{k: r[k] for k in ("recording", "missingReleases", "decodeErrors", "snapshots")} | {"objects": len(r["lines"])} for r in results],
               "byObjectType": [{"objectTypeId": k[0], "objectName": k[1], "template": k[2], "attributed": k[3],
                                 "objects": n, "removalClasses": dict(classes[k])}
                                for k, n in sorted(counts.items(), key=lambda kv: -kv[1])],
               "totalAttributed": sum(n for k, n in counts.items() if k[3]),
               "totalUnattributed": sum(n for k, n in counts.items() if not k[3])}
    if a.summary:
        a.summary.write_text(json.dumps(summary, indent=1) + "\n", encoding="utf-8")
    if a.clock:
        a.clock.write_text(json.dumps({r["recording"]: r["tickMillis"] for r in results}), encoding="utf-8")
    print(json.dumps({k: summary[k] for k in ("recordings", "totalAttributed", "totalUnattributed")}, indent=1))


if __name__ == "__main__":
    main()
