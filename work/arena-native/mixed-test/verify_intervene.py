"""Verify the native M1 miss, Intervene ally reset, enemy impact and empowered follow-up."""
import argparse
import csv
import json
from pathlib import Path
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories,trace
from compare_intervene import ASHKA,DASH,FAVOR,PENITENCE,PUSH,ULRIC
from owner_changes import changes
from replay_world import stock_wire


def check(client,registry,args):
    replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
    objects,_=object_histories(replay,registry,args.object_reader,{DASH,FAVOR,PENITENCE,PUSH,7318554,34},all_fields=True)
    def of(kind):return [o for o in objects if o["type"]==kind]
    def first(o):return o["samples"][0]["fields"]
    dash,=of(DASH);debuff,=of(PENITENCE);push,=of(PUSH);stun,=of(34);miss,hit=of(7318554)
    favor=of(FAVOR)
    assert {entity(first(o)["Target"]) for o in favor}=={(210,1),(214,1)} and len(favor)==2
    assert all(o["tick"]==favor[0]["tick"] and o["end"]==o["tick"]+165 for o in favor)
    miss_tick,start,ally,enemy,hammer=[o["tick"] for o in (miss,dash,favor[0],push,hit)]
    assert miss_tick<start<ally<enemy<hammer<miss_tick+240
    assert dash["end"]==enemy+5 and push["end"]==enemy+3 and debuff["tick"]==enemy and debuff["end"]==enemy+90
    assert all(entity(first(o)["Owner"])==(210,1) for o in objects)
    assert all(entity(first(o)["Target"])==(212,1) for o in (push,debuff,stun))
    assert first(miss)["TargetsHit"]=="" and entity(first(hit)["TargetsHit"])==(212,1)
    assert stun["tick"]==hammer and stun["end"]==hammer+21 and float(first(stun)["Duration"])==.7
    for o in (dash,debuff,push,*favor):
        assert int(first(o)["AbilityType"])==stock_wire(registry,716090704)
    actors=trace(replay,registry,args.actor_reader,[miss_tick,start,ally,enemy,hammer],[ULRIC,ASHKA],window_only=True)
    assert not actors["unparsedWorldSnapshots"] and not actors["unparsedActorEntries"]
    states={(s["actor"],s["tick"]):s["fields"] for s in actors["samples"]}
    for tick,rage,energy in ((miss_tick,0,0),(start,0,0),(ally,1,5),(enemy,1,10),(hammer,0,15)):
        f=states[210,tick];assert int(f["Rage"])==rage and float(f["Energy"])==energy
    for tick,expected in ((start,"True"),(ally,"True"),(enemy,"False")):
        f=states[210,tick];assert f["IsUnHitable"]==f["IsImmaterial"]==f["IsTravelling"]==expected
    for tick,damage in ((enemy,15),(hammer,23)):
        assert float(states[212,tick-1]["Health"])-float(states[212,tick]["Health"])==damage
    owner=False
    with (client/"mixed-children.csv").open() as stream:
        child_ids={(int(r["child"]),int(r["generation"])) for r in csv.DictReader(stream)
                   if r["owner"]==r["actor"]=="210" and r["field"]=="AbilityStateSystem"}
    if child_ids:
        child,=child_ids;data=changes(replay,registry,args.owner_reader,child,miss_tick,hammer)
        assert not data["unparsedSnapshots"] and all("error" not in e for e in data["events"])
        bindings=[(e["tick"],int(r["fields"]["SlotId"])) for e in data["events"] for r in e["slots"]
                  if r["index"]==0 and "SlotId" in r["fields"]]
        assert bindings==[(miss_tick,0),(ally,55),(hammer,0)]
        deadline=[(e["tick"],float(r["fields"]["CooldownEndTime"])) for e in data["events"] for r in e["abilities"]
                  if r["type"]==716090704 and "CooldownEndTime" in r["fields"]]
        assert len(deadline)==2 and deadline[0][0]==start and abs(deadline[0][1]-float(first(dash)["ServerCreateTime"])-7)<.1
        assert deadline[1]==(ally,0)
        owner=True
    return {"client":client.name,"ownerCooldownAndBindings":owner,"miss":miss_tick,"release":start,"favor":ally,
            "enemyImpact":enemy,"empoweredHammer":hammer,"impactDamage":15,"hammerDamage":23,"hammerStunSeconds":.7}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","object_reader","actor_reader","owner_reader","output"):parser.add_argument(arg,type=Path)
    args=parser.parse_args()
    registry=Path((args.run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    clients=[check(c,registry,args) for c in sorted(args.run.glob("client-*"))]
    assert len(clients)==4 and sum(c["ownerCooldownAndBindings"] for c in clients)==1
    assert all(all(c[k]==clients[0][k] for k in c if k not in ("client","ownerCooldownAndBindings")) for c in clients)
    report={"gameplayVersion":410,"scope":"Four local native private clients. Ulric used M1, Space and M1 with Enchanted Weapon and Penitence. Both friend HP pools were full for this native run.",
            "roster":(args.run/"roster.txt").read_text().strip(),"run":args.run.name,"hostSha256":(args.run/"host-sha256.txt").read_text().strip(),"clients":clients}
    args.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(clients[0])
