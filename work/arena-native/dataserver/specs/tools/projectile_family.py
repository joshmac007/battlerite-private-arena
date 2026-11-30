"""Resolve the retail Projectile family from a DumpGameplay JSON: inheritance, constants, synced states.

Usage: python -I projectile_family.py <gameplay.json> [--print]
Importable: family(path) -> {type_id: {...}}
"""
import json
import sys

TEMPLATES = {25: "Projectile", 528911895: "CurveProjectile2", 1176536188: "BouncingProjectile",
             1689949298: "AOEProjectile"}


def load(path):
    rows = json.load(open(path, encoding="utf-8-sig"))["GameObjects"]
    return {int(r["Id"]): r for r in rows}


def chain(objs, oid, seen=None):
    """Depth-first ancestry list (self first)."""
    out = []
    stack = [oid]
    while stack:
        cur = stack.pop(0)
        if cur in out or cur not in objs:
            continue
        out.append(cur)
        stack.extend(int(b) for b in objs[cur]["BaseTypes"])
    return out


def resolved_constants(objs, oid):
    values = {}
    for anc in reversed(chain(objs, oid)):
        for c in objs[anc]["Constants"]:
            values[c["Name"]] = (c["ValueType"], c["Value"])
    return values


def resolved_states(objs, oid):
    values = {}
    for anc in reversed(chain(objs, oid)):
        for s in objs[anc]["States"]:
            values[s["Name"]] = {"type": s["ValueType"], "sync": s["SyncType"], "default": s["Value"], "declaredBy": objs[anc]["Name"]}
    return values


def family(path):
    objs = load(path)
    # CurveProjectile has no fixed id in the brief; find it by name.
    templates = dict(TEMPLATES)
    for oid, r in objs.items():
        if r["Name"] == "CurveProjectile" and r["Path"] == "Templates":
            templates[oid] = "CurveProjectile"
    out = {}
    for oid, r in objs.items():
        anc = chain(objs, oid)
        hit = [a for a in anc if a in templates]
        if not hit:
            continue
        out[oid] = {"name": r["Name"], "path": r["Path"], "template": templates[hit[0]],
                    "templates": [templates[a] for a in hit], "ancestry": [objs[a]["Name"] for a in anc],
                    "constants": resolved_constants(objs, oid)}
    return out, objs, templates


if __name__ == "__main__":
    fam, objs, templates = family(sys.argv[1])
    if "--print" in sys.argv:
        for tid, name in templates.items():
            r = objs[tid]
            print("==", name, tid, "bases", [objs[int(b)]["Name"] for b in r["BaseTypes"] if int(b) in objs])
            for n, s in resolved_states(objs, tid).items():
                print("   state", n, s)
            for n, c in resolved_constants(objs, tid).items():
                print("   const", n, c)
            for c in r.get("Curves", []):
                print("   curve", json.dumps(c))
    from collections import Counter
    print(Counter(v["template"] for v in fam.values()))
