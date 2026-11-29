"""Measure Raigon and Sirius melee releases, original cast clocks and contact vitals."""
import argparse
from bisect import bisect_right
from collections import defaultdict
import json
from pathlib import Path
import re

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from compare_ulric_hammers import identify_targets
from other_side_evidence import HEARTS
from replay_world import Coverage, snapshots, stock_wire

RAIGON=1749055646
SWINGS={149552258:718188854,2102786788:1183138650}
SIRIUS=259914044
CRESCENTS={1576996439:359156696,222924065:1938392359,818600880:1764869728}
FREYA=1606711539
BASHES={1287632814:1973670146,930103120:164840349,1990146786:552896353}
WEAKEN,TRANCE,FLIGHT,CARD_SHIELD=876099280,614983830,1381280837,1247743968


def read(path,registry,objects_reader,actors_reader,heroes,swings=SWINGS,include_clock=False):
    bash=swings==BASHES
    static,shield,push=1714635524,879400155,39
    objects,coverage=object_histories(path,registry,objects_reader,set(swings)|{HEARTS,WEAKEN,TRANCE,FLIGHT,CARD_SHIELD}|({static,shield,push} if bash else set()),all_fields=True)
    trace_data=trace(path,registry,actors_reader,[],heroes,full_history_types=heroes)
    if trace_data["unparsedWorldSnapshots"] or trace_data["unparsedActorEntries"]:raise ValueError("Actor decode failure")
    history=defaultdict(list)
    times=defaultdict(list)
    for row in trace_data["samples"]:
        who=row["actor"],row["generation"]
        state=dict(history[who][-1]) if history[who] else {}
        for k in ("x","y","Health","Shield","MaxRecoveryHealth","Energy","Rage","Team","AimDirection","AimDirectionOffset","CastingAbilityType","IsCasting","IsPostCasting","CastingAbilityCastTime","CastingAbilityPostCastTime","AbilityCastCount"):
            if k in row["fields"]:state[k]=row["fields"][k]
        if bash and row["equippedBattlerites"] is not None:state["rites"]=row["equippedBattlerites"]
        history[who].append(state);times[who].append(row["tick"])
    def at(who,t):
        i=bisect_right(times[who],t)-1
        return history[who][i] if i>=0 else {}
    def vitals(who,t):
        s=at(who,t)
        return {k:float(s[k]) for k in ("Health","Shield","Energy","Rage","MaxRecoveryHealth","Team") if k in s}
    cases=[]
    statuses=defaultdict(list)
    for o in objects:
        if o["type"] in swings:continue
        f=o["samples"][0]["fields"]
        statuses[o["type"],entity(f["Target"])].append(o)
    def active(kind,who,t):
        return [dict(entity=o["entity"],start=o["tick"],end=o["end"],owner=entity(o["samples"][0]["fields"]["Owner"]),
                     abilityWire=o["samples"][0]["fields"].get("AbilityType"))
                for o in statuses[kind,who] if o["tick"]<=t and (o["end"] is None or t<o["end"])]
    for obj in objects:
        if obj["type"] not in swings:continue
        t=obj["tick"];f=obj["samples"][0]["fields"];owner=entity(f["Owner"]);s=at(owner,t)
        ids=[entity(ref) for ref in re.findall(r"\{[^}]+\}",f["TargetsHit"])]
        wire=str(stock_wire(registry,swings[obj["type"]]))
        if f["AbilityType"]!=wire:raise ValueError("Unexpected swing attribution")
        onset=t
        while onset>t-50 and at(owner,onset-1).get("IsCasting")=="True" and at(owner,onset-1).get("CastingAbilityType")==wire and at(owner,onset-1).get("IsPostCasting")!="True":
            onset-=1
        cases.append(dict(release=t,object=obj["type"],ability=swings[obj["type"]],expiration=obj["end"],owner=owner,
            windupTicks=t-onset if onset<t else None,origin=[float(s["x"]),float(s["y"])],aim=vector(s["AimDirection"]) if "AimDirection" in s else None,
            aimOffset=vector(s["AimDirectionOffset"]) if "AimDirectionOffset" in s else None,weakens=active(WEAKEN,owner,t),
            targetEntities=ids,ownerBefore=vitals(owner,t-1),ownerAfter=vitals(owner,t),
            targets=[dict(entity=k,before=vitals(k,t-1),after=vitals(k,t),hearts=active(HEARTS,k,t),cardShields=active(CARD_SHIELD,k,t),
                          countered=bool(active(TRANCE,k,t-1) and any(o["tick"]==t for o in statuses[FLIGHT,k])),
                          position=[float(at(k,t)[n]) for n in ("x","y")] if "x" in at(k,t) else None) for k in ids]))
        if bash:
            cases[-1].update(rites=s.get("rites"),electricShields=active(shield,owner,t-1))
            for who,hit in zip(ids,cases[-1]["targets"]):
                hit["staticBefore"]=active(static,who,t-1)
                hit["pushes"]=[dict(duration=float(o["samples"][0]["fields"]["Duration"]),endpoint=o["samples"][0]["fields"]["TargetPosition"])
                               for o in statuses[push,who] if o["tick"]==t and o["samples"][0]["fields"].get("AbilityType")==wire
                               and entity(o["samples"][0]["fields"]["Owner"])==owner]
    if cases:identify_targets(path,registry,cases)
    report=dict(recording=path.name,gameplayVersion=410,decodedSnapshots=coverage.decoded,cases=cases)
    if include_clock and cases:
        coverage=Coverage()
        frames={t:ms for _,t,ms,_,_ in snapshots(path.read_bytes(),coverage,registry)}
        if coverage.failures:raise ValueError("Missing world clock")
        lo=min(c["release"]-c["windupTicks"]-1 for c in cases if c["windupTicks"])
        hi=max(c["release"] for c in cases)+16
        report.update(firstFrame=lo,worldMillis=[frames[t] for t in range(lo,hi+1)])
        for c in cases:
            who=tuple(c["owner"]);t=c["release"];windup=c["windupTicks"]
            if windup is None:continue
            c["castElapsed"]=[float(at(who,i).get("CastingAbilityCastTime",0)) for i in range(t-windup,t)]
            c["countBefore"]=at(who,t-1).get("AbilityCastCount")
            c["countAtRelease"]=at(who,t).get("AbilityCastCount")
            c["postClear"]=next((i for i in range(t+1,t+17) if at(who,i).get("IsCasting")=="False"),None)
    return report

if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","game","reader","actors","output"):cli.add_argument(key,type=Path)
    champion=cli.add_mutually_exclusive_group()
    champion.add_argument("--sirius",action="store_true",help="Read regular and charged Crescent Strike.")
    champion.add_argument("--freya",action="store_true",help="Read the three Bash combo swings.")
    a=cli.parse_args()
    headers=[json.loads(s) for s in a.headers.read_text("utf-8-sig").splitlines()]
    hero,swings=(SIRIUS,CRESCENTS) if a.sirius else (FREYA,BASHES) if a.freya else (RAIGON,SWINGS)
    reports=[dict(read(Path(h["file"]),a.game/"Battlerite/NetworkStructure.bin",a.reader,a.actors,h["championIds"],swings,include_clock=True),map=h["map"])
             for h in headers if h.get("version")==410 and hero in h.get("championIds",[])]
    if not any(r["cases"] for r in reports):raise ValueError("No original releases")
    a.output.write_text(json.dumps({"recordings":reports},indent=2)+"\n")
    print(sum(len(r["cases"]) for r in reports),"original releases")
