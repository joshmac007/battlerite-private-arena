"""Index Shield Dash release objects in original Arena captures, preserving evidence gaps."""
import argparse
import json
from pathlib import Path

from replay_world import Coverage, snapshots, stock_types
from shield_dash_evidence import ABILITY, DASH, EXTENDED_ABILITY, EXTENDED_DASH, ShieldDashEvidence


def index(headers, game, extended=False):
    registry = {409: game / "Old/409/NetworkStructure.bin", 410: game / "Battlerite/NetworkStructure.bin"}
    rows = []
    for header in headers:
        path = Path(header["file"])
        version = header.get("version")
        row = {"recording": path.name, "gameplayVersion": version, "map": header.get("map"),
               "championIds": header.get("championIds")}
        rows.append(row)
        if "error" in header or version not in registry:
            row["unindexed"] = header.get("error", "Unknown gameplay registry")
            continue
        if 1422481252 not in header["championIds"]:
            row["status"] = "No Bakko in recording header"
            continue
        types = stock_types(registry[version])
        travel_type,ability_type=(EXTENDED_DASH,EXTENDED_ABILITY) if extended else (DASH,ABILITY)
        dash = types.index(travel_type)
        evidence=ShieldDashEvidence(types,travel_type,ability_type)
        coverage = Coverage()
        releases = {}
        same_tick = 0
        for _, tick, _, removed, changes in snapshots(path.read_bytes(), coverage, registry[version]):
            if any(fields for _, _, fields in removed) and any(wire for _, _, wire, _ in changes):
                same_tick += 1
            for entity, gen, wire, _ in changes:
                if wire == dash:
                    releases.setdefault((entity, gen), tick)
            evidence.snapshot(tick,removed,changes)
        row.update(ability="Shield Dash (Raging Ram)" if extended else "Shield Dash",
                   abilityId=ability_type, event="first snapshot of native travel object",
                   releases=[evidence.releases.get(key,{"tick":tick,"entity":key[0],"generation":key[1],
                             "owner":None,"equippedBattlerites":None}) for key,tick in releases.items()],
                   snapshots=coverage.snapshots, decodedSnapshots=coverage.decoded, removalTables=coverage.payloads,
                   snapshotsWithRemovalTableAndSpawn=same_tick, unparsedSnapshots=dict(coverage.failures),
                   firstUnparsedTick=coverage.first_failed_ticks)
    return rows


if __name__ == "__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for arg in ("headers", "game", "output"):
        cli.add_argument(arg,type=Path)
    cli.add_argument("--raging-ram",action="store_true",help="Inspect the alternate travel object and ability from the Raging Ram rite.")
    args=cli.parse_args()
    source=[json.loads(line) for line in args.headers.read_text("utf-8-sig").splitlines() if line]
    rows=index(source,args.game,args.raging_ram)
    args.output.write_text(json.dumps(rows,indent=2)+"\n","utf-8")
    scanned=[r for r in rows if "releases" in r]
    print(len(scanned),"Bakko captures;",sum(len(r["releases"]) for r in scanned),"Shield Dash travel objects;",
          sum(r["snapshots"]-r["decodedSnapshots"] for r in scanned),"unparsed snapshots")
