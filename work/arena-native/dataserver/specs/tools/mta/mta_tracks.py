"""Extract replay tracks for every original v410 Melee / Throw / AreaObject / PBAoE / SingleTarget / Beam object.

Reuses projectile_tracks.process (same decoder ProjectileTrace.exe, same per-tick characterTrack and typed
removal payloads); only the family differs. One JSON line per object.

Usage: python -I mta_tracks.py <gameplay.json> <headers.ndjson> <release index.json> <NetworkStructure.bin>
       <ProjectileTrace.exe> <out.jsonl> --summary <summary.json> [--workers N]
"""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ProcessPoolExecutor
import json
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parent))
sys.path.insert(0, str(HERE.parents[3] / "combat"))
from mta_family import family  # noqa: E402
import mta_process as mp  # noqa: E402


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ("gameplay", "headers", "index", "registry", "tracer", "output"):
        cli.add_argument(name, type=Path)
    cli.add_argument("--summary", type=Path)
    cli.add_argument("--clock", type=Path, help="write per-recording tick->millis map here")
    cli.add_argument("--workers", type=int, default=5)
    a = cli.parse_args()
    full, _, _ = family(a.gameplay)
    fam = {k: {"name": v["name"], "template": v["template"]} for k, v in full.items()}
    headers = {Path(h["file"]).name: h for h in map(json.loads, a.headers.read_text("utf-8-sig").splitlines()) if h}
    index = json.loads(a.index.read_bytes())["recordings"]
    jobs = [(headers[r["recording"]], r, a.registry, a.tracer, fam) for r in index]
    with ProcessPoolExecutor(max_workers=a.workers) as pool:
        results = list(pool.map(mp.process, jobs))
    counts, classes, keys = Counter(), defaultdict(Counter), defaultdict(Counter)
    with a.output.open("w", encoding="utf-8") as out:
        for r in results:
            for line in r["lines"]:
                out.write(json.dumps(line, separators=(",", ":")) + "\n")
                k = (line["objectTypeId"], line["objectName"], line["template"], line["attributed"])
                counts[k] += 1
                classes[k][line["removalClass"]] += 1
                keys[k][",".join(sorted((line["removal"] or {}).keys())) or "-"] += 1
    summary = {"output": a.output.name,
               "recordings": [{k: r[k] for k in ("recording", "missingReleases", "decodeErrors", "snapshots")} | {"objects": len(r["lines"])} for r in results],
               "byObjectType": [{"objectTypeId": k[0], "objectName": k[1], "template": k[2], "attributed": k[3], "objects": n,
                                 "removalClasses": dict(classes[k]), "removalKeys": dict(keys[k])}
                                for k, n in sorted(counts.items(), key=lambda kv: (kv[0][2], -kv[1]))],
               "byTemplate": dict(Counter(k[2] for k in counts.elements())),
               "totalAttributed": sum(n for k, n in counts.items() if k[3]),
               "totalUnattributed": sum(n for k, n in counts.items() if not k[3])}
    if a.summary:
        a.summary.write_text(json.dumps(summary, indent=1) + "\n", encoding="utf-8")
    if a.clock:
        a.clock.write_text(json.dumps({r["recording"]: r["tickMillis"] for r in results}), encoding="utf-8")
    print(json.dumps({k: summary[k] for k in ("recordings", "byTemplate", "totalAttributed", "totalUnattributed")}, indent=1))


if __name__ == "__main__":
    main()
