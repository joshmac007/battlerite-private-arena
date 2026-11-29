"""Read card contact targets and champion vitals immediately around each retail impact."""
import argparse
from bisect import bisect_right
from collections import defaultdict
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_trick_shot import TYPES


def actor_states(actor, names=("Health","Energy","Team")):
    if actor["unparsedActorEntries"] or actor["unparsedWorldSnapshots"]:
        raise ValueError("Incomplete actor coverage")
    history = defaultdict(list)
    ticks = defaultdict(list)
    for sample in actor["samples"]:
        key = sample["actor"], sample["generation"]
        update = {k: float(v) for k, v in sample["fields"].items() if k in names}
        if update:
            previous = history[key][-1] if history[key] else {}
            history[key].append(dict(previous, **update))
            ticks[key].append(sample["tick"])

    def state(key, t):
        i = bisect_right(ticks[key], t) - 1
        return history[key][i] if i >= 0 else None
    return state


def measure(game, headers, recording, object_reader, actor_reader):
    header, = [h for h in map(json.loads, headers.read_text("utf-8-sig").splitlines())
               if Path(h["file"]).name == recording]
    replay = Path(header["file"])
    registry = game / "Battlerite/NetworkStructure.bin"
    prestige_cards = {840760244, 624923570}
    objects, _ = object_histories(replay, registry, object_reader, TYPES | prestige_cards, all_fields=True)
    groups = defaultdict(list)
    for o in objects:
        contact = (o.get("removal") or {}).get(-2094430326)
        if contact and contact[1][0]:
            owner = entity(o["samples"][0]["fields"]["Owner"])
            groups[owner, o["end"]].append({"type": o["type"], "target": contact[1]})
    champions = header["championIds"]
    actor = trace(replay, registry, actor_reader, [min(t for _, t in groups)], champions,
                  full_history_types=champions)
    state = actor_states(actor)
    cases = []
    for (owner, tick), cards in sorted(groups.items(), key=lambda p: p[0][1]):
        targets = sorted({card["target"] for card in cards})
        cases.append({"tick": tick, "owner": owner, "cards": cards,
                      "ownerBefore": state(owner, tick - 1), "ownerAfter": state(owner, tick),
                      "targets": [{"entity": target, "before": state(target, tick - 1),
                                   "after": state(target, tick)} for target in targets]})
    return {"gameplayVersion": header["version"], "recording": recording,
            "scope": "Card targets come from typed removals. Vitals are the observed net change that tick. Other simultaneous effects can contribute. Only champion vitals are decoded.",
            "cases": cases}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("game", "headers", "object_reader", "actor_reader", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--recording", default="261124-053721.clientreplay")
    args = parser.parse_args()
    report = measure(args.game, args.headers, args.recording, args.object_reader, args.actor_reader)
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print(len(report["cases"]), "original card impact ticks")
