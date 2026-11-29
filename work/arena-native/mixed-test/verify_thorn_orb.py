"""Verify the same Thorn claw chain, orb displacement and kill credit in four native clients."""
import argparse
import json
import math
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from thorn_claw_orb import CLAWS, CONTROL, PULL, RITE_OF_BONES, THORN
from trick_shot_impacts import actor_states


def inspect(replay,registry,reader,actors):
    objects,_=object_histories(replay,registry,reader,{*CLAWS,CONTROL,PULL,RITE_OF_BONES},all_fields=True,precise_vectors=True)
    orb,=[o for o in objects if o["type"]==RITE_OF_BONES and o.get("removal")]
    pull,=[o for o in objects if o["type"]==PULL]
    control,=[o for o in objects if o["type"]==CONTROL]
    swings=[o for o in objects if o["type"] in CLAWS]
    assert [o["type"] for o in swings]==[CLAWS[i] for i in (0,1,2,0,1)]
    target=tuple(orb["entity"])
    owner=(210,1)
    f=lambda o:o["samples"][0]["fields"]
    assert all(entity(f(o)["Owner"])==owner and entity(f(o)["TargetsHit"])==target for o in swings)
    assert [o["end"]-o["tick"] for o in swings]==[1,1,8,1,1]
    grip=swings[2]
    assert entity(f(grip)["GrippedTarget"])==target and control["tick"]==pull["tick"]==grip["tick"]
    assert entity(f(control)["ObjectHit"])==entity(f(pull)["Target"])==target
    assert entity(f(control)["Target"])==owner and control["end"]==grip["end"]
    assert pull["removal"]=={-1194366619:(1,1)}
    assert orb["end"]==swings[-1]["tick"]+1 and orb["removal"][-1645283755]==(6,owner)
    states={};state={}
    for s in orb["samples"]:
        state.update(s["fields"]);states[s["tick"]]=dict(state)
    health=[float(states[o["tick"]]["Health"]) for o in swings]
    assert health==[47,34,18,5,-8]
    start,end=pull["tick"],pull["end"]
    path=[vector(states[t]["Position"]) for t in range(start,end+1)]
    endpoint=vector(f(pull)["TargetPosition"])
    assert math.dist(path[-1],endpoint)<.025 and math.dist(path[0],path[-1])>1
    direction=[b-a for a,b in zip(path[0],endpoint)]
    assert sum((a-b)*d for a,b,d in zip(path[1],path[0],direction))<0
    assert all(states[t]["IsTravelling"]=="True" for t in range(start,end)) and states[end]["IsTravelling"]=="False"
    lucie=467463015
    hist=trace(replay,registry,actors,[],[THORN,lucie],full_history_types=[THORN,lucie])
    at=actor_states(hist,("Energy","Health"))
    assert all(at(owner,o["tick"])==at(owner,o["tick"]-1) for o in swings)
    gain=at(owner,orb["end"])["Energy"]-at(owner,orb["end"]-1)["Energy"]
    assert gain==25
    poses=actor_states(hist,("x","y"))
    tick=swings[0]["tick"]
    origin=poses(owner,tick)
    side=poses((212,1),tick)
    dx,dy=side["x"]-origin["x"],side["y"]-origin["y"]
    distance=math.hypot(dx,dy)
    ox,oy=-origin["x"],-origin["y"]
    angle=math.degrees(math.acos((ox*dx+oy*dy)/(distance*math.hypot(ox,oy))))
    assert 45<angle and distance<2.7 and at((212,1),tick-1)==at((212,1),tick)
    return dict(impacts=[o["tick"] for o in swings],health=health,grip=start,controlEnd=control["end"],travelEnd=end,
                endpoint=endpoint,positions=path,rewardTick=orb["end"],winnerEnergyGain=gain,
                lucieDistance=distance,lucieDegreesOffAim=angle)


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("run","reader","actors","output"):
        cli.add_argument(key,type=Path)
    a=cli.parse_args()
    registry=Path((a.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    views=[inspect(next((c/"Battlerite/ClientReplays").glob("*.clientreplay")),registry,a.reader,a.actors)
           for c in sorted(a.run.glob("client-*"))]
    assert len(views)==4 and all(v==views[0] for v in views)
    a.output.write_text(json.dumps(dict(version=410,run=a.run.name,clients=len(views),
        hostSha256=(a.run/"host-sha256.txt").read_text().strip(),**views[0]),indent=2)+"\n")
    print("Four native clients agreed on every claw, grip, movement sample, break and reward.")
