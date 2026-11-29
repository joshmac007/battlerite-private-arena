"""Check targeting, shield damage, burst Chill, haste and the owner's shared Prism cooldown."""
import argparse
import json
from pathlib import Path

from verify_frost_bolt import check
from alysia_glacial_prism import ABILITY, ALYSIA, CHILL, PRISM, actor_states, entity, object_histories, trace
from alysia_ice_lance import BOLT, SHOT
from owner_changes import changes
from owner_hotbars import scan
from replay_world import stock_types

OWNER, ENEMY, ALLY = (200,1), (210,1), (212,1)


def encounter(replay, registry, readers):
    types=stock_types(registry)
    objects,cov=object_histories(replay,registry,readers/"EntangleReadObjects.exe",{PRISM,CHILL,BOLT,SHOT},all_fields=True)
    kinds=(ALYSIA,1422481252)
    hist=trace(replay,registry,readers/"GraspCastTrace.exe",[],kinds,full_history_types=kinds)
    at=actor_states(hist,("Health","Energy","Shield","MovementSpeed"))
    def fields(o):return o["samples"][0]["fields"]
    ally,self_cast=[o for o in objects if o["type"]==PRISM]
    for o,target in ((ally,ALLY),(self_cast,OWNER)):
        f=fields(o)
        check(entity(f["Owner"])==OWNER and entity(f["Target"])==target and types[int(f["AbilityType"])]==ABILITY and
              float(f["Duration"])==1.4 and at(target,o["tick"])["Shield"]==38,"Incorrect shield presentation")
    s,e=ally["tick"],ally["end"]
    check(ally["removal"]=={-194620140:(1,1)} and e-s<42,"Shield did not break")
    hits=[o for o in objects if o["type"] in (BOLT,SHOT) and s<o["end"]<=e]
    check([o["type"] for o in hits]==[SHOT,BOLT] and hits[-1]["end"]==e and
          all(entity(fields(o)["Owner"])==ENEMY and o["removal"][-2094430326]==(6,ALLY) for o in hits),"Wrong incoming hits")
    first=hits[0]["end"]
    check(at(ALLY,first)["Shield"]==16 and at(ALLY,first)["Health"]==at(ALLY,s)["Health"]
          and at(ALLY,e)["Shield"]==0 and at(ALLY,s)["Health"]-at(ALLY,e)["Health"]==1,"Incorrect damage overflow")
    cold=[o for o in objects if o["type"]==CHILL and types[int(fields(o)["AbilityType"])]==ABILITY]
    check(len(cold)==1 and cold[0]["tick"]==e and entity(fields(cold[0])["Owner"])==OWNER
          and entity(fields(cold[0])["Target"])==ENEMY and float(fields(cold[0])["FrostFactor"])==.375,"Wrong Prism burst")
    s2,e2=self_cast["tick"],self_cast["end"]
    check(self_cast["removal"]=={1985281927:(1,1)} and e2==s2+42 and at(OWNER,e2)["Shield"]==0,
          "Incorrect natural expiry")
    base=at(OWNER,e2)["MovementSpeed"]
    speeds=[at(OWNER,t)["MovementSpeed"] for t in range(s2,e2+1)]
    check(base==3.75 and all(abs(actual-base*(1+.5*(1-i/42)))<=.011 for i,actual in enumerate(speeds)),
          "Figure Skating does not decay to base speed")
    return dict(allyStart=s,firstHit=first,shieldAfterFirst=16,breakTick=e,healthLost=1,chilled=ENEMY,
                selfStart=s2,selfEnd=e2,firstSpeed=speeds[0],lastSpeed=speeds[-1],speedSamples=len(speeds)),cov.decoded


def verify(run, readers):
    registry=Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients=[];common=None
    for client in sorted(run.glob("client-*")):
        replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
        result,decoded=encounter(replay,registry,readers)
        check(result==common or common is None,"Native clients disagree")
        common=result;clients.append(dict(client=client.name,decoded=decoded,replay=replay.name))
    check(len(clients)==4,"Missing native client")
    replay,=(run/"client-1/Battlerite/ClientReplays").glob("*.clientreplay")
    reader=run.parents[1]/"owner-tests/OwnerStudy.exe"
    meta,tables=scan((dict(file=str(replay),version=410,map=""),registry.parents[1],reader,{ALYSIA}))
    child,=[c for c in meta["candidates"] if tuple(c["owner"])==OWNER]
    table=tables[child["table"]]
    check(table["boundTypes"][3]==ABILITY,"Wrong native Q binding")
    hud=changes(replay,registry,reader,tuple(child["child"]),common["allyStart"]-100,common["selfEnd"])
    check(not hud["unparsedSnapshots"] and all("error" not in e for e in hud["events"]),"Incomplete owner HUD")
    deadlines=[(e["tick"],float(a["fields"]["CooldownEndTime"])) for e in hud["events"] for a in e["abilities"]
               if a["type"]==ABILITY and "CooldownEndTime" in a["fields"]]
    check(len(deadlines)==3 and [t for t,_ in deadlines[1:]]==[common["allyStart"],common["selfStart"]] and
          all(abs(value-tick/30-wait)<.11 for (tick,value),wait in zip(deadlines,(.5,8,8))),"Prism miss or success cooldown")
    ex=[(e["tick"],float(a["fields"]["CooldownEndTime"])) for e in hud["events"] for a in e["abilities"]
        if a["type"]==1600213570 and "CooldownEndTime" in a["fields"]]
    check(ex==deadlines,"Ice Block HUD did not share the cooldown")
    return dict(run=run.name,hostSha256=(run/"host-sha256.txt").read_text().strip(),clients=clients,encounter=common,deadlines=deadlines)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("run","readers","output"):parser.add_argument(key,type=Path)
    args=parser.parse_args()
    args.output.write_text(json.dumps(verify(args.run,args.readers),indent=2)+"\n",encoding="utf8")
