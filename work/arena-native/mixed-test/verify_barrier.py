"""Verify self and ally Barrier, incoming damage and the owner's actual cooldown table."""
import argparse
import csv
import json
import sys
from itertools import groupby
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from lucie_barrier import BARRIER, LUCIE, measure


def verify(run, reader, actors, output):
    registry = Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    views, owners = [], []
    for client in sorted(run.glob("client-*")):
        replay, = (client/"Battlerite/ClientReplays").glob("*.clientreplay")
        h = dict(file=str(replay),map="private",championIds=[1606711539,1496688063,LUCIE,1422481252])
        casts = measure(h,registry,reader,actors)["applications"]
        assert len(casts) == 2
        view = []
        for c, target in zip(casts, ((200,1),(212,1))):
            assert c["owner"] == (212,1) and c["target"] == target
            assert c["duration"] == 2.5 and c["end"]-c["release"] == 75 and c["removal"] == {-1194366619:(1,1)}
            changes = c["shieldAndHealth"]
            assert changes[1]["tick"] == c["release"] and changes[1]["shield"] == 50 and changes[-1]["shield"] == 0
            assert len({r["health"] for r in changes}) == 1
            if target != c["owner"]:
                assert len(changes)>3 and 0 < changes[-2]["shield"] < 50
            view.append(dict(release=c["release"],end=c["end"],target=target,changes=changes))
        views.append(view)
        with (client/"mixed-owner-slots.csv").open() as f:
            slots = [r for r in csv.DictReader(f) if r["viewer"] == r["hero"] and r["abilityType"] == str(BARRIER)]
        if slots:
            assert all(float(r["cooldown"]) == 10 for r in slots)
            deadlines = [value for value,_ in groupby(float(r["end"]) for r in slots)]
            assert len(deadlines)==3 and deadlines[0]==0
            assert all(abs(d-c["releaseMillis"]/1000-10)<.04 for d,c in zip(deadlines[1:],casts))
            owners.append(dict(client=client.name,deadlines=deadlines))
    assert len(views)==4 and all(v==views[0] for v in views) and len(owners)==1
    output.write_text(json.dumps(dict(version=410,run=run.name,clients=len(views),casts=views[0],owner=owners[0],
        hostSha256=(run/"host-sha256.txt").read_text().strip()),indent=2)+"\n")
    print("Four native clients agree on both Barriers, absorbed hits and status removal.")


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","reader","actors","output"):
        cli.add_argument(arg,type=Path)
    verify(**vars(cli.parse_args()))
