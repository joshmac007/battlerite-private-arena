"""Verify Molten Core, its owner, the empowered hit, and the two overlapping displacements."""
import argparse
import csv
import json
import math
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from ashka_blaze import ASHKA, FIST, BUFF, ABILITY, SHOT, IGNITE, PUSH
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from freya_thunderclap import FREYA
from replay_world import stock_wire
from thorn_claw_orb import PULL, THORN
from trick_shot_impacts import actor_states


def inspect(replay,reg,reader,actors,searing):
    travel=46 if searing else FIST
    objects,_=object_histories(replay,reg,reader,{travel,BUFF,SHOT,IGNITE,PUSH,PULL},all_fields=True,precise_vectors=True)
    def only(kind):
        obj,=[o for o in objects if o["type"]==kind]
        return obj
    dash,buff,bolt,burn,push,grip=map(only,(travel,BUFF,SHOT,IGNITE,PUSH,PULL))
    f=lambda o:o["samples"][0]["fields"]
    ashka,thorn,freya=(214,1),(210,1),(200,1)
    assert dash["end"]==buff["tick"] and buff["end"]==bolt["tick"] and buff["removal"] is None
    assert int(f(buff)["AbilityType"])==stock_wire(reg,47 if searing else 64240820)
    assert entity(f(buff)["Target"])==entity(f(buff)["Owner"])==entity(f(bolt)["OriginalOwner"])==ashka
    assert entity(f(grip)["Owner"])==thorn and entity(f(grip)["Target"])==freya
    assert bolt["removal"]=={-2094430326:(6,freya)} and bolt["end"]==burn["tick"]==push["tick"]
    assert push["removal"]=={-1194366619:(1,1)}
    assert grip["tick"]<bolt["end"]<push["end"]<=grip["end"]
    for o in (bolt,burn,push):
        assert int(f(o)["AbilityType"])==stock_wire(reg,ABILITY) and entity(f(o)["Owner"])==ashka
    assert all(entity(f(o)["Target"])==freya for o in (burn,push))
    assert float(f(push)["Duration"])==.1 and float(f(burn)["Duration"])==4.5
    hist=trace(replay,reg,actors,[],[ASHKA,FREYA,THORN],full_history_types=[ASHKA,FREYA,THORN])
    at=actor_states(hist,("Health","Energy","x","y"))
    t=bolt["end"]
    assert at(freya,t-1)["Health"]-at(freya,t)["Health"]==17
    assert at(ashka,t)["Energy"]-at(ashka,t-1)["Energy"]==6
    assert at(freya,grip["tick"]-1)["Health"]-at(freya,grip["tick"])["Health"]==16
    path=[[at(freya,j)[key] for key in ("x","y")] for j in range(grip["tick"],grip["end"]+1)]
    # In this stationary, open-ground setup the two displacement vectors should add.
    root_endpoint=vector(f(grip)["TargetPosition"])
    push_origin=path[t-grip["tick"]]
    push_endpoint=vector(f(push)["TargetPosition"])
    expected=[a+b-c for a,b,c in zip(root_endpoint,push_endpoint,push_origin)]
    assert math.dist(path[-1],expected)<.035
    return dict(dash=dash["tick"],grant=buff["tick"],release=bolt["tick"],grip=grip["tick"],impact=t,pushEnd=push["end"],
                gripEnd=grip["end"],igniteEnd=burn["end"],pushEndpoint=vector(f(push)["TargetPosition"]),positions=path)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("run","reader","actors","output"):p.add_argument(k,type=Path)
    p.add_argument("--searing",action="store_true")
    a=p.parse_args();reg=Path((a.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    views=[inspect(next((c/"Battlerite/ClientReplays").glob("*.clientreplay")),reg,a.reader,a.actors,a.searing) for c in sorted(a.run.glob("client-*"))]
    assert len(views)==4 and all(view==views[0] for view in views)
    if a.searing:
        samples=[]
        for table in a.run.glob("client-*/mixed-owner-slots.csv"):
            with table.open(encoding="utf-8-sig") as f:
                samples.extend((int(r["tick"]),int(r["abilityType"])) for r in csv.DictReader(f)
                               if r["viewer"]==r["hero"]=="214" and r["slot"]=="0")
        empowered=[t for t,k in samples if k==ABILITY and views[0]["grant"]<=t<=views[0]["release"]+2]
        restored=[t for t,k in samples if k==2031258179 and views[0]["release"]<=t<=views[0]["release"]+15]
        assert empowered and restored
        views[0]["ownerSlot"]=dict(empowered=min(empowered),restored=min(restored))
    a.output.write_text(json.dumps(dict(version=410,run=a.run.name,clients=len(views),hostSha256=(a.run/"host-sha256.txt").read_text().strip(),
        **views[0]),indent=2)+"\n",encoding="utf8")
    print("Four clients matched on the Blaze grant, consumption, damage, energy, Ignite and simultaneous pulls and pushes.")
