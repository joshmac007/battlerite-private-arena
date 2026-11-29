"""Compare the triggered Sunrise teleport with original v410 actor poses and status transitions."""
import argparse
from bisect import bisect_right
import json
import math
from pathlib import Path
import subprocess
import tempfile

from attributed_casts import entity
from cast_trace import object_histories,trace
from compare_fireball import vector
from compare_intervene import SIRIUS,SUNRISE_TRANCE,SUNRISE_FLY,pose
from replay_world import stock_types

MIRROR_TRAVEL=629318720
MIRROR_IMAGE=1542592337
THE_PRESTIGE=1790910122


def body_tracks(samples,kinds):
    """Retain the last transmitted pose even when a stationary champion sends only state deltas."""
    states={}
    tracks={kind:([],[]) for kind in kinds}
    for s in samples:
        if s["type"] not in tracks:continue
        state=states.setdefault((s["actor"],s["generation"]),{})
        state.update(s["fields"])
        solid="x" in state and state.get("IsDead")!="True" and state.get("IsImmaterial")!="True"
        ticks,positions=tracks[s["type"]]
        ticks.append(s["tick"])
        positions.append(pose(state) if solid else None)
    return tracks


def prior_positions(track,start):
    ticks,positions=track
    result=[]
    for tick in range(start,start+39):
        index=bisect_right(ticks,tick-1)-1
        result.append(positions[index] if index>=0 else None)
    return result


