"""Check Alysia's interrupt, two hits, range expiry and primary HUD on native clients."""
import argparse
import json
import re
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from alysia_frost_bolt import ALYSIA, BOLT, PRIMARY, actor_states, entity, object_histories, trace
from owner_changes import changes
from owner_hotbars import scan
from replay_world import stock_wire

OWNER, TARGET = (200,1), (210,1)


def check(ok, message):
    if not ok:
        raise ValueError(message)


def encounter(path, registry, readers, interrupt):
    bolts, cov = object_histories(path, registry, readers/"EntangleReadObjects.exe", {BOLT}, all_fields=True)
    check(not cov.failures and len(bolts)==3, "Incomplete or unexpected projectile stream")
    kinds = (ALYSIA,467463015)
    actors = trace(path,registry,readers/"GraspCastTrace.exe",[],kinds,full_history_types=kinds)
    at = actor_states(actors,("Health","Energy","CastingAbilityType","CastingAbilityCastTime"))
    first = stock_wire(registry,PRIMARY[0])
    check(at(OWNER,interrupt)["CastingAbilityType"]==first and at(OWNER,interrupt)["CastingAbilityCastTime"]>0
          and at(OWNER,interrupt+1)["CastingAbilityType"]==0 and at(OWNER,interrupt+1)["Energy"]==0, "Interrupt did not cancel the windup")
    shots=[]
    for i,o in enumerate(bolts):
        f = o["samples"][0]["fields"]
        ability = PRIMARY[i%2]
        tick, end = o["tick"], o["end"]
        check(entity(f["OriginalOwner"])==entity(f["Owner"])==OWNER and int(f["AbilityType"])==stock_wire(registry,ability)
              and float(f["Range"])==7.4 and tick>interrupt+1, "Wrong projectile source or range")
        removal = o["removal"]
        damage=at(TARGET,end-1)["Health"]-at(TARGET,end)["Health"]
        energy=at(OWNER,end)["Energy"]-at(OWNER,end-1)["Energy"]
        if i<2:
            check(set(removal)=={-2094430326,-845891075} and removal[-2094430326]==(6,TARGET)
                  and damage==15 and energy==7 and 0<removal[-845891075][1]<7.4/18, "Incorrect champion hit")
        else:
            check(set(removal)=={-1913042087,-845891075} and removal[-1913042087]==(1,1) and end-tick==13
                  and 7.4/18 <= removal[-845891075][1] < 7.4/18 + 1/30 and damage==energy==0, "Incorrect range expiry")
        shots.append(dict(ability=ability,release=tick,end=end,damage=damage,energyGain=energy))
    return shots,cov.decoded


def verify(run,readers):
    registry=Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    interrupt, = map(int,re.findall(r"Input tick=(\d+) seat=0 pressed=Interrupt",(run/"host.txt").read_text()))
    clients=[];common=None
    for client in sorted(run.glob("client-*")):
        replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
        result,decoded=encounter(replay,registry,readers,interrupt)
        check(common is None or common==result,"Client disagreement")
        clients.append(dict(client=client.name,replay=replay.name,decoded=decoded));common=result
    check(len(clients)==4,"Missing client")
    replay,=(run/"client-1/Battlerite/ClientReplays").glob("*.clientreplay")
    reader=run.parents[1]/"owner-tests/OwnerStudy.exe"
    meta,tables=scan((dict(file=str(replay),version=410,map=""),registry.parents[1],reader,{ALYSIA}))
    child,=[c for c in meta["candidates"] if tuple(c["owner"])==OWNER]
    table=tables[child["table"]]
    check(table["boundTypes"][0]==PRIMARY[0],"Wrong initial HUD binding")
    first,last=common[0]["release"],common[-1]["release"]
    hud=changes(replay,registry,reader,tuple(child["child"]),interrupt-10,last+42)
    check(not hud["unparsedSnapshots"] and all("error" not in e for e in hud["events"]),"Incomplete owner HUD")
    slots=[(e["tick"],table["abilities"][int(s["fields"]["SlotId"])]["type"])
           for e in hud["events"] for s in e["slots"] if s["index"]==0]
    check(len(slots)==4 and slots[:3]==[(s["release"],PRIMARY[(i+1)%2]) for i,s in enumerate(common)]
          and slots[-1][1]==PRIMARY[0] and last+36<=slots[-1][0]<=last+37,"Chain switch or timeout")
    deadlines=[(e["tick"],float(g["fields"]["CooldownEndTime"])) for e in hud["events"]
               for g in e["groups"] if g["index"]==0 and "CooldownEndTime" in g["fields"]]
    check([t for t,_ in deadlines]==[s["release"] for s in common] and all(abs(v-t/30-.5)<.11 for t,v in deadlines),
          "Missing shared primary cooldown")
    return dict(run=run.name,hostSha256=(run/"host-sha256.txt").read_text().strip(),clients=clients,
                canceledAt=interrupt+1,shots=common,ownerBindings=slots,ownerCooldowns=deadlines)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("run","readers","output"):p.add_argument(name,type=Path)
    a=p.parse_args()
    a.output.write_text(json.dumps(verify(a.run,a.readers),indent=2)+"\n",encoding="utf8")
