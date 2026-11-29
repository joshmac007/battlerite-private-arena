"""Compare health deltas for simultaneously marked pairs in a retail match."""
import argparse
from collections import defaultdict
import json
import math
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from soul_bolt_evidence import BIND, LINK
from trick_shot_impacts import actor_states


def compare(objects, actors):
    state = actor_states(actors, ("Health", "x", "y"))
    spans = defaultdict(list)
    for obj in objects:
        fields = obj["samples"][0]["fields"]
        spans[obj["type"], entity(fields["Target"])].append(
            (obj["tick"], obj["end"] or math.inf, entity(fields["Owner"])))
    cases = []
    for row in actors["samples"]:
        if "Health" not in row["fields"]:
            continue
        target = row["actor"], row["generation"]
        tick = row["tick"]
        before, after = state(target, tick-1), state(target, tick)
        if not before or "Health" not in before:
            continue
        change = round(after["Health"]-before["Health"], 3)
        if not change:
            continue
        kind = LINK if change > 0 else BIND
        owners = {owner for start, end, owner in spans.get((kind, target), ()) if start < tick < end}
        if not owners:
            continue
        for (other_kind, peer), periods in spans.items():
            if other_kind != kind or peer == target:
                continue
            if not any(start < tick < end and owner in owners for start, end, owner in periods):
                continue
            peer_before, peer_at, peer_next = [state(peer, t) for t in (tick-1, tick, tick+1)]
            if not peer_before:
                continue
            distance = math.hypot(after["x"]-peer_at["x"], after["y"]-peer_at["y"])
            changes = [round(peer_at["Health"]-peer_before["Health"], 3),
                       round(peer_next["Health"]-peer_at["Health"], 3)]
            cases.append(dict(tick=tick, kind=kind, target=target, peer=peer, delta=change,
                              distance=round(distance, 3), peerDelta=changes))
    return cases


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("headers", "game", "objects", "actors", "output"):
        parser.add_argument(key, type=Path)
    args = parser.parse_args()
    header, = [h for h in map(json.loads, args.headers.read_text("utf-8-sig").splitlines())
               if Path(h["file"]).name == "261124-053721.clientreplay"]
    replay = Path(header["file"])
    registry = args.game/"Battlerite/NetworkStructure.bin"
    marks, _ = object_histories(replay, registry, args.objects, {BIND, LINK}, all_fields=True)
    types = header["championIds"]
    actors = trace(replay, registry, args.actors, [9918], types, full_history_types=types)
    cases = compare(marks, actors)
    report = dict(gameplayVersion=header["version"], recording=replay.name, map=header["map"], cases=cases,
                  scope="All health changes with two pre-existing marks of the same type and owner. Distances use impact-tick positions. Simultaneous combat can affect net vitals. Health correlation alone does not identify the triggering ability.")
    args.output.write_text(json.dumps(report, indent=2)+"\n", encoding="utf8")
    print(len(cases), "paired health changes")