def compare(args):
    header,=[h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines())
             if h.get("version")==410 and Path(h["file"]).name==args.recording]
    kinds=[k for k in header["championIds"] if k!=SIRIUS]
    if len(kinds)!=3 or len(set(kinds))!=3:raise ValueError("Expected four distinct champions including Sirius")
    path=Path(header["file"]);registry=args.game/"Battlerite/NetworkStructure.bin"
    types=stock_types(registry)
    objects,_=object_histories(path,registry,args.object_reader,{SUNRISE_TRANCE,SUNRISE_FLY,MIRROR_IMAGE,THE_PRESTIGE,MIRROR_TRAVEL},all_fields=True)
    flights=[o for o in objects if o["type"]==SUNRISE_FLY]
    observed=trace(path,registry,args.actor_reader,[o["tick"]+d for o in flights for d in (0,18)],
                   header["championIds"],window_only=True,include_world_clock=True,full_history_types=kinds)
    if observed["unparsedActorEntries"] or observed["unparsedWorldSnapshots"]:raise ValueError("Incomplete Sirius actor trace")
    tracks=body_tracks(observed["samples"],kinds)
    fixtures=[];cases=[]
    for o in flights:
        t=o["tick"];end=o["end"]
        first=o["samples"][0]["fields"];owner=entity(first["Owner"])
        stance,=[s for s in objects if s["type"]==SUNRISE_TRANCE and s["end"]==t and entity(s["samples"][0]["fields"]["Owner"])==owner]
        actor=[s for s in observed["samples"] if (s["actor"],s["generation"])==owner and t-17<=s["tick"]<=end+1]
        current={k:v for s in actor if s["tick"]<=t for k,v in s["fields"].items()}
        poses={s["tick"]-t:pose(s["fields"]) for s in actor if t<=s["tick"]<=end and "x" in s["fields"]}
        updates=[s for s in o["samples"] if s["tick"]>t+2 and "TargetPosition" in s["fields"]]
        final=updates[-1]["fields"]["TargetPosition"] if updates else first["TargetPosition"]
        clock=observed["clockMillis"]
        fixtures.append({"Map":header["map"],"Origin":pose(current),"FirstDestination":vector(first["TargetPosition"]),
                         "Destination":vector(final),"Millis":[clock[t+i]-clock[t] for i in range(39)],
                         "BodyTypes":kinds,"Bodies":[prior_positions(tracks[kind],t) for kind in kinds]})
        land=next((s["tick"]-t for s in actor if s["tick"]>=t and s["fields"].get("IsUnHitable")=="False"),None)
        summons=[]
        for obj in objects:
            if land is None or obj["type"] not in (MIRROR_IMAGE,THE_PRESTIGE):continue
            if obj["tick"]>t+land or obj["end"] is not None and obj["end"]<=t+land:continue
            prior=[s for s in obj["samples"] if s["tick"]<=t+land and "Position" in s["fields"]]
            if not prior:continue
            point=vector(prior[-1]["fields"]["Position"])
            first_fields=obj["samples"][0]["fields"]
            if obj["type"]==MIRROR_IMAGE:
                travel,=[m for m in objects if m["type"]==MIRROR_TRAVEL and m["end"]==obj["tick"]-1 and
                         entity(m["samples"][0]["fields"]["Owner"])==entity(first_fields["Owner"])]
                cast=travel["samples"][0]["fields"]
                fixtures[-1]["MirrorOrigin"]=vector(cast["StartPosition"])
                fixtures[-1]["MirrorAim"]=vector(cast["TargetPosition"])
            summons.append({"type":obj["type"],"entity":obj["entity"],"owner":entity(first_fields["Owner"]),
                            "ability":types[int(first_fields["AbilityType"])],"spawnTick":obj["tick"],"removalTick":obj["end"],
                            "position":point,"positionSampleTick":prior[-1]["tick"],
                            "distanceFromDestination":math.dist(point,fixtures[-1]["Destination"])})
        cases.append({"trigger":t,"stance":stance["tick"],"removalAge":end-t,"landAge":land,"poses":poses,
                      "originalSummonsAtLanding":summons,
                      "transmittedHealth":[[s["tick"]-t,float(s["fields"]["Health"])] for s in actor if "Health" in s["fields"]],
                      "rites":next((s["equippedBattlerites"] for s in actor if s["tick"]==t),None)})
    with tempfile.TemporaryDirectory() as folder:
        p=Path(folder)/"sunrise.json";p.write_text(json.dumps(fixtures))
        lines=subprocess.check_output([args.room,args.game,"--sunrise-flights",p]).splitlines()
    for row,f,line in zip(cases,fixtures,lines,strict=True):
        private=json.loads(line);row.update(fixture=f,private=private)
        errors={age:math.dist(v,private["poses"][age]) for age,v in row["poses"].items()}
        row["positionError"]=max(errors.values())
        row["firstPositionDivergence"]=next(({"age":age,"tick":row["trigger"]+age,"error":e}
                                             for age,e in errors.items() if e>=.25),None)
        row["landingTickMatches"]=None if row["landAge"] is None else private["land"]==row["landAge"]
        row["healAtOriginalRemoval"]=private["heal"]==row["removalAge"]
    triggers={o["tick"] for o in flights}
    return {"gameplayVersion":410,"recording":path.name,"trances":sum(o["type"]==SUNRISE_TRANCE for o in objects),
            "untriggeredStances":[{"raised":o["tick"],"removed":o["end"]} for o in objects
                                  if o["type"]==SUNRISE_TRANCE and o["end"] not in triggers],
            "scope":"Room Q and a separate melee input trigger each teleport. Starting position, aim revisions, world clock and the three surrounding body positions before each step come from retail. Zander casts Space before the counter when his base Mirror Image is present on landing. Its origin and initial aim come from the retail cast. Other opponents use stand-ins of the recorded physics radius. The Prestige is omitted. A separate encounter wounds Sirius and an ally at the destination to test healing. Travel starts are aligned at the trigger. The original records sparse health changes. The equipped retail battlerites are recorded and omitted from the private encounter.","cases":cases}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("room","game","headers","actor_reader","object_reader","output"):parser.add_argument(arg,type=Path)
    parser.add_argument("--recording",default="261124-060238.clientreplay")
    args=parser.parse_args();report=compare(args);cases=report["cases"]
    args.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(len(cases),"triggers;",sum(c["landingTickMatches"] is True for c in cases),"landings at the observed tick;",
          sum(c["healAtOriginalRemoval"] for c in cases),"heals at the original removal;",
          sum(c["positionError"]<.25 for c in cases),"trajectories within .25 units")
    failures=[]
    for case in cases:
        divergence=case["firstPositionDivergence"]
        if divergence:
            print("Sirius position diverged:",divergence)
            failures.append(case["trigger"])
    expected={"261124-060238.clientreplay":18,"261124-053721.clientreplay":8}
    if failures or not cases or len(cases)!=expected.get(args.recording,len(cases)) or any(c["landingTickMatches"] is not True or not c["healAtOriginalRemoval"] or
            c["private"]["selfHealing"]!=12 or c["private"]["allyHealing"]!=12 or c["private"]["energy"]!=5 for c in cases):
        raise SystemExit("Sunrise timing, trajectory, healing or energy regression")
