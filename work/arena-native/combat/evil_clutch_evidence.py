"""Trace Thorn's original Evil Clutch travel, passengers, roots and Whiplash recasts."""
import argparse
from bisect import bisect_right
from collections import Counter, defaultdict
import json
import math
from pathlib import Path
import re
from statistics import median
import struct
import subprocess
import tempfile

from attributed_casts import entity
from cast_trace import trace
from replay_world import Coverage, resolved_snapshots, stock_types


CLUTCH, TRAVEL = 1104790984, 1326854118
WHIPLASH = 967473878
KINDS = {TRAVEL, 39, 1652247682, 2103673506, 1283697503}


def profile(header, original, registry, reader):
    types = stock_types(registry)
    coverage = Coverage()
    live, objects, entries = {}, [], []
    hero_types=set(header["championIds"])
    actors={}
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder)/"states.bin"
        with path.open("wb") as out:
            for _,tick,ms,removed,changes in resolved_snapshots(Path(header["file"]).read_bytes(),coverage,registry):
                for e,g,_ in removed:
                    rec=live.pop((e,g),None)
                    if rec is not None:
                        rec.update(end=tick,endMillis=ms)
                for e,g,wire,b in changes:
                    if wire and types[wire] in hero_types and (e,g) not in actors:
                        actor={"entity":[e,g],"object":types[wire],"tick":tick,"samples":[]}
                        actors[e,g]=actor
                        entries.append((actor,tick,ms))
                        actor["millis"]=ms
                        out.write(struct.pack("<3i",actor["object"],b.n,b.b))
                        out.write(b.p)
                    if wire and types[wire] in KINDS and (e,g) not in live:
                        rec={"entity":[e,g],"object":types[wire],"tick":tick,"millis":ms,
                             "end":None,"endMillis":None,"samples":[]}
                        objects.append(rec)
                        live[e,g]=rec
                    rec=live.get((e,g))
                    if rec is not None:
                        entries.append((rec,tick,ms))
                        out.write(struct.pack("<3i",rec["object"],b.n,b.b))
                        out.write(b.p)
        if coverage.failures:
            raise ValueError(dict(coverage.failures))
        subprocess.run([str(reader),str(registry),str(path),*map(str,sorted(KINDS|hero_types))],check=True)
        with Path(str(path)+".jsonl").open() as lines:
            for (rec,tick,ms),line in zip(entries,lines,strict=True):
                row=json.loads(line)
                if row["error"]:
                    raise ValueError((rec["entity"],tick,row["error"]))
                fields=row["fields"]
                if tick==rec["tick"]:
                    rec["owner"]=entity(fields.get("Owner"))
                    rec["target"]=entity(fields.get("Target"))
                    rec["ability"]=types[int(fields["AbilityType"])] if "AbilityType" in fields else None
                    rec["team"]=int(fields["Team"]) if "Team" in fields else None
                if fields:
                    rec["samples"].append({"age":tick-rec["tick"],"elapsedMillis":ms-rec["millis"],"fields":fields})
    index={(tuple(r["entity"]),r["tick"]):r for r in original["releases"] if r["ability"]==CLUTCH}
    cases=[]
    for cast in (r for r in objects if r["object"]==TRAVEL and r["ability"]==CLUTCH):
        indexed=index[tuple(cast["entity"]),cast["tick"]]
        if cast["owner"]!=tuple(indexed["owner"]):
            raise ValueError("Wrong cast owner")
        cast["equippedBattlerites"]=indexed["equippedBattlerites"]
        # Component motion can be visible before a state-table flag is sent.
        # Report explicit observations without filling the initial state from defaults.
        cast["firstMovingFlag"]=next((s["age"] for s in cast["samples"]
            if s["fields"].get("HasStartedMoving")=="True"),None)
        cast["relatedOwnerEffects"]=[dict({k:v for k,v in effect.items() if k!="samples"},
                                         initialState=effect["samples"][0]["fields"] if effect["samples"] else {})
            for effect in objects
            if effect["object"]!=TRAVEL and effect["owner"]==cast["owner"] and effect["ability"] in (CLUTCH,WHIPLASH)
            and cast["tick"]<=effect["tick"]<=cast["tick"]+115]
        for effect in cast["relatedOwnerEffects"]:
            target=actors.get(effect["target"],{})
            owner=actors.get(cast["owner"],{})
            effect["targetTeam"]=target.get("team")
            effect["ownerTeam"]=owner.get("team")
            effect["targetIsAlly"]=None if None in (target.get("team"),owner.get("team")) else target["team"]==owner["team"]
        cases.append(cast)
    if len(cases)!=len(index):
        raise ValueError(f"Decoded {len(cases)} of {len(index)} independently indexed casts")
    return {"recording":original["recording"],"gameplayVersion":header["version"],"map":header["map"],
            "assetRevision":header.get("assetRevision"),"observedSnapshots":coverage.snapshots,
            "unparsedSnapshots":dict(coverage.failures),"decodedObjectEntries":len(entries),
            "scope":"First reported state changes on the original effect and nearby releases explicitly owned by the same actor with Evil Clutch or Whiplash as source. An absent flag or passenger is unknown. Positions are native object-state fields. Separate component movement and effects credited to another source are outside this trace.",
            "cases":cases}


