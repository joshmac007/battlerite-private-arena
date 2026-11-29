"""Compare a generated private owner HUD with the complete retail table at a chosen tick."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess


def compare(args):
    index = json.loads(args.index.read_bytes())
    record, = [r for r in index["recordings"] if r["recording"] == args.recording]
    original, = [c for c in record["candidates"] if c["tick"] == args.tick and c["champion"] == args.champion and "table" in c]
    table = index["tables"][original["table"]]
    current = json.loads(subprocess.check_output([args.reader, "--generated-baseline", args.game, str(args.champion)]))
    owner = [current.pop("parent"), current.pop("generation")]
    digest = hashlib.sha256(json.dumps(current, sort_keys=True).encode()).hexdigest()
    differences = [k for k in sorted(table.keys() | current.keys()) if table.get(k) != current.get(k)]
    return {"gameplayVersion": record["gameplayVersion"], "matchType": record["matchType"], "recording": args.recording,
            "tick": args.tick, "champion": args.champion, "originalOwner": original["owner"], "privateOwner": owner,
            "originalTableSha256": original["table"], "privateTableSha256": digest, "differences": differences,
            "groups": len(table["groups"]), "abilityRows": len(table["abilities"]), "bindings": len(table["slots"]),
            "scope": "Decoded opening owner ability, group, charge and slot tables. The generated owner entity is assigned by the private room."}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("reader", "game", "index", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("recording")
    parser.add_argument("tick", type=int)
    parser.add_argument("champion", type=int)
    args = parser.parse_args()
    result = compare(args)
    args.output.write_text(json.dumps(result, indent=2)+"\n", encoding="utf8")
    print(result["abilityRows"], "ability rows;", result["bindings"], "bindings;", "differences", result["differences"])
    if result["differences"] or result["originalTableSha256"] != result["privateTableSha256"]:
        raise SystemExit(1)
