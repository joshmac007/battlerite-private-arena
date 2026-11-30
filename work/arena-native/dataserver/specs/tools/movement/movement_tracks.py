"""Extract ground-truth tracks for every original v410 movement-family object.

Family (movement_family.py): descendants of Dash (1976537500), TravelBuff (282682464), Knockback and
KnockbackWallEffect. One JSON line per object: spawn state table, every later synced update, the removal
payload, and per-tick poses of the owner and of the Buff Target (the moved character) from 3 ticks before
the spawn to 6 ticks after the removal. Each pose row carries the transform x/y (sent only when it changed),
the synced NetworkMovement/SpellCollision flags, and the list of character fields actually sent that tick.

Also writes every champion's full delta history per recording (--actors) for the locomotion analysis.

Usage (repo root):
  python -I movement_tracks.py <gameplay.json> <headers.ndjson> <release index.json> <NetworkStructure.bin>
         <ProjectileTrace.exe> <out.jsonl> [--summary s.json] [--actors dir] [--clock clock.json]
"""
import argparse
import bisect
from collections import Counter, defaultdict
from concurrent.futures import ProcessPoolExecutor
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parent))
sys.path.insert(0, str(HERE.parents[3] / "combat"))
from movement_family import family, load  # noqa: E402
from projectile_tracks import value  # noqa: E402
from replay_world import Coverage, resolved_snapshots, stock_types  # noqa: E402

DUMMY = 402645651
POSE_FIELDS = ("Velocity", "InputDirection", "MovementSpeed", "IsTravelling", "IsMovementControlled",
               "IsMovementImpaired", "IsUnHitable", "IsImmaterial", "IsInvulnerable", "IsUntargetable", "IsDead",
               "Health", "CollisionFlags", "IsCasting", "CastingAbilityType", "AimDirection", "LastCommandTime",
               "IsInterrupted", "IsHudInvisible", "IsModelInvisible", "IsRotationImpaired", "ImmuneToHeals", "DisablePickUps",
               "Friction", "IsStunned", "IsSilenced", "IsRooted", "Shield")
BEFORE, AFTER = 3, 6


def removal_json(payload):
    if payload is None:
        return None
    return {str(k): (list(v) if isinstance(v, tuple) else v) for k, (kind, v) in payload.items()}


