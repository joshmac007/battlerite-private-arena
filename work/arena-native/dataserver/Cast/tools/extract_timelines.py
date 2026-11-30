"""Dump per-tick champion Character deltas, world clock and attributed releases of the v410 original replays
into one compact TSV (gzip) that the C# CastGate replays against.

Usage: extract_timelines.py <out.tsv.gz>
Python: work/team-arena/editor/.venv/Scripts/python.exe -I

Lines (tab separated):
  W  <wireIndex> <typeId>                      NetworkStructure row order (CastingAbilityType is a wire index)
  REC <recording>
  T  <tick> <worldMillis>                      every world snapshot
  E  <tick> <ent> <gen> <champType> <k=v>\x1f<k=v>...   fields that changed in that snapshot (shipped client reader)
  R  <tick> <ent> <gen> <champType> <abilityId> <castObjectType>   attributed release (cast object spawn)
"""
import gzip
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
SPEC = HERE.parents[1] / "specs" / "tools" / "cast"
sys.path.insert(0, str(SPEC))
from replay_states import load_releases, REGISTRY, READER, REPLAYS, trace, stock_types  # noqa: E402
from replay_world import snapshots, Coverage  # noqa: E402


def main():
    out = Path(sys.argv[1])
    types = stock_types(REGISTRY)
    with gzip.open(out, "wt", encoding="utf-8", newline="\n") as f:
        for i, t in enumerate(types):
            f.write(f"W\t{i}\t{t}\n")
        for rec in load_releases():
            path = REPLAYS / rec["recording"]
            if not path.exists():
                print("missing", rec["recording"])
                continue
            f.write(f"REC\t{rec['recording']}\n")
            cov = Coverage()
            for _, tick, ms, _, _ in snapshots(path.read_bytes(), cov, REGISTRY):
                f.write(f"T\t{tick}\t{ms}\n")
            kinds = sorted({e["champion"] for e in rec["releases"]})
            hist = trace(path, REGISTRY, READER, [], kinds, full_history_types=kinds)
            n = 0
            for s in hist["samples"]:
                if not s["fields"]:
                    continue
                kv = "\x1f".join(f"{k}={v}" for k, v in s["fields"].items())
                f.write(f"E\t{s['tick']}\t{s['actor']}\t{s['generation']}\t{s['type']}\t{kv}\n")
                n += 1
            seen = set()
            for e in rec["releases"]:
                key = (tuple(e["owner"]), e["ability"], e["tick"])
                if key in seen:
                    continue
                seen.add(key)
                f.write(f"R\t{e['tick']}\t{e['owner'][0]}\t{e['owner'][1]}\t{e['champion']}\t{e['ability']}\t{e['object']}\n")
            print(rec["recording"], n, "entries", len(seen), "releases")


main()
