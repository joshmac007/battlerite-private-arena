"""Link Molten Fist dash removals to same-tick self launches, knockbacks, slows and Blaze."""
import argparse
from collections import Counter
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories
from replay_world import stock_wire


ABILITY, DASH, LAUNCH, PUSH, SLOW, BLAZE = 64240820, 1979824997, 1627967686, 39, 37, 1749434834
KINDS = {LAUNCH: "rebound", PUSH: "knockback", SLOW: "slow", BLAZE: "blaze"}
DIVINE_SHIELD = 1313325511
DIVINE_SHIELD_IMPACT = "5da690ffc13ae9f44b232547a3c0e235"


def study(record, path, registry, reader):
    cases = [c for c in record["cases"] if c["ability"] == ABILITY]
    if not cases:
        return []
    impact_event = 84456417
    effects, coverage = object_histories(path, registry, reader, {DASH, impact_event, DIVINE_SHIELD, *KINDS}, all_fields=True)
    wire = str(stock_wire(registry, ABILITY))
    by_tick = {}
    contacts = {}
    for effect in effects:
        fields = effect["samples"][0]["fields"]
        if effect["type"] == impact_event:
            contacts.setdefault(effect["tick"], []).append(fields)
        if fields.get("AbilityType") == wire:
            by_tick.setdefault((effect["tick"], entity(fields.get("Owner"))), []).append(effect)
    shields = [e for e in effects if e["type"] == DIVINE_SHIELD]
    rows = []
    for c in cases:
        owner = tuple(c["owner"])
        dash, = [e for e in by_tick[c["release"], owner] if e["type"] == DASH and e["entity"] == c["entity"]]
        assert dash["end"] == c["end"]
        results = []
        for effect in by_tick.get((dash["end"], owner), []):
            if effect["type"] not in KINDS:
                continue
            samples = effect["samples"]
            fields = samples[0]["fields"]
            results.append({"kind": KINDS[effect["type"]], "target": entity(fields.get("Target")),
                            "entity": effect["entity"], "end": effect["end"], "initial": fields})
        defensive_impacts = []
        for event in contacts.get(dash["end"], []):
            if event.get("Effect") != DIVINE_SHIELD_IMPACT:
                continue
            target = entity(event.get("Target"))
            for shield in shields:
                state = shield["samples"][0]["fields"]
                if shield["tick"] <= dash["end"] <= (shield["end"] or dash["end"]) and entity(state.get("Target")) == target:
                    defensive_impacts.append({"target": target, "shieldOwner": entity(state.get("Owner")),
                                              "shieldEntity": shield["entity"], "start": shield["tick"], "end": shield["end"],
                                              "effect": event["Effect"]})
        rows.append({"recording": path.name, "version": record["gameplayVersion"], "matchType": record["matchType"],
                     "map": record["map"], "rites": c["rites"], "owner": owner, "release": c["release"],
                     "end": dash["end"], "dash": dash["samples"][0]["fields"], "removal": dash.get("removal"),
                     "effectsOnRemoval": results, "sameTickContactEvents": [f for f in contacts.get(dash["end"], [])
                         if owner in (entity(f.get("Owner")), entity(f.get("Target")))],
                     "sameTickDivineShieldImpacts": defensive_impacts, "unparsedSnapshots": dict(coverage.failures)})
    return rows


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("travel", "headers", "registry", "reader", "output"):
        parser.add_argument(name, type=Path)
    a = parser.parse_args()
    paths = {Path(h["file"]).name: Path(h["file"]) for h in map(json.loads, a.headers.read_text("utf-8-sig").splitlines())}
    rows = [case for r in json.loads(a.travel.read_bytes())["recordings"] if r["gameplayVersion"] == 410
            for case in study(r, paths[r["recording"]], a.registry, a.reader)]
    counts = Counter(e["kind"] for c in rows for e in c["effectsOnRemoval"])
    report = {"scope": "Original v410 casts, with same-tick status spawns attributed by both owner and ability. Object counts include multiple targets. Empty lists mean no such spawn was observed.",
              "effectCounts": dict(counts), "cases": rows}
    a.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print(len(rows), counts)
