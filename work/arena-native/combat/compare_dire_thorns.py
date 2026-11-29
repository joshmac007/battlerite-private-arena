"""Compare the retail and private v410 Dire Thorns channel using recorded snapshots."""
import argparse
from collections import Counter
import json
from pathlib import Path
import subprocess

from replay_world import Coverage, snapshots, stock_types
from shield_dash_evidence import EquippedRites, entity_id, state_fields


DIRE, CHANNEL, BOLT, BARBS = 503632860, 111315539, 1613158271, 322727625
BARRAGE, BARRAGE_CHANNEL, BARRAGE_BOLT = 491882699, 1722273303, 1731431753
# Group boundaries and field sizes from the installed v410 state tables.
FORMS = {
    CHANNEL: ((5, 7, 12), (16, "label", 1, 1, 1, 7, 18, 7, 19, entity_id, entity_id, 14), 10, 11),
    BOLT: ((8, 9, 13, 14), (9, 11, 12, 10, 10, 32, 16, entity_id, 32, 7, 19, entity_id, 14, 1), 11, 12),
    BARBS: ((2, 4, 9), ("label", 1, 7, 18, 7, 19, entity_id, entity_id, 14), 7, 8),
}


def profile(recording, registry, through=None, barrage=False):
    ability, channel_type, bolt_type = (BARRAGE, BARRAGE_CHANNEL, BARRAGE_BOLT) if barrage else (DIRE, CHANNEL, BOLT)
    forms = {channel_type:FORMS[CHANNEL], bolt_type:FORMS[BOLT], BARBS:FORMS[BARBS]}
    types = stock_types(registry)
    rites = EquippedRites(types)
    coverage = Coverage()
    live, recent, casts = {}, {}, []
    for _, tick, millis, removed, changes in snapshots(recording.read_bytes(), coverage, registry):
        if through is not None and tick > through:
            break
        for entity, generation, payload in removed:
            event = live.pop((entity, generation), None)
            if event is not None:
                event["removedTick"] = tick
                event["removedWorldMillis"] = millis
                event["removalFields"] = payload
        rites.snapshot(removed, changes)
        spawns = [(types[wire], (ent, gen), bits) for ent, gen, wire, bits in changes
                  if wire and types[wire] in forms]
        for kind, key, bits in sorted(spawns, key=lambda spawn: spawn[0] != channel_type):
            if key in live:
                continue
            groups, widths, owner_slot, ability_slot = forms[kind]
            fields = state_fields(bits, groups, widths)
            if types[fields.get(ability_slot, 0)] != ability:
                continue
            owner = fields.get(owner_slot)
            if owner is None:
                continue
            event = {"entity": key, "tick": tick, "worldMillis": millis, "removedTick": None}
            live[key] = event
            if kind == channel_type:
                event.update(owner=owner, equippedBattlerites=rites.rites.get(owner), bolts=[], barbs=[])
                recent[owner] = event
                casts.append(event)
                continue
            channel = recent.get(owner)
            if channel is None or tick-channel["tick"] > 50:
                continue
            event["fromChannel"] = tick-channel["tick"]
            if kind == bolt_type:
                if 0 in fields:event["range"]=fields[0]/10
                if 5 in fields:
                    pos=fields[5]
                    event["start"]=[(pos&65535)/100-300,(pos>>16)/100-300]
                if 6 in fields:
                    heading=fields[6]
                    event["heading"]=[(heading&255)/100-1,(heading>>8)/100-1]
                channel["bolts"].append(event)
            else:
                event["target"] = fields.get(6)
                channel["barbs"].append(event)
    else:
        if through is not None:
            raise ValueError(f"{recording.name} ended before tick {through}")
    if coverage.failures:
        raise ValueError(f"{recording.name} has incomplete world snapshots: {coverage.failures}")
    patterns = Counter(tuple(b["fromChannel"] for b in c["bolts"]) for c in casts)
    lifetime = Counter(c["removedTick"]-c["tick"] for c in casts if c["removedTick"] is not None)
    impacts = Counter()
    for channel in casts:
        for bolt in channel["bolts"]:
            field = (bolt.get("removalFields") or {}).get(-2094430326)
            if not field or field[0] != 6 or not field[1][1]:
                continue
            tick, target = bolt["removedTick"], field[1]
            candidates = [status["tick"]-tick for status in channel["barbs"]
                          if status["target"] == target and abs(status["tick"]-tick) <= 1]
            offset = candidates[0] if len(candidates) == 1 else None
            bolt["barbsSpawnMinusImpactTick"] = offset
            impacts[offset] += 1
    return {"recording": recording.name, "throughTick": through, "snapshots": coverage.snapshots, "unparsedSnapshots": dict(coverage.failures),
            "casts": casts, "boltSpawnPatterns": [{"offsets": k, "channels": v} for k, v in patterns.most_common()],
            "channelLifetimeTicks": dict(sorted(lifetime.items())),
            "barbsTimingOnAttributedHits": [{"spawnMinusImpactTicks": k, "hits": v} for k,v in impacts.most_common()]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("original", "original_registry", "private", "private_registry", "output"):
        parser.add_argument(arg, type=Path)
    parser.add_argument("--private-through", type=int, help="Require and inspect a complete window through this tick.")
    args = parser.parse_args()
    reader=Path(__file__).resolve().parents[1]/"bootstrap"/"ArenaHeaders.exe"
    managed=args.original_registry.resolve().parents[1]/"Battlerite_Data"/"Managed"
    rows=subprocess.check_output([str(reader),str(managed),str(args.original),str(args.private)]).splitlines()
    headers={Path(row["file"]).resolve():row for row in map(json.loads,rows)}
    def metadata(recording):
        header=headers[recording.resolve()]
        if "error" in header:raise ValueError(f"Cannot read {recording.name}: {header['error']}")
        if header.get("version")!=410:raise ValueError("Dire Thorns tables require a gameplay v410 replay")
        return {k:header[k] for k in ("version","assetRevision","map","matchType","teamSize","complete")}
    original = profile(args.original, args.original_registry)
    private = profile(args.private, args.private_registry, args.private_through)
    original["header"]=metadata(args.original)
    private["header"]=metadata(args.private)
    def patterns(run):
        return {tuple(p["offsets"]) for p in run["boltSpawnPatterns"] if len(p["offsets"]) == 2}
    shared = sorted(patterns(original) & patterns(private))
    result = {"gameplayVersion": 410, "ability": DIRE, "retailName": "Leeching Thorns", "object": "DireThornsAbility",
              "original": original, "private": private,
              "sharedTwoBoltReleaseOffsets": shared,
              "scope": "Offsets are measured from the first recorded native channel spawn on each owner. The two matches have different targets, aim, map conditions and inputs. Projectile end and Barbs start are recorded separately. Missing removals and private input availability remain unknown.",
              "matchedAgainstRetail": False}
    args.output.write_text(json.dumps(result, indent=2)+"\n", "utf-8")
    print("Original and private channels:", len(original["casts"]), len(private["casts"]), "shared offsets:", shared)


if __name__ == "__main__":
    main()
