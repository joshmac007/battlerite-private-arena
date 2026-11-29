"""Check Strangling Grasp movement, cast input, pulls and cleanses in native client replays."""
import argparse
import json
import math
import re
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from lucie_toxic import BOLT
from replay_world import stock_wire
from thorn_clutch import ABILITY, HAND, IMMOBILIZE, PULL
from trick_shot_impacts import actor_states

LUCIE, FREYA, THORN = (200,1), (212,1), (214,1)
CLARITY = 815068150


def check(replay,registry,reader,actors):
    objects,coverage=object_histories(replay,registry,reader,{HAND,IMMOBILIZE,PULL,BOLT,CLARITY},all_fields=True)
    kinds=[467463015,1606711539]
    actor=trace(replay,registry,actors,[],kinds,full_history_types=kinds)
    flags=("IsMovementImpaired","IsTravelling","IsMovementControlled")
    for s in actor["samples"]:
        for key in flags:
            if key in s["fields"]:s["fields"][key]=int(s["fields"][key]=="True")
    at=actor_states(actor,("x","y",*flags))
    def looks(target,tick,expected):
        return tuple(at(target,tick).get(k) for k in flags)==expected
    def position(target,tick):
        s=at(target,tick)
        return s["x"],s["y"]
    hands=[o for o in objects if o["type"]==HAND]
    roots=[o for o in objects if o["type"]==IMMOBILIZE]
    if len(hands)!=2 or len(roots)!=3:raise ValueError("Expected three root applications from two casts")
    bolt,=[o for o in objects if o["type"]==BOLT]
    potion,=[o for o in objects if o["type"]==CLARITY]
    pulls=[o for o in objects if o["type"]==PULL]
    if not all(entity(o["samples"][0]["fields"]["Target"])==FREYA for o in pulls):raise ValueError("Lucie also got pulled")
    for obj in (bolt,potion):
        if entity(obj["samples"][0]["fields"]["Owner"])!=LUCIE:raise ValueError("Wrong caster")
    if bolt["removal"][-2094430326][1]!=THORN:raise ValueError("Toxic Bolt failed to hit Thorn")
    result=[]
    for i,hand in enumerate(hands):
        start=hand["tick"];fields=hand["samples"][0]["fields"];origin=vector(fields["Position"])
        moving=next(s["tick"] for s in hand["samples"] if "Position" in s["fields"] and math.dist(vector(s["fields"]["Position"]),origin)>.02)
        batch=[o for o in roots if o["tick"]==moving]
        if moving-start!=27 or len(batch)!=(2 if i==0 else 1):raise ValueError("Incorrect pulse timing or count")
        rows=[]
        targets=set()
        for root in batch:
            f=root["samples"][0]["fields"];target=entity(f["Target"]);begin,end=root["tick"],root["end"]
            targets.add(target)
            if entity(f["Owner"])!=THORN or int(f["AbilityType"])!=stock_wire(registry,ABILITY) or float(f["Duration"])!=1.5:
                raise ValueError("Root attribution or declared duration")
            if not all(at(target,t).get("IsMovementImpaired")==1 for t in range(begin,end)):
                raise ValueError("Missing movement impairment during root")
            if at(target,end).get("IsMovementImpaired")!=0:raise ValueError("Movement impairment survived the root")
            if i==0:
                if end-begin!=45 or root["removal"]!={-1194366619:(1,1)}:raise ValueError("Incorrect natural expiry")
            elif end>=begin+45 or end!=potion["end"] or root["removal"]!={1571808440:(1,1),-391347891:(2,4),1117904551:(2,1),-1133438167:(6,tuple(potion["entity"]))}:
                raise ValueError("Missing sourced early Clarity cleanse")
            if target==LUCIE:
                if not all(looks(LUCIE,t,(1,0,0)) for t in range(begin,end)):raise ValueError("Root wrongly marked Lucie as travelling")
                poses={position(target,t) for t in range(begin,end)}
                if len(poses)!=1 or math.dist(position(target,begin),position(target,end+5))<.1:raise ValueError("Walking lock or recovery")
                if i==0 and not begin<bolt["tick"]<bolt["end"]<end:raise ValueError("Expected a completed Toxic Bolt while rooted")
                if i==1 and not begin<potion["tick"]<end:raise ValueError("Expected Clarity cast while rooted")
            else:
                pull,=[p for p in pulls if begin<=p["tick"]<end]
                if not all(looks(FREYA,t,(1,1,1)) for t in range(pull["tick"],pull["end"])):
                    raise ValueError("Missing simultaneous pull and root flags")
                if math.dist(position(FREYA,begin),position(FREYA,pull["end"]))<1 or not looks(FREYA,pull["end"]+1,(1,0,0)):
                    raise ValueError("Pull failed to move the rooted Freya or left travel active")
            rows.append(dict(target=target[0],start=begin,end=end,removal="natural" if i==0 else "Lucie Clarity"))
        if targets!=({LUCIE,FREYA} if i==0 else {LUCIE}):raise ValueError("Wrong area search recipients")
        result.append(dict(release=start,returnStart=moving,roots=rows))
    return dict(casts=result,toxicRelease=bolt["tick"],toxicHit=bolt["end"],clarityRelease=potion["tick"]),coverage.decoded


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for n in ("run","reader","actors","output"):p.add_argument(n,type=Path)
    a=p.parse_args();reg=Path((a.run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    result=None;clients=[]
    for folder in sorted(a.run.glob("client-*")):
        replay,=(folder/"Battlerite/ClientReplays").glob("*.clientreplay")
        events,n=check(replay,reg,a.reader,a.actors)
        if result is not None and events!=result:raise ValueError("Client replays diverged")
        result=events;clients.append(dict(client=folder.name,recording=replay.name,decodedSnapshots=n))
    if len(clients)!=4:raise ValueError("Missing clients")
    inputs=(a.run/"host.txt").read_text()
    for cast in result["casts"]:
        root=next(r for r in cast["roots"] if r["target"]==LUCIE[0])
        if not any(root["start"]<int(t)<root["end"] for t in re.findall(r"Input tick=(\d+) seat=0 pressed=Move\b",inputs)):
            raise ValueError("Missing Lucie movement input during root")
    a.output.write_text(json.dumps(dict(run=a.run.name,hostSha256=(a.run/"host-sha256.txt").read_text().strip(),
        clients=clients,roster=(a.run/"roster.txt").read_text().strip(),**result),indent=2)+"\n",encoding="utf8")
