"""Verify a funded Prestige takes Soul Bolt damage, receives card healing, and dies early in four clients."""
import argparse
import csv
import json
from pathlib import Path
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories,trace
from prestige_evidence import IMAGE,TEXT,CARDS
from soul_bolt_evidence import ABILITY,BOLT,BIND,LINK
from replay_world import stock_wire
from trick_shot_impacts import actor_states

def inspect(client,reg,reader,actors):
    replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
    projectiles={100153,524050210,BOLT}|CARDS
    objs,_=object_histories(replay,reg,reader,projectiles|{IMAGE,TEXT,BIND,LINK},all_fields=True)
    image,=[o for o in objs if o["type"]==IMAGE]
    label,=[o for o in objs if o["type"]==TEXT]
    assert image["end"]==label["end"]<image["tick"]+180
    health=[]
    for sample in image["samples"]:
        f=sample["fields"]
        if "Health" in f and (not health or health[-1][1]!=float(f["Health"])):
            health.append([sample["tick"],float(f["Health"])])
    contacts=[]
    for o in objs:
        hit=(o.get("removal") or {}).get(-2094430326)
        if o["type"] not in projectiles or not hit or hit[1]!=tuple(image["entity"]):continue
        f=o["samples"][0]["fields"]
        assert int(f["Team"])==(1 if o["type"]==BOLT else 2)
        assert entity(f["Owner"])==((212,1) if o["type"]==BOLT else (214,1))
        if o["type"]==BOLT:
            assert int(f["AbilityType"])==stock_wire(reg,ABILITY) and float(f["Range"])==6.8
        contacts.append({"tick":o["end"],"launch":o["tick"],"type":o["type"]})
    contacts.sort(key=lambda c:(c["tick"],c["type"]))
    expected=[[image["tick"],50]]
    for hit in contacts:
        previous=expected[-1][1]
        updated=max(0,min(50,previous+(-10 if hit["type"]==BOLT else 5)))
        if updated!=previous:expected.append([hit["tick"],updated])
    assert expected[-1]==[image["end"],0] and health==expected[:-1]
    assert [h[1] for h in health]==[50,40,30,35,40,45,50,40,30,20,10]
    assert sum(c["type"]==BOLT for c in contacts)==7 and all(c["type"] not in CARDS for c in contacts)
    champions=[1134478706,1496688063,1937802518]
    state=actor_states(trace(replay,reg,actors,[c["tick"] for c in contacts],champions,
                             full_history_types=champions))
    for h in contacts:
        at=h["tick"];owner=(212,1) if h["type"]==BOLT else (214,1)
        assert state(owner,at)["Energy"]==state(owner,at-1)["Energy"]
    player_hits=[]
    owner=(212,1)
    for bolt in sorted((o for o in objs if o["type"]==BOLT and o["tick"]>image["end"]),key=lambda o:o["tick"]):
        tick=bolt["end"]
        contact=(bolt.get("removal") or {}).get(-2094430326)
        if not contact or contact[1][0]==0:
            continue
        target=contact[1]
        ally=state(owner,tick)["Team"]==state(target,tick)["Team"]
        def change(actor,field):
            return state(actor,tick)[field]-state(actor,tick-1)[field]
        assert change(target,"Health")== (8 if ally else -10)
        assert change(owner,"Health")== (4 if ally else 0) and change(owner,"Energy")==6
        marks=[o for o in objs if o["tick"]==tick and o["type"] in (LINK,BIND)]
        expected={owner,target} if ally else {target}
        assert {entity(o["samples"][0]["fields"]["Target"]) for o in marks}==expected and len(marks)==len(expected)
        assert all(o["type"]==(LINK if ally else BIND) and o["end"]==tick+180 and
                   entity(o["samples"][0]["fields"]["Owner"])==owner for o in marks)
        player_hits.append({"tick":tick,"target":target,"ally":ally,"targetHealthChange":change(target,"Health"),
                            "ownerHealthChange":change(owner,"Health"),"ownerEnergyChange":change(owner,"Energy"),
                            "status":marks[0]["type"],"statusRecipients":sorted(expected),"statusTicks":180})
    assert [hit["ally"] for hit in player_hits]==[False,True]
    return {"spawn":image["tick"],"entity":image["entity"],"healthSamples":health,"death":image["end"],
            "contacts":contacts,"championContacts":player_hits}

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("run","reader","actors","output"):p.add_argument(k,type=Path)
    a=p.parse_args()
    reg=Path((a.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients=sorted(a.run.glob("client-*"))
    assert len(clients)==4
    reports=[inspect(c,reg,a.reader,a.actors) for c in clients]
    assert all(r==reports[0] for r in reports)
    with (clients[2]/"mixed-owner-slots.csv").open() as f:
        hud=[r for r in csv.DictReader(f) if r["hero"]=="212" and int(r["abilityType"])==ABILITY and float(r["end"])>0]
    assert hud and all(int(r["slot"])==0 and float(r["cooldown"])==.2 for r in hud)
    report={"gameplayVersion":410,"run":a.run.name,"hostSha256":(a.run/"host-sha256.txt").read_text().strip(),
            "clients":[c.name for c in clients],"polomaHudSlot":0,"polomaCooldown":.2,**reports[0]}
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print("Four native clients agreed on summon damage, healing and death, both champion hits, energy and mark durations.")
