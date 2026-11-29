"""Compare Thunderclap contacts, travel flags and the owner's E cooldown in four native replays."""
import argparse
import csv
import json
import sys
from itertools import groupby
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from freya_thunderclap import CLAP, FREYA, PUSH, SHIELD, STATIC, measure


def verify(run, reader, actors, output):
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    views, owners = [], []
    for client in sorted(run.glob("client-*")):
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        h = dict(file=str(replay), map="private", championIds=[FREYA, 1496688063, 1134478706, 1422481252])
        casts = measure(h, registry, reader, actors)["casts"]
        assert len(casts) == 2
        view = []
        for c, expected in zip(casts, ([10.0], [18.4, 18.4])):
            start, impact, end = c["release"], c["impact"], c["end"]
            assert (impact-start, end-start) == (12, 15)
            for tick in (start, impact-1, impact, end-1, end):
                flags = c["ownerFlags"][tick]
                assert flags["IsUnHitable"] == (tick < impact) and flags["IsTravelling"] == (tick < end)
            marks = {f["target"] for f in c["effects"] if f["type"] == STATIC}
            pushes = {f["target"] for f in c["effects"] if f["type"] == PUSH and f["duration"] == .2}
            shields = [f for f in c["effects"] if f["type"] == SHIELD and f["target"] == c["owner"] and f["duration"] == 3]
            assert marks == pushes and len(shields) == 1
            damage = [round(e["before"]["Health"]-e["pose"]["Health"], 1) for e in c["enemies"] if e["entity"] in marks]
            assert damage == expected and all(e["marked"] == (len(expected) == 2) for e in c["enemies"] if e["entity"] in marks)
            energy = c["casterAfter"]["Energy"]-c["casterBefore"]["Energy"]
            shield = round(c["casterAfter"]["Shield"]-c["casterBefore"]["Shield"], 1)
            assert energy == 5*len(expected) and shield == (8 if len(expected)==1 else 15)
            view.append(dict(release=start, impact=impact, travelEnd=end, targets=sorted(marks),
                             damage=damage, shieldGained=shield, energyGained=energy))
        views.append(view)
        with (client/"mixed-owner-slots.csv").open() as f:
            slots = [r for r in csv.DictReader(f) if r["viewer"] == r["hero"] == "200" and r["slot"] == "4"]
        if slots:
            assert all(int(r["abilityType"]) == CLAP and float(r["cooldown"]) == 8 for r in slots)
            deadlines = [k for k,_ in groupby(float(r["end"]) for r in slots)]
            assert len(deadlines) == 4 and deadlines[0] == 0 and abs(deadlines[1]-deadlines[2]-5)<.01
            owners.append(dict(client=client.name, deadlines=deadlines))
    assert len(views) == 4 and len(owners) == 1 and all(v == views[0] for v in views)
    output.write_text(json.dumps(dict(version=410, run=run.name, clients=len(views), owner=owners[0], casts=views[0],
        hostSha256=(run/"host-sha256.txt").read_text().strip()), indent=2)+"\n")
    print("Four native clients matched on both landings. Owner E cooldown shortened by five seconds.")


if __name__ == "__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("run","reader","actors","output"):
        p.add_argument(key,type=Path)
    verify(**vars(p.parse_args()))
