"""Verify the two-attacker Electric Shield encounter in each native client replay."""
import argparse
import csv
import json
import sys
from itertools import groupby
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from freya_electric_shield import ABILITY, FREYA, PUSH, SECONDARY, SLOW, STATIC, measure
from cast_trace import trace
from trick_shot_impacts import actor_states


def verify(run, reader, actors, output):
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    views = []
    owner_slots = []
    for client in sorted(run.glob("client-*")):
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        header = dict(file=str(replay), version=410, map="private", championIds=[FREYA, 1496688063, 1134478706, 1422481252])
        guard, empty = measure(header, registry, reader, actors)["cases"]
        assert not empty["effects"] and empty["end"] - empty["start"] == guard["end"] - guard["start"] == 30
        effects = []
        for tick, batch in groupby(sorted(guard["effects"], key=lambda e:e["start"]), key=lambda e:e["start"]):
            batch = list(batch)
            assert sorted(e["type"] for e in batch) == sorted([PUSH, SECONDARY, SLOW, STATIC])
            target, = {e["target"] for e in batch if e["type"] != SECONDARY}
            assert all(e["target"] == guard["owner"] for e in batch if e["type"] == SECONDARY)
            effects.append(dict(tick=tick, target=target, durations={e["type"]:e["duration"] for e in batch}))
        assert [e["target"][0] for e in effects] == [214, 210]
        history = trace(replay, registry, actors, [], [FREYA], full_history_types=[FREYA])
        state = actor_states(history, ("Health", "Energy", "Shield"))
        vitals = []
        for tick in range(guard["start"], empty["end"] + 1):
            values = state(guard["owner"], tick)
            if not vitals or vitals[-1]["values"] != values:
                vitals.append(dict(tick=tick, values=values))
        assert [v["values"]["Shield"] for v in vitals] == [0, 18, 33, 24, 0]
        assert [v["values"]["Energy"] for v in vitals] == [0, 6, 12, 12, 12]
        assert all(v["values"]["Health"] == 240 for v in vitals)
        assert [e["tick"] for e in effects] == [v["tick"] for v in vitals[1:3]]
        assert guard["end"] < vitals[3]["tick"] < vitals[4]["tick"] == effects[1]["tick"] + 90
        views.append(dict(guard=[guard["start"], guard["end"]], effects=effects, vitals=vitals, empty=[empty["start"], empty["end"]]))
        with (client / "mixed-owner-slots.csv").open() as f:
            slots = [r for r in csv.DictReader(f) if r["viewer"] == r["hero"] == "200" and r["slot"] == "3"]
        if slots:
            assert all(int(r["abilityType"]) == ABILITY and float(r["cooldown"]) == 8 for r in slots)
            deadlines = [k for k,_ in groupby(float(r["end"]) for r in slots)]
            assert len(deadlines) == 3 and 0 == deadlines[0] < deadlines[1] < deadlines[2]
            owner_slots.append(dict(client=client.name, deadlines=deadlines))
    assert len(views) == 4 and all(v == views[0] for v in views) and len(owner_slots) == 1
    output.write_text(json.dumps(dict(run=run.name, version=410, clients=len(views), hostSha256=(run/"host-sha256.txt").read_text().strip(),
                                      owner=owner_slots[0], encounter=views[0]), indent=2)+"\n")
    print("All four replays agree on both counters, later shield damage, expiry and the empty guard.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "reader", "actors", "output"):
        parser.add_argument(name, type=Path)
    verify(**vars(parser.parse_args()))