def attach_actor_observations(report, header, registry, actor_reader):
    cases=report["cases"]
    centers=sorted({t for c in cases for t in range(c["tick"]-65,c["tick"]+165,40)})
    data=trace(Path(header["file"]),registry,actor_reader,centers,header["championIds"])
    if data["unparsedActorEntries"] or data["unparsedWorldSnapshots"]:
        raise ValueError("Incomplete original actor trace")
    observations=defaultdict(list)
    clock={}
    for row in data["samples"]:
        clock[row["tick"]]=row["worldMillis"]
        for name in ("x","y","Health","Energy"):
            if name in row["fields"]:
                observations[(row["actor"],row["generation"]),name].append((row["tick"],float(row["fields"][name])))

    def state(actor,tick):
        result={}
        for name in ("x","y","Health","Energy"):
            history=observations[tuple(actor),name]
            end=bisect_right(history,(tick,float("inf")))
            if end:
                at,value=history[end-1]
                if tick-at<=45:
                    result[name]={"value":value,"ageTicks":tick-at}
        return result

    for c in cases:
        c["casterAtRelease"]=state(c["owner"],c["tick"])
        for e in c["relatedOwnerEffects"]:
            if e["object"] not in (39,1652247682) or e["target"] is None:
                continue
            t=e["tick"]
            e["casterAtOnset"]=state(c["owner"],t)
            e["targetObservations"]=[{"fromOnset":age,"worldMillis":clock.get(t+age),"fields":state(e["target"],t+age)}
                                       for age in sorted({-1,0,1,4,8,12, max(0,(e["end"] or t)-t)})]
    report["actorFields"]="Dated actor observations at release and at displacement or root onset. Each field includes the age of its most recent sample, up to 45 ticks. Missing fields and unrelated combat inputs remain unknown."


def pull_diagnostics(cases):
    def vector(text):
        match=re.fullmatch(r"\{X:(\S+) Y:(\S+)\}",text or "")
        return tuple(map(float,match.groups())) if match else None

    def pose(fields,max_age=1):
        if all(k in fields and fields[k]["ageTicks"]<=max_age for k in ("x","y")):
            return fields["x"]["value"],fields["y"]["value"]

    errors, times, curve_errors=[],[],[]
    for cast in cases:
        marker=vector(cast["samples"][0]["fields"].get("Position"))
        for pull in cast["relatedOwnerEffects"]:
            if pull["object"]!=39 or pull["ability"]!=CLUTCH:
                continue
            path=pull["targetObservations"]
            start=pose(next(s["fields"] for s in path if s["fromOnset"]==0))
            caster=pose(pull["casterAtOnset"])
            endpoint=vector(pull["initialState"].get("TargetPosition"))
            if not all((marker,start,caster,endpoint)) or math.dist(marker,caster)<.001:
                continue
            length=max(0,math.dist(start,caster)-1.25)
            heading=[(a-b)/math.dist(marker,caster) for a,b in zip(caster,marker)]
            predicted=[x+d*length for x,d in zip(start,heading)]
            duration=float(pull["initialState"]["Duration"])
            position_error=math.dist(endpoint,predicted)
            duration_error=length*.08-duration
            errors.append(position_error)
            times.append(abs(duration_error))
            follow=[]
            for s in path:
                pos=pose(s["fields"],0)
                if not pos or s["worldMillis"] is None or duration<=0:continue
                t=(s["worldMillis"]-pull["millis"])/(1000*duration)
                if not 0<t<1:continue
                # Existing private WallKnockbackProgress used by Bakko and
                # originally fitted to the separate KnockbackWallEffect type.
                fraction=t*(2.5+t*(-2+.5*t))
                q=[a+(b-a)*fraction for a,b in zip(start,endpoint)]
                error=math.dist(pos,q)
                curve_errors.append(error)
                follow.append({"fromOnset":s["fromOnset"],"privateWallCurvePositionError":error})
            pull["prediction"]={"targetStart":start,"computedEndpoint":predicted,"endpointError":position_error,
                                "computedDurationSeconds":length*.08,"durationDifferenceSeconds":duration_error,
                                "motionWithTransmittedEndpointAndDuration":follow}
    def stats(v):
        return {"count":len(v),"median":median(v),"max":max(v)} if v else {"count":0}
    return {"method":"Project the target toward the caster along the direction from the ground marker to the caster at contact. Travel equals caster-target separation minus the authored 1.25 offset, with duration at 0.08 seconds per unit. Use transforms dated at contact or one tick earlier. The motion check separately uses the transmitted endpoint and duration. These are projections against a single recording.",
            "eligibleEndpoints":stats(errors),"absoluteDurationErrorSeconds":stats(times),
            "wallKnockbackCurvePositionError":stats(curve_errors)}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","index","registry","reader","actor_reader","output"):
        parser.add_argument(name,type=Path)
    args=parser.parse_args()
    headers={Path(h["file"]).name:h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines())}
    records=[profile(headers[r["recording"]],r,args.registry,args.reader)
             for r in json.loads(args.index.read_bytes())["recordings"] if r["gameplayVersion"]==410 and
             any(e["ability"]==CLUTCH for e in r["releases"])]
    if not records:
        raise ValueError("No original v410 Evil Clutch cases")
    for r in records:
        attach_actor_observations(r,headers[r["recording"]],args.registry,args.actor_reader)
        r["pullDiagnostics"]=pull_diagnostics(r["cases"])
    args.output.write_text(json.dumps({"ability":CLUTCH,"recordings":records},indent=2)+"\n","utf-8")
    for r in records:
        print(r["recording"],len(r["cases"]),Counter(c["firstMovingFlag"] for c in r["cases"]))
