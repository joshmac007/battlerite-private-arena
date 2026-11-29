"""Compare potion impact healing with independently identified enemy effects in the same retail tick."""
import argparse
import json
import math
import sqlite3
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories


def compare(original, private, game, reader, definitions, output):
    source = json.loads(original.read_bytes())
    simulation = json.loads(private.read_bytes())
    by_cast = {(r["recording"], r["release"]): r for r in simulation["rows"]}
    database = sqlite3.connect(definitions.resolve().as_uri()+"?mode=ro", uri=True)

    def constant(kind, name):
        row, = database.execute("select value from constants where object_id=? and name=?", (kind, name))
        return row[0]

    roots, event, storm, ignite = 833934912, 84456417, 29, 26
    root_effect = constant(roots, "ImpactEffect")
    damage = {k: float(constant(k, "Damage")) for k in (roots, storm, ignite)}
    database.close()
    results = []
    for rec in source["recordings"]:
        replay = game/"Battlerite/ClientReplays"/rec["recording"]
        objects, _ = object_histories(replay, game/"Battlerite/NetworkStructure.bin", reader,
                                     {roots, event, storm, ignite}, all_fields=True)
        for cast in rec["casts"]:
            if not cast["effects"]:
                continue
            target = tuple(cast["effects"][0]["target"])
            row = by_cast[rec["recording"], cast["release"]]
            t = cast["impact"]
            overlaps = []
            for obj in objects:
                kind = obj["type"]
                fields = obj["samples"][0]["fields"]
                if kind == event and obj["tick"] == t and fields.get("Effect") == root_effect and entity(fields["Target"]) == target:
                    overlaps.append(dict(ability="Thorn Dead Roots", evidence="targeted impact effect", object=obj["entity"], damage=damage[roots]))
                if kind == storm and obj["end"] == t and (obj.get("removal") or {}).get(-2094430326) == (6, target):
                    overlaps.append(dict(ability="Ashka Fire Storm", evidence="projectile removal names the victim", object=obj["entity"], damage=damage[storm]))
                if kind == ignite and obj["end"] and obj["tick"] < t < obj["end"] and entity(fields["Target"]) == target:
                    # Only use completed status lifetimes with the two following health pulses visible.
                    # A refreshed or shortened status gives no independent pulse clock here.
                    lifetime_ms = obj["endMillis"]-obj["millis"]
                    if (obj.get("removal") or {}).get(236468642) or abs(lifetime_ms-1000*float(fields["Duration"])) > 35:
                        continue
                    next_ticks = (2*t-obj["tick"], 3*t-2*obj["tick"])
                    changes = {e["tick"]: e["delta"] for e in cast["effects"][0]["healthChanges"]}
                    if next_ticks[1] == obj["end"] and all(changes.get(n) == -damage[ignite] for n in next_ticks):
                        overlaps.append(dict(ability="Ashka Ignite", evidence="inferred from target, full duration and two later health pulses",
                                             object=obj["entity"], applied=obj["tick"], laterPulseTicks=next_ticks, damage=damage[ignite]))
            right_target = row["expectedSeat"] == row["privateSeat"]
            heal = row["privateImpactHealing"]
            expected_net = heal - sum(o["damage"] for o in overlaps)
            geometry = None
            if not right_target:
                candidates = [a for a in cast["allies"] if not a["unhittable"]]
                distances = [(a["entity"], a["positions"][-2], math.dist(a["positions"][-2], cast["endpoint"])) for a in candidates]
                geometry = dict(endpoint=cast["endpoint"], candidates=[dict(actor=who, position=pos, distance=d) for who,pos,d in distances])
                if len(distances) == 2:
                    (_, a, da), (_, b, db) = distances
                    if a != b:
                        geometry["endpointDistanceToTie"] = abs(da**2-db**2)/(2*math.dist(a, b))
            results.append(dict(recording=rec["recording"], release=cast["release"], impact=t, target=target,
                                privateImpact=row["privateImpact"], recipientMatched=right_target, healingEvents=row["impactHeals"],
                                overlaps=overlaps, geometry=geometry, expectedNet=round(expected_net, 2), observedNet=round(row["originalNetHealing"], 2),
                                consistent=right_target and abs(expected_net-row["originalNetHealing"])<.051))
    matched = sum(r["consistent"] for r in results)
    output.write_text(json.dumps(dict(version=source["version"], applications=len(results), consistent=matched, results=results,
        scope="Health attribution at retail impact. Enemy damage is identified in the recording and deducted from private healing for comparison. It is not a replay of private enemy inputs. Timing and recipient comparisons are independent."), indent=2)+"\n")
    print(f"{matched}/{len(results)} health changes consistent after accounting for recorded enemy effects")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("original", "private", "game", "reader", "definitions", "output"):
        parser.add_argument(name, type=Path)
    compare(**vars(parser.parse_args()))
