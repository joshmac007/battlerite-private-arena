"""Read the Pixie cast, companion motion, copied bolts and impacts from every client replay."""
import argparse
import csv
import json
import math
from pathlib import Path
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories,trace
from compare_fireball import vector
from pixie_evidence import ABILITY,PIXIE,COPY,BOLT
from replay_world import stock_wire
from trick_shot_impacts import actor_states


def inspect(replay,reg,reader,actors):
    objects,_=object_histories(replay,reg,reader,{PIXIE,COPY,BOLT},all_fields=True,precise_vectors=True)
    pixie,=[o for o in objects if o["type"]==PIXIE]
    start,end=pixie["tick"],pixie["end"]
    owner=(212,1)
    f=pixie["samples"][0]["fields"]
    assert entity(f["Owner"])==entity(f["Target"])==owner and int(f["AbilityType"])==stock_wire(reg,ABILITY)
    assert end-start==120 and float(f["Duration"])==4
    positions={s["tick"]:vector(s["fields"]["Position"]) for s in pixie["samples"] if "Position" in s["fields"]}
    copies=[o for o in objects if o["type"]==COPY]
    primary=[o for o in objects if o["type"]==BOLT]
    assert primary[0]["tick"]<start and primary[-1]["tick"]>end
    assert [o["tick"] for o in copies]==[o["tick"] for o in primary if start<=o["tick"]<end]
    assert len(copies)>=2
    types=[1134478706,1937802518,1496688063]
    state=actor_states(trace(replay,reg,actors,[start],types,full_history_types=types),("Health","Energy","x","y"))
    assert state(owner,start)["Energy"]-state(owner,start-1)["Energy"]==-25
    def pos_at(t):
        return positions[max(k for k in positions if k<=t)]
    def owner_at(t):
        s=state(owner,t)
        return [s["x"],s["y"]]
    spawn_range=math.dist(owner_at(start),pos_at(start))
    final_range=math.dist(owner_at(end-1),pos_at(end-1))
    assert 2.9<=spawn_range<=3.1 and final_range<.82
    contacts=[]
    for shot in copies:
        launch,impact=shot["tick"],shot["end"]
        f=shot["samples"][0]["fields"]
        origin=vector(f["StartPosition"])
        assert origin==pos_at(launch-1) and float(f["Range"])==7.8
        assert int(f["AbilityType"])==stock_wire(reg,540689967) and entity(f["Owner"])==owner
        hit=shot["removal"][-2094430326][1]
        assert hit in ((214,1),(200,1))
        same_tick=any(o["end"]==impact and o["removal"].get(-2094430326,(None,None))[1]==hit for o in primary)
        delta=state(hit,impact)["Health"]-state(hit,impact-1)["Health"]
        gain=state(owner,impact)["Energy"]-state(owner,impact-1)["Energy"]
        if hit==(214,1):
            assert delta==(-17 if same_tick else -7)
        else:
            restored=min(190-state(hit,impact-1)["Health"],14 if same_tick else 6)
            assert delta==restored
        if not same_tick:
            assert gain==0
        contacts.append(dict(launch=launch,impact=impact,target=hit,origin=origin,observedHealthChange=delta,
                             simultaneousPrimary=same_tick))
    assert {tuple(c["target"]) for c in contacts}=={(214,1),(200,1)}
    return dict(spawn=start,expiry=end,energySpent=25,spawnRange=spawn_range,finalRange=final_range,contacts=contacts)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","output"):
        p.add_argument(name,type=Path)
    a=p.parse_args()
    reg=Path((a.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients=sorted(a.run.glob("client-*"))
    assert len(clients)==4
    results=[inspect(next((c/"Battlerite/ClientReplays").glob("*.clientreplay")),reg,a.reader,a.actors) for c in clients]
    assert all(r==results[0] for r in results)
    with (clients[2]/"mixed-owner-slots.csv").open() as stream:
        slots=[r for r in csv.DictReader(stream) if r["abilityType"]==str(ABILITY) and float(r["end"])>0]
    assert slots and all(int(r["slot"])==5 and float(r["cooldown"])==15 for r in slots)
    out=dict(gameplayVersion=410,clients=[c.name for c in clients],run=a.run.name,hudSlot=5,cooldown=15,
             hostSha256=(a.run/"host-sha256.txt").read_text().strip(),**results[0])
    a.output.write_text(json.dumps(out,indent=2)+"\n",encoding="utf8")
    print("Four clients agreed on Pixie lifetime, payment, prior-position copies and ally/enemy hits.")
