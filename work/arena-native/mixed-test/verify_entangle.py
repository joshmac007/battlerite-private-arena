"""Check the three ways Entangle ends in independently recorded Battlerite clients."""
import argparse
import csv
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from trick_shot_impacts import actor_states


def verify(replay, registry, reader, actors, creeping):
    bolt, root, potion = 78542358, 1936423581, 815068150
    lesser_bolt, lesser_root = 707127349, 1437508189
    objects, coverage = object_histories(replay, registry, reader, {bolt, root, potion, lesser_bolt, lesser_root}, all_fields=True)
    shots = [o for o in objects if o["type"] == bolt]
    buffs = [o for o in objects if o["type"] == root]
    cleanse, = [o for o in objects if o["type"] == potion]
    if len(shots) != 3 or len(buffs) != 3:
        raise ValueError("Three Entangle hits required")
    champions = [1463164578,1606711539,467463015]
    history = trace(replay, registry, actors, [], champions, full_history_types=champions)
    at = actor_states(history, ("Health","Shield","Energy","x","y","CastingAbilityType"))
    rows = []
    for i, (shot, buff) in enumerate(zip(shots, buffs)):
        hit, end = buff["tick"], buff["end"]
        fields = buff["samples"][0]["fields"]
        source, target = entity(fields["Owner"]), entity(fields["Target"])
        if (source, target) != ((214,1),(212,1)) or hit != shot["end"] or shot["removal"] != {-613507725:(1,1)}:
            raise ValueError(f"Projectile contact at {hit}")
        if at(target, hit)["Shield"] != 20 or at(target, hit-1)["Health"]-at(target, hit)["Health"] != 8:
            raise ValueError(f"Root shield or direct damage at {hit}")
        if at(source, hit)["Energy"]-at(source, hit-1)["Energy"] != 8 or at(target, end)["Shield"] != 0:
            raise ValueError(f"Thorn energy or shield removal at {end}")
        reason = buff["removal"]
        if i == 0:
            if reason != {1571808440:(1,1), -391347891:(2,4),1117904551:(2,1),-1133438167:(6,tuple(cleanse["entity"]))} or end != cleanse["end"]:
                raise ValueError("Missing sourced Clarity dispel")
            if at(target,end)["Health"]-at(target,end-1)["Health"] != 10:
                raise ValueError("Potency healing")
        elif i == 1:
            if reason != {-1711836732:(1,1)} or end-hit != 65:
                raise ValueError("Natural expiry")
            poses = {(at(target,t)["x"],at(target,t)["y"]) for t in range(hit,end+1)}
            if len(poses)!=1 or any(at(target,t)["CastingAbilityType"] for t in range(hit,end)):
                raise ValueError("Freya moved or cast while entangled")
            if (at(target,end+5)["x"],at(target,end+5)["y"]) in poses:
                raise ValueError("Freya failed to resume walking")
            if at(target,hit)["Health"]-at(target,end)["Health"] != 12:
                raise ValueError("Sinister Sap periodic damage")
        elif reason != {-194620140:(1,1)} or at(target,end-1)["Shield"] <= 0 or end-hit >= 65:
            raise ValueError("Damage did not break the shield")
        rows.append(dict(release=shot["tick"],hit=hit,end=end,reason=["Clarity","duration","shield broken"][i],
                         casterEnergy=at(source,hit)["Energy"],healthOnHit=at(target,hit)["Health"],
                         healthOnRemoval=at(target,end)["Health"],shieldBeforeRemoval=at(target,end-1)["Shield"],
                         castSeconds=float(shot["samples"][0]["fields"]["ServerCreateTime"])))
    secondary = [o for o in objects if o["type"] in (lesser_bolt, lesser_root)]
    if creeping:
        spread, status = secondary
        hit, end = status["tick"], status["end"]
        fields = status["samples"][0]["fields"]
        owner, target = entity(fields["Owner"]), entity(fields["Target"])
        if (spread["type"],status["type"])!=(lesser_bolt,lesser_root) or (owner,target)!=((214,1),(200,1)):
            raise ValueError("Wrong secondary projectile, root, owner or target")
        if spread["tick"]!=rows[2]["end"] or spread["end"]!=hit or spread["removal"]!={-613507725:(1,1)}:
            raise ValueError("Spread must launch on the breaking hit and land on Lucie")
        if float(fields["Duration"])!=1.65 or end-hit!=49 or status["removal"]!={-1711836732:(1,1)}:
            raise ValueError("Lesser root duration or end reason")
        if at(target,hit-1)["Health"]-at(target,hit)["Health"]!=6 or at(owner,hit)["Energy"]-at(owner,hit-1)["Energy"]!=8:
            raise ValueError("Lesser impact damage or energy")
        health = [at(target,t)["Health"] for t in range(hit,end+1)]
        pulses = [hit+i for i in range(1,len(health)) if health[i]<health[i-1]]
        if len(pulses)!=4 or any(at(target,t-1)["Health"]-at(target,t)["Health"]!=3 for t in pulses):
            raise ValueError("Lesser Sinister Sap pulses")
        if any(at(target,t)["Shield"]!=20 for t in range(hit,end)) or at(target,end)["Shield"]!=0:
            raise ValueError("Lesser shield")
        rows[2]["spread"] = dict(target=list(target),release=spread["tick"],hit=hit,end=end,damage=6,
                                 sapDamage=12,pulseTicks=pulses,shield=20,durationSeconds=1.65)
    elif secondary:
        raise ValueError("Unexpected spread without Creeping Roots")
    return rows, coverage.decoded


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("run","reader","actors","output"):
        p.add_argument(key,type=Path)
    args=p.parse_args()
    registry=Path((args.run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    roster = (args.run/"roster.txt").read_text().strip()
    clients, deadlines, first = [], [], None
    for folder in sorted(args.run.glob("client-*")):
        replay,= (folder/"Battlerite/ClientReplays").glob("*.clientreplay")
        events, decoded=verify(replay,registry,args.reader,args.actors,"CreepingRoots" in roster)
        if first is not None and events!=first:raise ValueError("Native clients diverged")
        first=events
        clients.append(dict(client=folder.name,recording=replay.name,decodedSnapshots=decoded))
        with (folder/"mixed-owner-slots.csv").open() as f:
            slots=[r for r in csv.DictReader(f) if r["viewer"]==r["hero"]=="214" and r.get("abilityType")=="571225273"]
        if slots:
            for e in events:
                sample=next(r for r in slots if int(r["tick"])>=e["hit"])
                deadline=float(sample["end"])
                if sample["slot"]!="4" or abs(deadline-e["castSeconds"]-8.5)>.055:raise ValueError("Thorn's E cooldown")
                deadlines.append(deadline)
    host=(args.run/"host.txt").read_text()
    start,end=first[1]["hit"],first[1]["end"]
    for button in ("Move","Ability1"):
        if not any(start<int(t)<end for t in re.findall(r"Input tick=(\d+) seat=2 pressed="+button+r"\b",host)):
            raise ValueError(f"Missing attempted {button} while entangled")
    if len(clients)!=4 or len(deadlines)!=3:raise ValueError("Four replays and Thorn's owner controls required")
    args.output.write_text(json.dumps(dict(run=args.run.name,hostSha256=(args.run/"host-sha256.txt").read_text().strip(),
        roster=roster,clients=clients,events=first,ownerCooldownEnds=deadlines),indent=2)+"\n",encoding="utf8")
