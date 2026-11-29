"""Join each original Searing Flight landing to its owner's Fire Ward and shield state."""
import argparse
import json
from collections import Counter
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories
from fireball_cast_timing import ashka_actor_fields
from replay_world import stock_wire


def compare(original, private, game, reader):
    registry = game / "Battlerite/NetworkStructure.bin"
    simulated = {(r["recording"], r["release"]): r for r in private["cases"]}
    rows = []
    for recording in original["recordings"]:
        casts = [c for c in recording["cases"] if c["ability"] == 47 and c["end"] is not None]
        if not casts:
            continue
        path = game / "Battlerite/ClientReplays" / recording["recording"]
        wards, coverage = object_histories(path, registry, reader, {400055458})
        assert not coverage.failures
        state = ashka_actor_fields(path, {(c["end"], *c["owner"]) for c in casts}, registry, reader)
        for c in casts:
            target = tuple(c["owner"])
            land = c["end"]
            matches = []
            for ward in wards:
                initial = ward["samples"][0]["fields"]
                if (ward["tick"] == land and entity(initial.get("Owner")) == entity(initial.get("Target")) == target
                        and int(initial["AbilityType"]) == stock_wire(registry, 47)):
                    matches.append({"entity": ward["entity"], "tick": ward["tick"], "removed": ward["end"],
                                    "duration": float(initial["Duration"])})
            fields = state.get((land, *target), (None, {}))[1]
            shield = float(fields["Shield"]) if "Shield" in fields else None
            sim = simulated.get((recording["recording"], c["release"]))
            rows.append({"recording": path.name, "release": c["release"], "owner": target, "land": land,
                         "equipped": 1357081579 in c["rites"], "wardsOnLanding": matches, "retailShield": shield,
                         "privateLandingShield": sim["privateLandingShield"] if sim else None,
                         "privateWardStartAge": sim["privateWardStartAge"] if sim else None})
    summary = {"originalCasts": len(rows), "equipped": sum(r["equipped"] for r in rows),
               "selfWardAtLanding": sum(len(r["wardsOnLanding"]) == 1 for r in rows),
               "landingShieldValues": dict(Counter(str(r["retailShield"]) for r in rows)),
               "comparableShieldValues": sum(r["retailShield"] is not None and r["privateLandingShield"] is not None for r in rows),
               "matchingShieldValues": sum(r["retailShield"] is not None and r["retailShield"] == r["privateLandingShield"] for r in rows)}
    return {"gameplayVersion": 410, "scope": "Original base Searing Flight. Shield is the public actor total at landing. An absent update is unknown. Private figures come from the paired room simulation.", "summary": summary, "cases": rows}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("original", "private", "game", "reader", "output"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    result = compare(json.loads(args.original.read_bytes()), json.loads(args.private.read_bytes()), args.game, args.reader)
    args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf8")
    print(result["summary"])
