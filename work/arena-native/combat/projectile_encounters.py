"""Pair attributed original projectile releases with their terminating snapshots."""
import argparse
from collections import Counter
import json
from pathlib import Path
import struct
import subprocess
import tempfile

from attributed_casts import entity
from cast_trace import trace
from replay_world import Coverage, resolved_snapshots, stock_types


def target_summary(casts):
    groups=Counter()
    other_types=Counter()
    for cast in casts:
        if cast["end"] is None:
            groups["removalUnobserved"]+=1
        elif cast["target"] is None:
            groups["noTerminalTarget"]+=1
        else:
            owner=(cast["lastOwnerActor"] or {}).get("spawnTeam")
            target=(cast["targetActor"] or {}).get("spawnTeam")
            if owner is None or target is None:
                groups["targetWithoutObservedActorTeam"]+=1
                other_types[cast.get("terminalTargetType")]+=1
            else:
                groups["sameSpawnTeam" if owner==target else "differentSpawnTeam"]+=1
    return {"byTerminalTarget":dict(groups),"unclassifiedTargetTypes":[
        {"type":kind,"contacts":count} for kind,count in other_types.most_common()]}


def encounters(header,index,abilities,registry,reader,actor_reader,target_teams=False):
    path=Path(header["file"])
    types=stock_types(registry)
    wanted={(tuple(e["entity"]),e["tick"]):e for e in index["releases"] if e["ability"] in abilities}
    if not wanted:return None
    training=header["matchType"]=="TRAINING"
    times={}
    live={}
    cases=[]
    actors_at_spawn={}
    active_types={}
    actor_types=set(header["championIds"])|{402645651}
    entries=[]
    repeated_spawns=0
    coverage=Coverage()
    with tempfile.TemporaryDirectory() as directory:
        batch=Path(directory)/"launches.bin"
        with batch.open("wb") as out:
            for _,tick,ms,removed,changes in resolved_snapshots(path.read_bytes(),coverage,registry):
                if training or target_teams:times[tick]=ms
                for e,g,payload in removed:
                    event=live.pop((e,g),None)
                    if event is None:continue
                    field=(payload or {}).get(-2094430326)
                    target=field[1] if field and field[0]==6 and field[1][1] else None
                    event.update(end=tick,endMillis=ms,target=target,removal=payload)
                    if target_teams:
                        event["terminalTargetType"]=active_types.get(tuple(target)) if target else None
                if target_teams:
                    for e,g,_ in removed:
                        active_types.pop((e,g),None)
                for e,g,w,b in changes:
                    if target_teams and w:
                        active_types[e,g]=types[w]
                    if target_teams and w and types[w] in actor_types and (e,g) not in actors_at_spawn:
                        actor={"type":types[w]}
                        actors_at_spawn[e,g]=actor
                        entries.append((actor,tick,ms))
                        out.write(struct.pack("<iii",types[w],b.n,b.b))
                        out.write(b.p)
                    indexed=wanted.get(((e,g),tick))
                    event=live.get((e,g))
                    if indexed is not None and event is None:
                        if not w or types[w]!=indexed["object"]:raise ValueError("Indexed object does not match replay")
                        event=dict(indexed,worldMillis=ms,end=None,endMillis=None,target=None,removal=None,stateChanges=[])
                        live[e,g]=event
                        cases.append(event)
                    else:
                        if event is None:continue
                        if w and types[w]!=event["object"]:raise ValueError("Live projectile changed type")
                        if w and indexed is not None:repeated_spawns+=1
                    entries.append((event,tick,ms))
                    out.write(struct.pack("<iii",event["object"],b.n,b.b))
                    out.write(b.p)
        if len(cases)!=len(wanted) or coverage.failures:
            observed={(tuple(e["entity"]),e["tick"]) for e in cases}
            raise ValueError(f"{path.name}: {len(cases)}/{len(wanted)} releases, missing {list(wanted.keys()-observed)[:4]}, snapshot errors {dict(coverage.failures)}")
        subprocess.run([str(reader),str(registry),str(batch),*map(str,sorted({e["object"] for e in cases}|{a["type"] for a in actors_at_spawn.values()}))],check=True)
        with Path(str(batch)+".jsonl").open() as rows:
            states={}
            for (e,tick,ms),line in zip(entries,rows,strict=True):
                row=json.loads(line)
                if row["error"]:raise ValueError(row["error"])
                if "object" not in e:
                    team=row["fields"].get("Team")
                    e["spawnTeam"]=int(team) if team is not None else None
                    continue
                key=tuple(e["entity"])
                if "launchState" not in e:
                    e["launchState"]=row["fields"]
                    states[key]=dict(row["fields"])
                else:
                    changed={k:v for k,v in row["fields"].items() if states[key].get(k)!=v}
                    if changed:
                        e["stateChanges"].append({"tick":tick,"millis":ms,"fields":changed})
                        states[key].update(changed)
                e["lastObservedOwner"]=states[key].get("Owner")
    centers=sorted({t for e in cases for t in (e["tick"],e["end"] or e["tick"])})
    if training:
        centers=list(range(18,max(centers)+51,50))
    has_dummy=any(e.get("terminalTargetType")==402645651 for e in cases)
    actors=trace(path,registry,actor_reader,centers,sorted(actor_types),full_history_types=(402645651,) if has_dummy else ())
    if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:raise ValueError("Incomplete actor observations")
    sampled={(r["tick"],r["actor"],r["generation"]):r["fields"] for r in actors["samples"]}
    for e in cases:
        def read(t,actor,field):
            return sampled.get((t,*actor),{}).get(field)
        e["ownerAtRelease"]={k:float(v) for k,v in sampled.get((e["tick"],*e["owner"]),{}).items()
                             if k in ("x","y","Energy")}
        if target_teams:
            e["ownerActor"]=actors_at_spawn.get(tuple(e["owner"]))
            e["lastOwnerActor"]=actors_at_spawn.get(entity(e["lastObservedOwner"]))
            e["targetActor"]=actors_at_spawn.get(tuple(e["target"])) if e["target"] is not None else None
        if e["target"] is not None:
            end=e["end"]
            full_target_history=training or e.get("terminalTargetType")==402645651
            # Stock sends deltas. Keep both the value and its sample tick.
            def last_health(t):
                for j in range(t,-1 if full_target_history else end-18,-1):
                    value=read(j,e["target"],"Health")
                    if value is not None:return {"tick":j,"health":float(value)}
            e["lastReportedPriorTargetHealth"]=last_health(end-1)
            health=read(end,e["target"],"Health")
            e["targetHealthReportedAtRemoval"]=None if health is None else float(health)
            e["ownerEnergyReportedAtRemoval"]=read(end,e["owner"],"Energy")
            if full_target_history:
                e["flightClockMillis"]=[times.get(t) for t in range(e["tick"],end+1)]
                for j in range(e["tick"],-1,-1):
                    position=sampled.get((j,*e["target"]),{})
                    if "x" in position and "y" in position:
                        e["targetPoseAtLaunch"]={"sampleTick":j,"x":float(position["x"]),"y":float(position["y"])}
                        break
    result={"recording":path.name,"gameplayVersion":header["version"],"assetRevision":header.get("assetRevision"),
            "map":header["map"],"matchType":header["matchType"],"snapshots":coverage.snapshots,
            "unparsedSnapshots":dict(coverage.failures),"unparsedActorEntries":actors["unparsedActorEntries"],
            "repeatedSpawnEntries":repeated_spawns,"casts":cases}
    if target_teams:result["targetSummary"]=target_summary(cases)
    return result


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","index","registry","reader","actor_reader","output"):cli.add_argument(key,type=Path)
    cli.add_argument("--ability",type=int,nargs="+",required=True)
    cli.add_argument("--recording",action="append",help="Restrict the scan to a named recording; repeat for several.")
    cli.add_argument("--target-teams",action="store_true",help="Resolve each owner and terminal target against its original actor spawn and team.")
    args=cli.parse_args()
    headers={Path(h["file"]).name:h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines())}
    indexed=json.loads(args.index.read_bytes())["recordings"]
    if args.recording:
        wanted=set(args.recording)
        indexed=[r for r in indexed if r["recording"] in wanted]
        if {r["recording"] for r in indexed}!=wanted:raise ValueError("A requested recording is missing from the index")
    cases=[rec for r in indexed if
           (rec:=encounters(headers[r["recording"]],r,args.ability,args.registry,args.reader,args.actor_reader,args.target_teams))]
    if not cases:raise ValueError("No attributed releases")
    result={"abilities":args.ability,"scope":"Original native launch state, changed fields and removal payloads. Last observed ownership follows transmitted Owner fields. The terminal target alone does not establish the cause of a health change. Adjacent health values can include other sources; absent values are unknown.","recordings":cases}
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    print([(r["recording"],len(r["casts"]),sum(e["target"] is not None for e in r["casts"])) for r in cases])
