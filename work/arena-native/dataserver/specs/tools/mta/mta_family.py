"""Resolve the retail Melee / Throw / AreaObject (+ PBAoE, SingleTarget, Beam) families from a DumpGameplay JSON.

Usage: python -I mta_family.py <gameplay.json> [--print] [--objects]
Importable: family(path) -> (fam, objs, templates)
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from projectile_family import load, chain, resolved_constants, resolved_states  # noqa: E402

FIXED = {71616007: "Melee", 497338452: "Throw", 274893508: "AreaObject"}
BY_NAME = ("PBAoE", "SingleTarget", "Beam")


def family(path):
    objs = load(path)
    templates = dict(FIXED)
    for oid, r in objs.items():
        if r["Name"] in BY_NAME and r["Path"] == "Templates":
            templates[oid] = r["Name"]
    out = {}
    for oid, r in objs.items():
        anc = chain(objs, oid)
        hit = [a for a in anc if a in templates]
        if not hit:
            continue
        out[oid] = {"name": r["Name"], "path": r["Path"], "template": templates[hit[0]],
                    "templates": [templates[a] for a in hit], "ancestry": [objs[a]["Name"] for a in anc],
                    "constants": resolved_constants(objs, oid), "states": resolved_states(objs, oid),
                    "own": [c["Name"] for c in r["Constants"]]}
    return out, objs, templates


if __name__ == "__main__":
    fam, objs, templates = family(sys.argv[1])
    if "--print" in sys.argv:
        for tid, name in templates.items():
            r = objs[tid]
            print("==", name, tid, "ancestry", [objs[a]["Name"] for a in chain(objs, tid)])
            for n, s in resolved_states(objs, tid).items():
                print("   state", n, s["type"], s["sync"], s["default"], "<-", s["declaredBy"])
            for n, c in resolved_constants(objs, tid).items():
                print("   const", n, c)
            for c in r.get("Curves", []):
                print("   curve", json.dumps(c)[:300])
    if "--objects" in sys.argv:
        for oid, v in sorted(fam.items(), key=lambda kv: (kv[1]["template"], kv[1]["path"], kv[1]["name"])):
            if v["path"] == "Templates":
                continue
            print(v["template"], oid, v["path"], v["name"], "own:", ",".join(v["own"]))
    from collections import Counter
    print(Counter(v["template"] for v in fam.values()))
