"""Verify Lucie's two native casts, Freya's two landings, and the owner's recharge sequence."""
import argparse
import csv
import json
import sys
from itertools import groupby
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from freya_thunderclap import FREYA, STATIC, measure as measure_clap
from lucie_potions import ABILITY, LUCIE, measure as measure_potion


def verify(run, reader, actors, output):
    champions = [FREYA, 1496688063, LUCIE, 1422481252]
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    views, owners = [], []
    for client in sorted(run.glob("client-*")):
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        potions = measure_potion(replay, registry, reader, actors, champions)["casts"]
        claps = measure_clap(dict(file=str(replay), map="private", championIds=champions), registry, reader, actors)["casts"]
        assert len(claps) == len(potions) == 2
        throws, hits = [], []
        for cast, expected in zip(potions, (FREYA, LUCIE)):
            assert len(cast["effects"]) == 1, (client.name, cast["release"], "potion recipient", cast["origin"], cast["endpoint"])
            buff, = cast["effects"]
            ally, = [a for a in cast["allies"] if a["entity"] == buff["target"]]
            assert ally["champion"] == expected and buff["duration"] == 4
            throws.append(dict(release=cast["release"], landing=cast["impact"], recipient=expected,
                               statusEnd=buff["end"], travelSeconds=cast["lifetime"]))
        for cast, expected in zip(claps, ([11.2], [18.4, 18.4])):
            targets = {e["target"] for e in cast["effects"] if e["type"] == STATIC}
            loss = [round(e["before"]["Health"]-e["pose"]["Health"], 1) for e in cast["enemies"] if e["entity"] in targets]
            assert loss == expected, (client.name, loss)
            hits.append(dict(release=cast["release"], impact=cast["impact"], targets=sorted(targets), damage=loss))
        assert throws[0]["landing"] <= hits[0]["impact"] < throws[0]["statusEnd"] <= hits[1]["impact"]
        views.append(dict(throws=throws, thunderclaps=hits))
        with (client / "mixed-owner-slots.csv").open() as stream:
            slots = [r for r in csv.DictReader(stream) if r["abilityType"] == str(ABILITY) and r["viewer"] == r["hero"]]
        if slots:
            changes = [next(group) for _, group in groupby(slots, lambda r: int(r["charges"]))]
            counts = [int(r["charges"]) for r in changes]
            assert counts == [3, 2, 1, 2, 3], (client.name, counts)
            deadlines = [k for k, _ in groupby(float(r["end"]) for r in slots)]
            assert len(deadlines) == 4 and deadlines[0] == deadlines[-1] == 0 and abs(deadlines[2]-deadlines[1]-6) < .01, deadlines
            owners.append(dict(client=client.name, charges=counts, observedTicks=[int(r["tick"]) for r in changes], deadlines=deadlines))
    assert len(owners) == 1 and len(views) == 4 and all(view == views[0] for view in views)
    output.write_text(json.dumps(dict(version=410, run=run.name, clients=len(views), owner=owners[0], **views[0],
        hostSha256=(run / "host-sha256.txt").read_text().strip()), indent=2)+"\n")
    print("Four client replays agree on both potion recipients and all three Thunderclap hits.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("run", "reader", "actors", "output"):
        parser.add_argument(arg, type=Path)
    verify(**vars(parser.parse_args()))
