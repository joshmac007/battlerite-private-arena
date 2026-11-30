"""Copy of projectile_tracks.process with MTA extensions (kept separate so the projectile tool stays untouched).

Differences from projectile_tracks.process:
  * characterTrack poses are [tick, x, y, Health, flags, AimDirection, AimDirectionOffset, Shield, AimLength, AimLengthOffset] and cover
    spawnTick-2 .. end+3 (area pulses and post-removal effects land after the last object tick);
  * the entity type of every entity referenced by TargetsHit / Targets / Target / GrippedTarget is resolved
    (`refTypes`), including non-champion objects such as orbs and pets;
  * the champion flags list is extended with the CC/state flags used by melee filters.
"""
from pathlib import Path
import re
import struct
import subprocess
import sys
import tempfile
import json
from collections import Counter, defaultdict

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
sys.path.insert(0, str(HERE.parents[3] / "combat"))
from projectile_tracks import DUMMY, value, removal_json, classify  # noqa: E402
from replay_world import Coverage, resolved_snapshots, stock_types  # noqa: E402

FLAGS = ("IsDead", "IsUntargetable", "IsInvulnerable", "IsUnHitable", "IsImmaterial", "IsHidden", "IsTravelling",
         "IsCountering", "IsStealthed", "IsStunned", "IsMovementImpaired", "IsSpellBlocking")
ENTS = re.compile(r"Id:\s*(\d+)\s+Gen:\s*(\d+)")
REF_FIELDS = ("TargetsHit", "Targets", "Target", "GrippedTarget", "FiredFrom", "PrimaryTarget")
TAIL = 3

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
    all_kind = {}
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
                        all_kind[e, g] = kind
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
                               "AimDirection": st.get("AimDirection"), "AimDirectionOffset": st.get("AimDirectionOffset"), "AimLength": st.get("AimLength"), "AimLengthOffset": st.get("AimLengthOffset"), "Team": st.get("Team"),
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
        last_tick = (obj["removalTick"] if obj["removalTick"] is not None else obj["spawnTick"] + 90) + TAIL
        track = []
        for actor, kind in actor_kind.items():
            hist = history.get(actor)
            if not hist or hist[0][0] > last_tick:
                continue
            poses = []
            for t in range(obj["spawnTick"] - 2, last_tick + 1):
                st, last = state_at(actor, t)
                if st.get("x") is None:
                    continue
                flags = [k for k in FLAGS if st.get(k) is True]
                poses.append([t, st["x"], st["y"], st.get("Health"), flags, st.get("AimDirection"), st.get("AimDirectionOffset"), st.get("Shield"), st.get("AimLength"), st.get("AimLengthOffset")])
            if poses:
                st, _ = state_at(actor, last_tick)
                track.append({"entity": list(actor), "type": kind, "Team": st.get("Team"), "poses": poses})
        line["characterTrack"] = track
        refs = {}
        for u in [{"fields": spawn}] + obj["updates"]:
            for f in REF_FIELDS:
                v = u["fields"].get(f)
                if v is None or v == "":
                    continue
                ids = [v] if isinstance(v, list) and len(v) == 2 and all(isinstance(i, int) for i in v) else [[int(a), int(b)] for a, b in ENTS.findall(str(v))]
                for i in ids:
                    refs[f"{i[0]}:{i[1]}"] = all_kind.get(tuple(i))
        line["refTypes"] = refs
        lines.append(line)
    missing = len(releases) - sum(1 for l in lines if l["attributed"])
    return {"recording": path.name, "lines": lines, "missingReleases": missing, "decodeErrors": dict(errors),
            "snapshots": coverage.snapshots, "tickMillis": {str(k): v for k, v in millis.items()}}