def process(job):
    header, registry, tracer, fam_ids = job
    path = Path(header["file"])
    types = stock_types(registry)
    champions = set(header["championIds"]) | {DUMMY}
    coverage = Coverage()
    millis = {}
    objects, live = [], {}
    order = []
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
                        if kind in fam_ids and (e, g) not in live:
                            obj = {"entity": [e, g], "objectTypeId": kind, "spawnTick": tick, "spawnMillis": ms,
                                   "removalTick": None, "removalMillis": None, "removal": None, "updates": []}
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
    history = defaultdict(list)
    errors = Counter()
    for row, item in zip(rows, order):
        if row["error"]:
            errors[("actor:" if item is None else "object:") + row["error"]] += 1
            continue
        fields = {k: value(v) for k, v in row["fields"].items()}
        if item is None:
            history[row["ent"], row["gen"]].append((row["tick"], fields))
            continue
        obj, tick, ms = item
        if not obj["updates"]:
            obj["spawnState"] = fields
        obj["updates"].append({"tick": tick, "millis": ms, "fields": fields})

    cumulative = {}
    for actor, hist in history.items():
        ticks, states, sent = [], [], []
        st = {}
        for t, f in hist:
            st = dict(st)
            st.update(f)
            if ticks and ticks[-1] == t:
                states[-1] = st
                sent[-1] = sent[-1] | set(f)
            else:
                ticks.append(t); states.append(st); sent.append(set(f))
        cumulative[actor] = (ticks, states, sent)

    def pose(actor, tick):
        ticks, states, sent = cumulative.get(actor, ([], [], []))
        i = bisect.bisect_right(ticks, tick) - 1
        if i < 0:
            return None
        st = states[i]
        keys = sorted(sent[i]) if ticks[i] == tick else []
        row = {"t": tick, "ms": millis.get(tick), "x": st.get("x"), "y": st.get("y"), "sentXY": "x" in keys}
        if row["x"] is None and isinstance(st.get("Position"), list):
            # Actors without a transform component (ArenaDummy) sync the Position state instead.
            row["x"], row["y"], row["sentXY"], row["fromPositionState"] = st["Position"][0], st["Position"][1], "Position" in keys, True
        for k in POSE_FIELDS:
            if k in st:
                row[k] = st[k]
        row["sent"] = [k for k in keys if k not in ("x", "y")]
        return row

    lines = []
    for obj in objects:
        spawn = obj.get("spawnState", {})
        meta = fam_ids[obj["objectTypeId"]]
        owner = tuple(spawn["Owner"]) if isinstance(spawn.get("Owner"), list) else None
        target = tuple(spawn["Target"]) if isinstance(spawn.get("Target"), list) else None
        end = obj["removalTick"] if obj["removalTick"] is not None else obj["spawnTick"] + 150
        line = {"recording": path.name, "entity": obj["entity"], "objectTypeId": obj["objectTypeId"],
                "objectName": meta["name"], "templates": meta["templates"],
                "owner": list(owner) if owner else None, "ownerChampion": actor_kind.get(owner),
                "target": list(target) if target else None, "targetChampion": actor_kind.get(target),
                "spawnTick": obj["spawnTick"], "spawnMillis": obj["spawnMillis"],
                "removalTick": obj["removalTick"], "removalMillis": obj["removalMillis"], "removal": obj["removal"],
                "spawnState": spawn, "updates": obj["updates"][1:]}
        for label, actor in (("ownerTrack", owner), ("targetTrack", target)):
            if actor in cumulative and (label == "ownerTrack" or actor != owner):
                line[label] = [p for p in (pose(actor, t) for t in range(obj["spawnTick"] - BEFORE, end + AFTER + 1)) if p]
        lines.append(line)
    actors = {f"{a[0]}:{a[1]}": {"type": actor_kind[a], "history": history[a]} for a in history}
    return {"recording": path.name, "lines": lines, "decodeErrors": dict(errors), "snapshots": coverage.snapshots,
            "tickMillis": {str(k): v for k, v in millis.items()}, "actors": actors, "map": header.get("map")}


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ("gameplay", "headers", "index", "registry", "tracer", "output"):
        cli.add_argument(name, type=Path)
    cli.add_argument("--summary", type=Path)
    cli.add_argument("--actors", type=Path)
    cli.add_argument("--clock", type=Path)
    cli.add_argument("--workers", type=int, default=5)
    a = cli.parse_args()
    fam = family(load(a.gameplay))
    fam_ids = {k: {"name": v["name"], "templates": v["templates"]} for k, v in fam.items()
               if set(v["templates"]) & {"Dash", "TravelBuff", "Knockback", "KnockbackWallEffect"}}
    headers = {Path(h["file"]).name: h for h in map(json.loads, a.headers.read_text("utf-8-sig").splitlines()) if h}
    index = json.loads(a.index.read_bytes())["recordings"]
    jobs = [(headers[r["recording"]], a.registry, a.tracer, fam_ids) for r in index]
    with ProcessPoolExecutor(max_workers=a.workers) as pool:
        results = list(pool.map(process, jobs))
    counts, classes = Counter(), defaultdict(Counter)
    with a.output.open("w", encoding="utf-8") as out:
        for r in results:
            for line in r["lines"]:
                out.write(json.dumps(line, separators=(",", ":")) + "\n")
                key = (line["objectTypeId"], line["objectName"], "/".join(line["templates"]))
                counts[key] += 1
                classes[key]["removed" if line["removalTick"] is not None else "notRemoved"] += 1
    if a.actors:
        a.actors.mkdir(parents=True, exist_ok=True)
        for r in results:
            (a.actors / (r["recording"] + ".actors.json")).write_text(
                json.dumps({"map": r["map"], "tickMillis": r["tickMillis"], "actors": r["actors"]}), encoding="utf-8")
    summary = {"output": a.output.name,
               "recordings": [{k: r[k] for k in ("recording", "decodeErrors", "snapshots")} | {"objects": len(r["lines"])}
                              for r in results],
               "familyTypesInData": len(fam_ids),
               "byObjectType": [{"objectTypeId": k[0], "objectName": k[1], "templates": k[2], "objects": n,
                                 "removal": dict(classes[k])} for k, n in sorted(counts.items(), key=lambda kv: -kv[1])],
               "totalObjects": sum(counts.values())}
    if a.summary:
        a.summary.write_text(json.dumps(summary, indent=1) + "\n", encoding="utf-8")
    if a.clock:
        a.clock.write_text(json.dumps({r["recording"]: r["tickMillis"] for r in results}), encoding="utf-8")
    print(json.dumps({k: summary[k] for k in ("recordings", "totalObjects")}, indent=1))


if __name__ == "__main__":
    main()
