"""Verify Root Network travel, passenger, impacts and owner controls from four private replays."""
import argparse
import csv
import json
import math
import re
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from owner_changes import changes
from owner_hotbars import scan
from thorn_root_network import ABILITY, ALLY, SELF, FLYING, THORN, actor_states, entity, object_histories, stock_wire, trace, vector

CASTER,PASSENGER=(200,1),(212,1)
FOES={(210,1),(214,1)}


def require(ok,message):
    if not ok:raise ValueError(message)


def encounter(path,registry,readers,reference):
    objects,coverage=object_histories(path,registry,readers/"EntangleReadObjects.exe",{SELF,ALLY,FLYING},all_fields=True)
    require(not coverage.failures,"Incomplete replay")
    rides={}
    lifts=[]
    wire=stock_wire(registry,ABILITY)
    for o in objects:
        f=o["samples"][0]["fields"]
        require(entity(f["Owner"])==CASTER and int(f["AbilityType"])==wire,"Unexpected ability source")
        target=entity(f["Target"])
        if o["type"]==FLYING:lifts.append((target,o,f))
        else:
            require(target not in rides and target==(CASTER if o["type"]==SELF else PASSENGER),"Unexpected ride")
            rides[target]=o,f
    require(set(rides)=={CASTER,PASSENGER} and {t for t,_,_ in lifts}==FOES and len(lifts)==2,"Participant count")
    caster,cf=rides[CASTER];ally,af=rides[PASSENGER]
    start,end=caster["tick"],caster["end"]
    require(ally["tick"]==start and ally["end"]==end and end-start==reference["end"]-reference["start"],"Shared travel lifetime")
    require(float(af["Duration"])==float(cf["Duration"])==reference["duration"] and
            vector(af["Direction"])==reference["direction"],"Passenger fields differ from original recording")
    require(not caster.get("removal") and not ally.get("removal"),"Ride removal payload")
    types=[THORN,467463015,1606711539,1]
    hist=trace(path,registry,readers/"GraspCastTrace.exe",[],types,full_history_types=types)
    flags=("IsUnHitable","IsImmaterial","IsTravelling","IsMovementImpaired")
    for sample in hist["samples"]:
        for key in flags:
            if key in sample["fields"]:sample["fields"][key]=int(sample["fields"][key]=="True")
    st=actor_states(hist,("x","y","Energy","Health",*flags))
    impact=lifts[0][1]["tick"];paths=[]
    for seat,(_,fields) in rides.items():
        expected=vector(fields["TargetPosition"])
        before=st(seat,start);at=st(seat,impact-1);finish=st(seat,impact)
        travel=math.hypot(finish["x"]-before["x"],finish["y"]-before["y"])
        require(travel>3 and math.dist((at["x"],at["y"]),expected)<.16,"Passenger or caster missed endpoint")
        for t in range(start,end+1):
            s=st(seat,t)
            require(all(bool(s.get(k))==(t<impact) for k in flags[:2]) and
                    all(bool(s.get(k))==(t<end) for k in flags[2:]),"Travel/targetability state")
        paths.append(dict(actor=seat[0],distance=round(travel,3),endpoint=expected))
    require(paths[0]["endpoint"]!=paths[1]["endpoint"],"Distinct arrival positions")
    damage=[]
    for seat,o,f in sorted(lifts):
        loss=st(seat,impact-1)["Health"]-st(seat,impact)["Health"]
        require(o["tick"]==impact==start+27 and o["end"]==impact+15 and abs(loss-16)<.02 and
                float(f["FlyDuration"])==.5 and float(f["FlyHeight"])==2,"Eruption damage or lift")
        damage.append(dict(target=seat[0],healthLost=loss,landing=o["end"]))
    require(st(CASTER,start-1)["Energy"]-st(CASTER,start)["Energy"]==25,"EX cost")
    return dict(start=start,end=end,impact=impact,energyCost=25,paths=sorted(paths,key=lambda p:p["actor"]),damage=damage),coverage.decoded


def verify(run,readers,reference):
    registry=Path((run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    attempts=list(map(int,re.findall(r"Input tick=(\d+) seat=0 pressed=EXAbility2",(run/"host.txt").read_text())))
    clients=[];common=None;owner_checked=False
    for folder in sorted(run.glob("client-*")):
        path,=(folder/"Battlerite/ClientReplays").glob("*.clientreplay")
        case,decoded=encounter(path,registry,readers,reference)
        require(common is None or case==common,"Recipient disagreement")
        common=case
        with (folder/"mixed-owner-slots.csv").open() as stream:
            rows=[r for r in csv.DictReader(stream) if r["viewer"]==r["hero"]=="200"]
        if rows:
            reader=run.parents[1]/"owner-tests/OwnerStudy.exe"
            header=dict(version=410,file=str(path),map="")
            report,tables=scan((header,registry.parents[1],reader,{THORN}))
            child,=[c for c in report["candidates"] if tuple(c["owner"])==CASTER]
            tables_for_owner=tables[child["table"]]
            require(any(a["type"]==ABILITY for a in tables_for_owner["abilities"]),"Missing original EX ability on owner")
            start=case["start"]
            data=changes(path,registry,reader,tuple(child["child"]),start-1,start+1)
            require(not data["unparsedSnapshots"] and all("error" not in e for e in data["events"]),"HUD delta coverage")
            updates=[a for e in data["events"] if e["tick"]==start for a in e["abilities"]]
            for kind in (ABILITY,1959850778):
                require(any(a["type"]==kind and abs(float(a["fields"].get("CooldownEndTime",0))-start/30-8)<.06
                            for a in updates),"Shared Space/EX cooldown")
            owner_checked=True
        clients.append(dict(client=folder.name,recording=path.name,decoded=decoded))
    require(len(clients)==4 and owner_checked and len(attempts)==3 and attempts[0]<common["start"]-200 and
            0<common["start"]-attempts[1]<8 and common["end"]<attempts[2]<common["start"]+240,"Owner or input coverage")
    return dict(run=run.name,hostSha256=(run/"host-sha256.txt").read_text().strip(),clients=clients,case=common,
                passengerReferenceVersion=409)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("run","readers","older","output"):p.add_argument(key,type=Path)
    a=p.parse_args()
    ref,=[ally for c in json.loads(a.older.read_bytes()) for ally in c["allies"]]
    a.output.write_text(json.dumps(verify(a.run,a.readers,ref),indent=2)+"\n",encoding="utf8")
