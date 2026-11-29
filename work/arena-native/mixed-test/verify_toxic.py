"""Check Toxic Bolt impacts, refresh, all poison pulses and Weakening Toxic on four private clients."""
import argparse
import csv
import json
import sys
from itertools import groupby
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from cast_trace import trace
from lucie_toxic import ABILITY, LUCIE, measure
from trick_shot_impacts import actor_states


def verify(run, reader, actors, output):
    registry=Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    heroes=[1606711539,1496688063,LUCIE,1422481252]
    views,owners=[],[]
    for client in sorted(run.glob("client-*")):
        replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
        first,second=measure(replay,registry,reader,actors,heroes)["shots"]
        effects=[]
        for shot in (first,second):
            effect,=shot["effects"]
            assert shot["owner"]==(212,1) and shot["target"]==effect["target"]==(210,1)
            assert effect["duration"]==6 and shot["before"]["Health"]-shot["after"]["Health"]==12
            effects.append(effect)
        a,b=effects
        assert a["end"]==b["applied"] and 236468642 in a["removal"]
        assert b["removal"]=={-1711836732:(1,1)}
        changes=[(c["tick"]-b["applied"],c["delta"]) for c in b["changes"]]
        assert changes==[(0,-12),(59,-3),(119,-3),(179,-3)]
        heal,=[c for c in a["changes"] if c["delta"]>0]
        health=actor_states(trace(replay,registry,actors,[heal["tick"]],[heroes[0]]),("Health",))
        freya=(200,1)
        damage=round(health(freya,heal["tick"]-1)["Health"]-health(freya,heal["tick"])["Health"],1)
        assert heal["delta"]==3.2 and damage==10.8
        views.append(dict(releases=[s["start"] for s in (first,second)],impacts=[s["end"] for s in (first,second)],
            refresh=b["applied"],end=b["end"],weakenedTrickShotDamage=damage,weakenedSelfHeal=heal["delta"],healthChanges=changes))
        with (client/"mixed-owner-slots.csv").open() as f:
            slots=[r for r in csv.DictReader(f) if r["viewer"]==r["hero"] and r["abilityType"]==str(ABILITY)]
        if slots:
            ends=[k for k,_ in groupby(float(r["end"]) for r in slots)]
            assert all(r["slot"]=="0" for r in slots) and len(ends)==3 and ends[0]==0 and ends[2]>ends[1]>0
            owners.append(dict(client=client.name,deadlines=ends))
    assert len(views)==4 and len(owners)==1 and all(v==views[0] for v in views)
    output.write_text(json.dumps(dict(version=410,run=run.name,clients=len(views),owner=owners[0],**views[0],
        hostSha256=(run/"host-sha256.txt").read_text().strip()),indent=2)+"\n")
    print("Four native clients matched both impacts, the refresh, poison ticks, damage and healing reduction.")


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","output"):
        cli.add_argument(name,type=Path)
    verify(**vars(cli.parse_args()))
