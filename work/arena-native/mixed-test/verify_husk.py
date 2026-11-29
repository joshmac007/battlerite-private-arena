"""Verify Thorn's shield and retaliation from native clients, including the owner's cooldown."""
import argparse
import csv
import json
import math
import re
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from freya_spring import VAULT_LANDING, PUSH, SLOW, STATIC, SHIELD
from replay_world import stock_wire
from thorn_barbed_husk import ABILITY, HUSK, IMPACT_EVENT, HUSK_IMPACT
from trick_shot_impacts import actor_states

THORN, FREYA, ASHKA = (214,1), (212,1), (210,1)
BARBS = 322727625


def require(ok, label):
    if not ok:
        raise ValueError(label)


def encounter(replay, registry, readers, ally):
    bash_objects={1287632814,930103120,1990146786}
    kinds = bash_objects | {HUSK, IMPACT_EVENT, VAULT_LANDING, PUSH, SLOW, STATIC, SHIELD, BARBS}
    objects, coverage = object_histories(replay, registry, readers/"EntangleReadObjects.exe", kinds, all_fields=True)
    husks = [o for o in objects if o["type"]==HUSK]
    require(len(husks)==(2 if ally else 1), "Number of successful casts")
    ticks=[o["tick"] for o in husks]+[o["end"] for o in husks]
    history=trace(replay,registry,readers/"GraspCastTrace.exe",ticks,[1,1463164578,1606711539],full_history_types=[1,1463164578,1606711539])
    for row in history["samples"]:
        f=row["fields"]
        if "IsMovementImpaired" in f:
            f["IsMovementImpaired"]=int(f["IsMovementImpaired"]=="True")
    state=actor_states(history,("Health","Energy","Shield","IsMovementImpaired","x","y"))
    wire=stock_wire(registry,ABILITY)
    cases=[]
    for shell, target in zip(husks,(THORN,ASHKA)):
        start, end=shell["tick"],shell["end"]
        f=shell["samples"][0]["fields"]
        require(entity(f["Target"])==target and entity(f["Owner"])==THORN and int(f["AbilityType"])==wire, "Cast attribution")
        require(end-start==48 and shell.get("removal")=={-1194366619:(1,1)}, "Shield expiry tick and payload")
        before, cast=state(THORN,start-1),state(THORN,start)
        require(before["Energy"]-cast["Energy"]==25 and state(target,start)["Shield"]==50,"Shield capacity or energy")
        if ally:
            require(all(state(target,t)["IsMovementImpaired"]==1 for t in range(start,end)) and state(target,end)["IsMovementImpaired"]==0,"Native movement restriction")
        impacts=[o for o in objects if o["type"]==IMPACT_EVENT and start<=o["tick"]<end and
                 o["samples"][0]["fields"].get("Effect")==HUSK_IMPACT]
        releases=[o["tick"] for o in objects if o["type"] in bash_objects and start<=o["tick"]<end and
                  entity(o["samples"][0]["fields"].get("TargetsHit"))==target]
        require(releases and releases==[e["tick"] for e in impacts],"Each spaced Bash triggers one retaliation")
        contacts=[]
        for effect in impacts:
            t=effect["tick"];impact=effect["samples"][0]["fields"]
            require(entity(impact["Owner"])==THORN and entity(impact["Target"])==target,"Retaliation attribution")
            if ally:
                require("Direction" not in impact and "PlayInUpdate" not in impact,"Retail impact payload")
            prior, after=state(target,t-1),state(target,t)
            attacker, outcome=state(FREYA,t-1),state(FREYA,t)
            absorbed=prior["Shield"]-after["Shield"]
            require(absorbed>0 and prior["Health"]==after["Health"],"Victim health or absorbed amount")
            require(abs(attacker["Health"]-outcome["Health"]-10)<.011,"Stinging volley damage")
            same_tick=[(o["type"],o["samples"][0]["fields"]) for o in objects if o["tick"]==t]
            barbs=[v for k,v in same_tick if k==BARBS and entity(v.get("Target"))==FREYA and int(v["AbilityType"])==wire]
            require(len(barbs)==int(ally),"Acupuncture source or target")
            if target==THORN:
                require(absorbed==26 and any(o["type"]==VAULT_LANDING and o["end"]==t for o in objects),"Empowered Bash")
                require(outcome["Shield"]==12 and any(k==SHIELD and entity(v.get("Target"))==FREYA for k,v in same_tick),"Electric Conduction shield")
                require(not any(k in (PUSH,SLOW,STATIC) and entity(v.get("Target"))==target for k,v in same_tick),"Husk disable immunity")
            distance=math.hypot(prior["x"]-attacker["x"],prior["y"]-attacker["y"])
            caster=state(THORN,t-1)
            caster_distance=math.hypot(caster["x"]-attacker["x"],caster["y"]-attacker["y"])
            if target==ASHKA:
                require(caster_distance>4.5 and distance<4,"Ally-centered retaliation")
            contacts.append(dict(tick=t,absorbed=absorbed,damageToFreya=10,
                                 distanceFromRecipient=distance,distanceFromThorn=caster_distance,acupuncture=bool(barbs)))
        cases.append(dict(target=target,start=start,end=end,contacts=contacts))
    return cases,coverage.decoded


def verify(run, readers, ally):
    registry=Path((run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    cases=None
    clients=[]
    cooldown=13 if ally else 15
    owner_confirmed=False
    for folder in sorted(run.glob("client-*")):
        replay,=(folder/"Battlerite/ClientReplays").glob("*.clientreplay")
        results,decoded=encounter(replay, registry, readers, ally)
        require(cases is None or results==cases,"Clients disagree")
        cases=results
        clients.append(dict(client=folder.name,recording=replay.name,decodedSnapshots=decoded))
        with (folder/"mixed-owner-slots.csv").open() as stream:
            rows=[r for r in csv.DictReader(stream) if r["viewer"]==r["hero"]=="214" and r["abilityType"]==str(ABILITY)]
        if rows:
            for c in cases:
                require(any(r["slot"]=="5" and abs(float(r["end"])-(c["start"]/30+cooldown))<.05
                            for r in rows if r.get("end") and int(r["tick"])>=c["start"]), "Owner cooldown deadline")
            owner_confirmed=True
    require(len(clients)==4 and owner_confirmed,"Missing owner or native client")
    attempts=re.findall(r"Input tick=(\d+) seat=3 pressed=Ability6", (run/"host.txt").read_text())
    require(len(attempts)>len(cases) and int(attempts[0])<cases[0]["start"]-30, "Unfunded cast attempt")
    return dict(run=run.name,hostSha256=(run/"host-sha256.txt").read_text().strip(),clients=clients,cases=cases,cooldown=cooldown)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("base","acupuncture","readers","output"):
        parser.add_argument(key,type=Path)
    args=parser.parse_args()
    report=dict(base=verify(args.base,args.readers,False),acupuncture=verify(args.acupuncture,args.readers,True))
    args.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
