"""Resolve the retail movement family (Dash, TravelBuff, Knockback, KnockbackWallEffect, Character movement)
from a DumpGameplay JSON: inheritance, resolved constants, synced states, curves.

Usage: python -I movement_family.py <gameplay.json> [--print TEMPLATE] [--out family.json]
Importable: load(path), family(objs) -> {type_id: {...}}
"""
import json
import sys
from collections import Counter
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
from projectile_family import chain, load, resolved_constants, resolved_states  # noqa: E402

TEMPLATES = {1976537500: "Dash", 282682464: "TravelBuff"}


def by_name(objs):
    return {r["Name"]: int(i) for i, r in objs.items()}


def descendants(objs, root):
    return [oid for oid in objs if root in chain(objs, oid)]


def curves(objs, oid):
    out = {}
    for anc in reversed(chain(objs, oid)):
        for c in objs[anc].get("Curves", []):
            out[c["GUID"]] = c
    return out


def family(objs):
    names = by_name(objs)
    roots = dict(TEMPLATES)
    for n in ("Knockback", "KnockbackWallEffect", "Character", "NetworkMovement", "Movement"):
        if n in names:
            roots[names[n]] = n
    fam = {}
    for root, rname in roots.items():
        for oid in descendants(objs, root):
            row = objs[oid]
            fam.setdefault(oid, {"name": row["Name"], "templates": [], "path": row.get("Path")})
            fam[oid]["templates"].append(rname)
    for oid, meta in fam.items():
        meta["constants"] = {k: v[1] for k, v in resolved_constants(objs, oid).items()}
        meta["constantTypes"] = {k: v[0] for k, v in resolved_constants(objs, oid).items()}
        meta["states"] = resolved_states(objs, oid)
        meta["chain"] = [objs[a]["Name"] for a in chain(objs, oid)]
        meta["curves"] = curves(objs, oid)
    return fam


if __name__ == "__main__":
    objs = load(sys.argv[1])
    fam = family(objs)
    if "--print" in sys.argv:
        t = sys.argv[sys.argv.index("--print") + 1]
        oid = by_name(objs)[t]
        m = fam.get(oid) or {"constants": {k: v[1] for k, v in resolved_constants(objs, oid).items()}, "states": resolved_states(objs, oid), "chain": [objs[a]["Name"] for a in chain(objs, oid)]}
        print("chain", m["chain"])
        for k, v in m["constants"].items():
            print("  C", k, v)
        for k, v in m["states"].items():
            print("  S", k, v["type"], v["sync"], v["default"], v["declaredBy"])
        for c in objs[oid].get("Curves", []):
            print("  curve", json.dumps(c))
        sys.exit(0)
    if "--out" in sys.argv:
        Path(sys.argv[sys.argv.index("--out") + 1]).write_text(json.dumps({str(k): v for k, v in fam.items()}, default=str))
    print(Counter(t for m in fam.values() for t in m["templates"]))
