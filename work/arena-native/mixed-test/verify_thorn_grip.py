"""Compare both sides of Root Grip and a concurrent opposing cast in every client's replay."""
import argparse
import json
import math
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from freya_thunderclap import FREYA, TRAVEL
from lucie_toxic import BOLT, LUCIE
from thorn_claw_orb import CLAWS, CONTROL, PULL, THORN
from trick_shot_impacts import actor_states


def inspect(replay,registry,reader,actors,freya):
    objects,_=object_histories(replay,registry,reader,{*CLAWS,CONTROL,PULL,BOLT,TRAVEL},all_fields=True,precise_vectors=True)
    swings=[o for o in objects if o["type"] in CLAWS]
    assert [o["type"] for o in swings]==list(CLAWS)
    def only(kind):
        obj,=[o for o in objects if o["type"]==kind]
        return obj
    control,pull=only(CONTROL),only(PULL)
    fields=lambda obj:obj["samples"][0]["fields"]
    source,target=(210,1),(200,1)
    assert all(entity(fields(o)["Owner"])==source for o in swings)
    assert all("TargetsHit" not in fields(o) for o in swings[:2])
    assert entity(fields(swings[2])["GrippedTarget"])==entity(fields(swings[2])["TargetsHit"])==target
    assert entity(fields(control)["ObjectHit"])==entity(fields(pull)["Target"])==target
    assert entity(fields(control)["Target"])==entity(fields(pull)["Owner"])==source
    assert swings[2]["tick"]==control["tick"]==pull["tick"] and swings[2]["end"]==control["end"]
    assert pull["removal"]=={-1194366619:(1,1)}
    start,end=pull["tick"],pull["end"]
    champions=[THORN,FREYA if freya else LUCIE]
    hist=trace(replay,registry,actors,[],champions,full_history_types=champions)
    for sample in hist["samples"]:
        f=sample["fields"]
        if "IsTravelling" in f:f["travel"]=int(f["IsTravelling"]=="True")
    at=actor_states(hist,("x","y","travel","Health","Energy"))
    path=[at(target,t) for t in range(start,end+1)]
    xy=lambda pose:(pose["x"],pose["y"])
    assert all(p["travel"]==1 for p in path[:-1])
    assert math.dist(xy(path[0]),vector(fields(control)["StartPosition"]))<.025
    assert at(target,start-1)["Health"]-path[0]["Health"]==16
    assert at(source,start)["Energy"]-at(source,start-1)["Energy"]==6
    result=dict(grip=start,controlEnd=control["end"],pullEnd=end,positions=[xy(p) for p in path])
    if freya:
        jump=only(TRAVEL)
        assert entity(fields(jump)["Owner"])==target and start<jump["tick"]<end<jump["end"]
        pivot=vector(fields(jump)["TargetPosition"])
        assert math.dist(xy(at(target,jump["tick"]-1)),pivot)<.025
        for t in range(jump["tick"]+1,jump["end"]):
            assert math.dist(xy(at(target,t)),pivot)<.025
        assert path[-1]["travel"]==1 and at(target,jump["end"])["travel"]==0
        result.update(thunderclapRelease=jump["tick"],thunderclapEnd=jump["end"],takeoff=pivot)
    else:
        bolt=only(BOLT)
        assert entity(fields(bolt)["OriginalOwner"])==target and bolt["removal"][-2094430326]==(6,source)
        assert start<bolt["tick"]<bolt["end"]<end and path[-1]["travel"]==0
        assert math.dist(xy(path[-1]),vector(fields(pull)["TargetPosition"]))<.025
        distance=math.dist(xy(path[0]),xy(path[-1]))
        assert distance>1
        result.update(boltRelease=bolt["tick"],boltHitsThorn=bolt["end"],displacement=distance,lucieHealth=path[0]["Health"])
    return result


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","output"):cli.add_argument(name,type=Path)
    cli.add_argument("--freya",action="store_true")
    a=cli.parse_args()
    registry=Path((a.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    views=[inspect(next((client/"Battlerite/ClientReplays").glob("*.clientreplay")),registry,a.reader,a.actors,a.freya)
           for client in sorted(a.run.glob("client-*"))]
    assert len(views)==4 and all(view==views[0] for view in views)
    a.output.write_text(json.dumps(dict(version=410,run=a.run.name,clients=len(views),
        hostSha256=(a.run/"host-sha256.txt").read_text().strip(),**views[0]),indent=2)+"\n",encoding="utf8")
    print("Four clients agreed on Root Grip damage, travel, expiry and the opposing cast.")
