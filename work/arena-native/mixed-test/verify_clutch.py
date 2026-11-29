"""Compare Thorn's hand, champion pulls and private-owner Q cooldown across native clients."""
import argparse
import csv
import json
import math
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from thorn_clutch import ABILITY, HAND, PULL, THORN
from trick_shot_impacts import actor_states


def verify(replay, registry, reader, actors):
    objects, coverage=object_histories(replay,registry,reader,{HAND,PULL},all_fields=True)
    kinds=[THORN,1606711539,467463015]
    history=trace(replay,registry,actors,[],kinds,full_history_types=kinds)
    state=actor_states(history,("Health","Energy","x","y"))
    hands=[o for o in objects if o["type"]==HAND]
    if len(hands)!=2:raise ValueError("Expected a two-target cast and an empty cast")
    ability_wire=stock_wire(registry,ABILITY)
    rows=[]
    for i,hand in enumerate(hands):
        release,end=hand["tick"],hand["end"]
        fields=hand["samples"][0]["fields"]
        owner=entity(fields["Owner"])
        if owner!=(214,1) or int(fields["AbilityType"])!=ability_wire:raise ValueError("Hand owner or ability")
        points=[(s["tick"],vector(s["fields"]["Position"])) for s in hand["samples"] if "Position" in s["fields"]]
        first_move=next(t for t,p in points if math.dist(p,points[0][1])>.02)
        if first_move-release!=27:raise ValueError("Incorrect return delay")
        hits=[]
        for pull in objects:
            if pull["type"]!=PULL or not release<=pull["tick"]<=end:continue
            f=pull["samples"][0]["fields"]
            if int(f["AbilityType"])!=ability_wire or entity(f["Owner"])!=owner:raise ValueError("Unexpected push source")
            target=entity(f["Target"]);hit=pull["tick"]
            damage=state(target,hit-1)["Health"]-state(target,hit)["Health"]
            energy=state(owner,hit)["Energy"]-state(owner,hit-1)["Energy"]
            if damage!=12 or energy!=5:raise ValueError("Incorrect damage or energy")
            target_end=state(target,pull["end"]);point=vector(f["TargetPosition"])
            if math.dist(point,(target_end["x"],target_end["y"]))>.025:raise ValueError("Target missed its pull endpoint")
            hits.append(dict(target=target[0],hit=hit,end=pull["end"],damage=damage,energy=energy,destination=point))
        if [h["target"] for h in hits]!=([200,212] if i==0 else []):raise ValueError("Unexpected contact order or count")
        rows.append(dict(release=release,firstMove=first_move,end=end,start=points[0][1],contacts=hits,
                         serverCreateTime=float(fields["ServerCreateTime"])))
    return rows,coverage.decoded


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","output"):p.add_argument(name,type=Path)
    args=p.parse_args()
    reg=Path((args.run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    clients=[];first=None;cooldowns=[]
    for folder in sorted(args.run.glob("client-*")):
        replay,=(folder/"Battlerite/ClientReplays").glob("*.clientreplay")
        rows,decoded=verify(replay,reg,args.reader,args.actors)
        if first is not None and first!=rows:raise ValueError("Native client records diverged")
        first=rows;clients.append(dict(client=folder.name,replay=replay.name,decodedSnapshots=decoded))
        with (folder/"mixed-owner-slots.csv").open() as f:
            slots=[s for s in csv.DictReader(f) if s["viewer"]==s["hero"]=="214" and s["abilityType"]==str(ABILITY)]
        if slots:
            for row in rows:
                slot=next(s for s in slots if int(s["tick"])>=row["release"]+1)
                deadline=float(slot["end"])
                if slot["slot"]!="3" or abs(deadline-row["serverCreateTime"]-8)>.04:raise ValueError("Q owner cooldown")
                cooldowns.append(deadline)
    if len(clients)!=4 or len(cooldowns)!=2:raise ValueError("Missing client replay or owner HUD")
    args.output.write_text(json.dumps(dict(run=args.run.name,hostSha256=(args.run/"host-sha256.txt").read_text().strip(),
        roster=(args.run/"roster.txt").read_text().strip(),clients=clients,casts=first,ownerCooldownEnds=cooldowns),indent=2)+"\n",encoding="utf8")
