"""Verify Storm Mace through native inputs, projectile removals and each participant's replay."""
import argparse
import csv
import json
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from freya_storm_mace import ABILITY, FREYA, MARKED_PUSH, PUSH, STATIC, measure


def verify(run,reader,actors,output):
    registry=Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    views=[]
    owner=[]
    for client in sorted(run.glob("client-*")):
        replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
        marked,unmarked=measure(replay,registry,reader,actors,[FREYA,1496688063,1134478706,1422481252])["shots"]
        assert marked["markedBefore"] and not unmarked["markedBefore"]
        assert any(m["end"]==marked["end"] for m in marked["markedBefore"])
        assert [e["type"] for e in marked["effects"]]==[MARKED_PUSH]
        assert sorted(e["type"] for e in unmarked["effects"])==sorted([STATIC,PUSH])
        hits=[]
        thunderbolt=1782477926 in marked["rites"]
        for shot,expected,knockback,duration in ((marked,27.6 if thunderbolt else 13.8,MARKED_PUSH,.4),(unmarked,12,PUSH,.15)):
            push,=[e for e in shot["effects"] if e["type"]==knockback]
            damage=round(shot["before"]["Health"]-shot["after"]["Health"],1)
            assert push["duration"]==duration and damage==expected and shot["range"]==8.5
            assert shot["target"] in ((214,1),(210,1)) and shot["owner"]==(200,1)
            hits.append(dict(start=shot["start"],impact=shot["end"],target=shot["target"],windup=shot["windup"],damage=damage,rites=shot["rites"],
                             staticBefore=bool(shot["markedBefore"]),effects=shot["effects"],pins=shot["pins"]))
        views.append(hits)
        with (client/"mixed-owner-slots.csv").open() as f:
            slots=[r for r in csv.DictReader(f) if r["viewer"]==r["hero"]=="200" and r["slot"]=="1"]
        if slots:
            assert all(int(r["abilityType"])==ABILITY and float(r["cooldown"])==3 for r in slots)
            deadlines=sorted({float(r["end"]) for r in slots})
            assert len(deadlines)==3 and deadlines[0]==0
            owner.append(dict(client=client.name,deadlines=deadlines))
    assert len(views)==4 and all(v==views[0] for v in views) and len(owner)==1
    output.write_text(json.dumps(dict(version=410,run=run.name,clients=4,hostSha256=(run/"host-sha256.txt").read_text().strip(),
                                      hits=views[0],owner=owner[0]),indent=2)+"\n")
    print("Four clients agreed on both impacts and the Static transitions. Freya's owner saw both cooldowns.")


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("run","reader","actors","output"):p.add_argument(key,type=Path)
    verify(**vars(p.parse_args()))
