"""Measure Storm Mace hits and misses from projectile removals and target status lifetimes."""
import argparse
import json
from collections import defaultdict
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from replay_world import stock_types, Coverage, snapshots
from trick_shot_impacts import actor_states
from compare_fireball import vector

FREYA, ABILITY, MACE = 1606711539, 578492749, 1241403055
STATIC, PUSH, MARKED_PUSH, INCAP = 1714635524, 39, 1365266133, 1092904491


def measure(replay, registry, reader, actors, champions):
    types = stock_types(registry)
    objects, coverage = object_histories(replay, registry, reader, {MACE, STATIC, PUSH, MARKED_PUSH, INCAP}, all_fields=True, precise_vectors=True)
    history = trace(replay, registry, actors, [], champions, full_history_types=champions)
    state = actor_states(history, ("Health", "Shield", "Energy", "x", "y"))
    casting_fields=defaultdict(dict)
    windup_ticks=defaultdict(set)
    elapsed=defaultdict(dict)
    actor_types={}
    equipped=defaultdict(list)
    frame_coverage=Coverage()
    clocks={tick:ms for _,tick,ms,_,_ in snapshots(replay.read_bytes(),frame_coverage,registry)}
    if frame_coverage.failures:raise ValueError("Incomplete Storm Mace world clock")
    for row in history["samples"]:
        who=row["actor"],row["generation"]
        actor_types[who]=row["type"]
        if row["type"]==FREYA:
            fields=row["fields"]
            if row["equippedBattlerites"] is not None and (not equipped[who] or equipped[who][-1][1]!=row["equippedBattlerites"]):
                equipped[who].append((row["tick"],row["equippedBattlerites"]))
            current=casting_fields[who]
            current.update({key:fields[key] for key in ("CastingAbilityType","IsCasting","IsPostCasting") if key in fields})
            if (current.get("IsCasting")=="True" and current.get("IsPostCasting")!="True"
                    and types[int(current.get("CastingAbilityType",0))]==ABILITY):
                windup_ticks[who].add(row["tick"])
            if "CastingAbilityCastTime" in fields:elapsed[who][row["tick"]]=float(fields["CastingAbilityCastTime"])
    statuses = []
    for o in objects:
        f = o["samples"][0]["fields"]
        if o["type"] != MACE:
            statuses.append(dict(type=o["type"], start=o["tick"], end=o["end"], target=entity(f["Target"]),
                                 owner=entity(f["Owner"]), ability=types[int(f["AbilityType"])] if "AbilityType" in f else None,
                                 duration=float(f["Duration"]), endpoint=f.get("TargetPosition")))
    shots = []
    for o in objects:
        if o["type"] != MACE:
            continue
        f = o["samples"][0]["fields"]
        start, end = o["tick"], o["end"]
        owner = entity(f["Owner"])
        final_owner=next((entity(sample["fields"]["Owner"]) for sample in reversed(o["samples"]) if "Owner" in sample["fields"]),owner)
        if end is None:raise ValueError(f"Recording ends during Storm Mace from {owner} at {start}")
        removal = o.get("removal") or {}
        hit = removal.get(-2094430326)
        target = hit[1] if hit and hit[1][0] else None
        effects = [s for s in statuses if s["target"]==target and s["owner"]==final_owner and s["ability"]==ABILITY and s["start"]==end]
        pins = [dict(s,beforeRemoval=state(target,s["end"]-1) if s["end"] else None,
                     afterRemoval=state(target,s["end"]) if s["end"] else None)
                for s in statuses if s["type"]==INCAP and s["target"]==target and s["ability"]==ABILITY
                and any(p["type"]==MARKED_PUSH and p["end"]==s["start"] and p["owner"]==s["owner"] for p in effects)]
        marked = [s for s in statuses if target and s["type"]==STATIC and s["target"]==target and s["start"]<end and (s["end"] is None or s["end"]>=end)]
        onset=start
        while onset-1 in windup_ticks[owner]:
            onset-=1
        target_path=[state(target,t) for t in range(start,end+1)] if target else []
        rites=next((loadout for t,loadout in reversed(equipped[owner]) if t<=start),None)
        shots.append(dict(start=start, end=end, owner=owner, finalOwner=final_owner,target=target, rites=rites,aim=vector(f["Direction"]), origin=vector(f["StartPosition"]),
                          windup=start-onset, elapsed=[elapsed[owner].get(t) for t in range(onset,start)],
                          targetType=actor_types.get(target),travel=target_path,millis=[clocks.get(t) for t in range(onset-1,end+1)],
                          range=float(f["Range"]), ownerAtRelease=state(owner,start), flight=removal.get(-845891075,[0,None])[1],
                          before=state(target,end-1) if target else None, after=state(target,end) if target else None,
                          markedBefore=marked, effects=effects, pins=pins))
    return dict(recording=replay.name, decodedSnapshots=coverage.decoded, shots=shots)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","registry","reader","actors","output"):p.add_argument(key,type=Path)
    p.add_argument("--version",type=int,choices=(409,410),default=410)
    p.add_argument("--recording")
    a=p.parse_args()
    headers=map(json.loads,a.headers.read_text("utf-8-sig").splitlines())
    records=[dict(measure(Path(h["file"]),a.registry,a.reader,a.actors,h["championIds"]),map=h["map"])
             for h in headers if h.get("version")==a.version and FREYA in h.get("championIds",())
             and (not a.recording or Path(h["file"]).name==a.recording)]
    if not records:raise ValueError("No matching Freya recording")
    a.output.write_text(json.dumps(dict(version=a.version,recordings=records),indent=2)+"\n")
    print(sum(len(r["shots"]) for r in records),"Storm Mace launches")
