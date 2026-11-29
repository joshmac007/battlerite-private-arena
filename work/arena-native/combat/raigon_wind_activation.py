"""Compare Slicing Winds EX windups, payment, recovery and the subsequent empowered swings."""
import argparse
from collections import defaultdict
import json
from pathlib import Path

from cast_trace import object_histories, trace
from attributed_casts import entity
from replay_world import stock_types

RAIGON, ACTIVATE = 1749055646, 1448095591
STANCES = (2019991535, 839715930)
PRIMARIES = (482665525, 1810539208)


def measure(replay, registry, reader, actors):
    obs = trace(replay, registry, actors, [], [RAIGON], full_history_types=[RAIGON])
    if obs["unparsedActorEntries"] or obs["unparsedWorldSnapshots"]:
        raise ValueError("Incomplete actor history in "+replay.name)
    types = stock_types(registry)
    history = defaultdict(list)
    for sample in obs["samples"]:
        history[sample["actor"], sample["generation"]].append(sample)
    casts = []
    for owner, samples in history.items():
        state = {}
        current = None
        previous_ms = None
        for sample in samples:
            tick = sample["tick"]
            fields = sample["fields"]
            old_energy = state.get("Energy")
            state.update(fields)
            ability = types[int(state.get("CastingAbilityType", 0))]
            winding = state.get("CastingAbilityIsCasting") == "True"
            post = state.get("CastingAbilityIsPostCasting") == "True"
            if current and (ability != ACTIVATE or not (post or winding)):
                current["clear"] = tick
                current["clock"].append([tick, sample["worldMillis"]])
                current = None
            if not current and ability == ACTIVATE and winding:
                current = dict(owner=list(owner), start=tick, release=None, clear=None, energyBefore=None,
                               energyAfter=None, startingEnergy=None if "Energy" not in state else float(state["Energy"]),
                               priorMillis=previous_ms, clock=[], windupMs=[], stance=None, following=[])
                casts.append(current)
            if current:
                current["clock"].append([tick, sample["worldMillis"]])
            if current and winding:
                current["windupMs"].append([sample["worldMillis"], float(state["CastingAbilityCastTime"])])
            if current and post and current["release"] is None:
                current.update(release=tick, energyBefore=None if old_energy is None else float(old_energy),
                               energyAfter=None if "Energy" not in state else float(state["Energy"]))
            previous_ms = sample["worldMillis"]
    if casts:
        objects, coverage = object_histories(replay, registry, reader, set(STANCES), all_fields=True)
        for c in casts:
            if c["release"] is None:
                continue
            owner = tuple(c["owner"])
            buffs = []
            for obj in objects:
                f = obj["samples"][0]["fields"]
                if entity(f["Owner"]) == owner:
                    buffs.append((obj, types[int(f["AbilityType"])]))
            first = next((o for o, a in buffs if o["tick"] == c["release"] and a == ACTIVATE), None)
            if first:
                c["stance"] = first["type"]
                prior = first
                while prior["end"] is not None:
                    successor = next(((o, a) for o, a in buffs if o["tick"] == prior["end"] and a in PRIMARIES), None)
                    if not successor:
                        break
                    prior, ability = successor
                    c["following"].append(dict(ability=ability, tick=prior["tick"], stance=prior["type"], end=prior["end"]))
    return dict(recording=replay.name, decodedSnapshots=obs["worldSnapshots"], casts=casts)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("headers", "game", "reader", "actors", "output"):
        parser.add_argument(arg, type=Path)
    a = parser.parse_args()
    records = []
    for line in a.headers.read_text("utf-8-sig").splitlines():
        h = json.loads(line)
        if h.get("version") not in (409, 410) or RAIGON not in h.get("championIds", []):
            continue
        directory = "Battlerite" if h["version"] == 410 else "Old/409"
        record = measure(Path(h["file"]), a.game / directory / "NetworkStructure.bin", a.reader, a.actors)
        records.append(dict(gameplayVersion=h["version"], map=h["map"], **record))
    a.output.write_text(json.dumps(dict(recordings=records), indent=2)+"\n")
    print([(r["gameplayVersion"], len(r["casts"])) for r in records])
