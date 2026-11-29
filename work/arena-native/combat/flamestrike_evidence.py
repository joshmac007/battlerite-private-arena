"""Trace the delayed Flamestrike area, its recipients and the caster in original matches."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories
from replay_world import stock_wire


ABILITY, AREA, STUN, DUMMY = 776026463, 555071340, 34, 402645651


def sample_at(actor, field, tick):
    for row in reversed(actor["samples"]):
        if row["tick"] <= tick and field in row["fields"]:
            return {"tick": row["tick"], "value": row["fields"][field]}


def study(record, header, registry, reader):
    releases = [r for r in record["releases"] if r["champion"] == 1 and r["ability"] == ABILITY]
    if not releases:
        return []
    path = Path(header["file"])
    effects, coverage = object_histories(path, registry, reader, {AREA, STUN})
    areas = {(tuple(e["entity"]), e["tick"]): e for e in effects if e["type"] == AREA}
    casts = [areas[tuple(r["entity"]), r["tick"]] for r in releases]
    # Inspect the complete area lifetimes and retain actor deltas up through impact.
    actors, _ = object_histories(path, registry, reader, set(header["championIds"]) | {DUMMY},
                                through_tick=max(c["end"] for c in casts), all_fields=True)
    actors = {tuple(a["entity"]): a for a in actors}
    wire = str(stock_wire(registry, ABILITY))
    results = []
    for release, area in zip(releases, casts):
        start, impact = area["tick"], area["end"]
        owner = tuple(release["owner"])
        caster = actors[owner]
        launch = area["samples"][0]["fields"]
        if entity(launch.get("Owner")) != owner or launch["AbilityType"] != wire:
            raise ValueError("Original area attribution disagrees with the release index")
        flags = [s for s in caster["samples"] if start-25 <= s["tick"] < start
                 and s["fields"].get("IsCasting") == "True" and s["fields"].get("CastingAbilityType") == wire]
        clear = next((s["tick"] for s in caster["samples"] if start < s["tick"] <= impact
                      and s["fields"].get("IsPostCasting") == "False"), None)
        stuns = []
        for effect in effects:
            if effect["type"] != STUN or effect["tick"] != impact:
                continue
            state = effect["samples"][0]["fields"]
            if entity(state.get("Owner")) == owner and state.get("AbilityType") == wire:
                stuns.append({"target": entity(state.get("Target")), "entity": effect["entity"],
                              "start": impact, "end": effect["end"], "durationField": state.get("Duration")})
        changes = []
        for actor_id, actor in actors.items():
            after = sample_at(actor, "Health", impact)
            if after is None or after["tick"] != impact:
                continue
            before = sample_at(actor, "Health", impact-1)
            if before is None or before["value"] != after["value"]:
                changes.append({"actor": actor_id, "type": actor["type"], "before": before, "after": after})
        results.append({"recording": path.name, "version": record["gameplayVersion"], "map": record["map"], "matchType": record["matchType"],
                        "rites": release["equippedBattlerites"], "owner": owner, "area": area["entity"],
                        "firstObservedCast": flags[0]["tick"] if flags else None, "release": start,
                        "firstObservedPostCastClear": clear, "impactTick": impact, "impactMillis": area["endMillis"],
                        "releaseMillis": area["millis"], "launch": launch, "attributedStuns": stuns,
                        "sameTickHealthChanges": changes, "lastEnergyBeforeImpact": sample_at(caster, "Energy", impact-1),
                        "lastEnergyAtImpact": sample_at(caster, "Energy", impact), "unparsedSnapshots": dict(coverage.failures)})
    return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("headers", "index", "registry", "reader", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    headers = {Path(h["file"]).name: h for h in map(json.loads, args.headers.read_text("utf-8-sig").splitlines())}
    cases = [c for r in json.loads(args.index.read_bytes())["recordings"] if r["gameplayVersion"] == 410
             for c in study(r, headers[r["recording"]], args.registry, args.reader)]
    if not cases:
        raise ValueError("No original v410 Flamestrike releases")
    report = {"scope": "Stun attribution requires the original caster, ability and detonation tick. Health and energy are contemporaneous observations and may include other sources. Prior values retain their last transmitted tick.", "cases": cases}
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print(f"{len(cases)} original releases, {sum(len(c['attributedStuns']) for c in cases)} attributed stuns")
