"""Replay a retail Fire Storm in the private projectile solver using original actor tracks."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import tempfile

from cast_trace import trace
from compare_fireball import vector
from fireball_cast_timing import object_state_fields
from replay_world import stock_wire,stock_types,Coverage,snapshots


def orb_observations(path,targets,through,registry,reader,game,map_id):
    orb=1626604741
    types=stock_types(registry)
    active=set()
    wanted=set()
    births={}
    deaths={}
    coverage=Coverage()
    for _,tick,_,removed,changes in snapshots(path.read_bytes(),coverage,registry):
        if tick>through:break
        for i,g,_ in removed:
            if (i,g) in active:deaths[i,g]=tick
            active.discard((i,g))
        for i,g,w,_ in changes:
            if w and (i,g) in targets and types[w]==orb:
                if (i,g) not in active:births[i,g]=tick
                active.add((i,g))
        wanted.update((tick,i,g) for i,g in active)
    if coverage.failures:raise ValueError("Incomplete original orb history")
    if not wanted:return [],{},{}
    tool=Path(__file__).resolve().parents[1]/"bootstrap"/"ArenaMap.exe"
    objects=json.loads(subprocess.check_output([str(tool),str(game),map_id,"--objects"]))
    spawners=[row for row in objects if row["type"]=="1033884664"]
    spawner=spawners[0] if len(spawners)==1 else None
    starts={key:{"tick":tick,"mapObject":spawner} for key,tick in births.items() if spawner}
    states=object_state_fields(path,wanted,registry,reader,orb,window_only=True)
    result=[]
    for (tick,i,g),(_,fields) in states.items():
        if "Position" in fields:
            x,y=vector(fields["Position"])
            fields=dict(fields,x=x,y=y)
        result.append({"tick":tick,"actor":i,"generation":g,"type":orb,"fields":fields})
    return result,starts,deaths


def probe_flight(shot,frames,geometry,time):
    # Hold the observed poses and private launch point fixed while changing the clock.
    launch=shot["tick"]
    dx,dy=frames[launch]["aim"]
    norm=math.hypot(dx,dy)
    dx,dy=dx/norm,dy/norm
    previous=0.
    for t in range(launch+1,len(frames)):
        current=min(geometry["range"],(time(t)-time(launch))*geometry["speed"])
        x,y=shot["x"]+previous*dx,shot["y"]+previous*dy
        hits=[]
        for index,pos in enumerate(frames[t]["targets"]):
            if pos is None:continue
            px,py=pos[0]-x,pos[1]-y
            along=px*dx+py*dy
            radius=geometry["radii"][index]+geometry["radius"]
            disc=radius**2-px**2-py**2+along**2
            if disc<0:continue
            half=math.sqrt(disc)
            distance=max(0.,along-half)
            if along+half>=0 and distance<=current-previous+1e-8:hits.append((distance,index+1))
        if hits:return t,min(hits)[1]
        if current==geometry["range"]:return t,None
        previous=current
    return None,None


def compare(rec,cast,header,game,reader,room,state_reader=None):
    bolts=cast["bolts"]
    release=cast["tick"]
    stop=max(b["end"] for b in bolts)+36
    registry=game/"Battlerite/NetworkStructure.bin"
    owner=tuple(cast["owner"])
    targets=list(dict.fromkeys(tuple(b["terminalTarget"]) for b in bolts))
    ids=[owner,*targets]
    actors=trace(Path(header["file"]),registry,reader,list(range(release-25,stop+20,35)),
                 sorted({1,402645651,*header["championIds"]}),window_only=True,full_history_actors=set(ids),include_world_clock=True)
    if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:raise ValueError("Incomplete actor history")
    kinds={(r["actor"],r["generation"]):r["type"] for r in actors["samples"]}
    map_starts={}
    removals={}
    if state_reader:
        absent=set(targets)-kinds.keys()
        if absent:
            extra,map_starts,removals=orb_observations(Path(header["file"]),absent,stop,registry,state_reader,game,rec["map"])
            actors["samples"].extend(extra)
            kinds.update({(r["actor"],r["generation"]):r["type"] for r in extra})
    missing=[key for key in targets if key not in kinds]
    if missing:
        return {"recording":rec["recording"],"release":release,"unmodeledTargets":missing}
    events={}
    wire=str(stock_wire(registry,cast["ability"]))
    starts=[]
    for row in actors["samples"]:
        key=row["actor"],row["generation"]
        if key not in ids:continue
        t=row["tick"]
        f=row["fields"]
        if key==owner and release-50<=t<release and f.get("IsCasting")=="True" and f.get("CastingAbilityType")==wire:starts.append(t)
        events.setdefault((t,key),{}).update(f)
    first_pose={}
    for (t,key),values in events.items():
        if "x" in values and "y" in values:first_pose[key]=min(t,first_pose.get(key,t))
    first=min(starts)
    xy={}
    history={}
    frames=[]
    aim=vector(bolts[0]["samples"][0]["fields"]["Direction"])
    headings={b["tick"]:vector(b["samples"][0]["fields"]["Direction"]) for b in bolts}
    original_damage={}
    for t in range(stop+1):
        for key in ids:
            if key in removals and removals[key]<t:
                xy.pop(key,None)
                continue
            if key in map_starts and t==map_starts[key]["tick"]:
                xy[key]=map_starts[key]["mapObject"]["position"]
            record=events.get((t,key),{})
            if "x" in record and "y" in record:xy[key]=[float(record["x"]),float(record["y"])]
            if "Health" in record:
                prior=history.get(key)
                hp=float(record["Health"])
                if key in targets and prior:
                    original_damage[t,key]={"priorObservationTick":prior[0],"priorHealth":prior[1],"health":hp,"lossSincePriorObservation":prior[1]-hp}
                history[key]=(t,hp)
        if t<first:continue
        aim=headings.get(t,aim)
        frames.append({"tick":t-first,"caster":xy[owner],"aim":aim,"targets":[xy.get(key) for key in targets]})
    frames[0].update(wildfire=cast["ability"]==1359088453,targetTypes=[kinds[key] for key in targets])
    with tempfile.TemporaryDirectory() as tmp:
        scene=Path(tmp)/"original.json"
        scene.write_text(json.dumps(frames))
        raw=subprocess.check_output([str(room),str(game),"--original-fire-storm",str(scene)])
    private=[json.loads(line) for line in raw.splitlines()]
    launches=[e for e in private if e["kind"]=="bolt"]
    stops={e["launch"]:e for e in private if e["kind"]=="stop"}
    geometry=next(e for e in private if e["kind"]=="geometry")
    clock=actors["clockMillis"]
    comparisons=[]
    for observed,sim in zip(bolts,launches,strict=True):
        key=tuple(observed["terminalTarget"]);impact=stops[sim["tick"]]
        expected=vector(observed["samples"][0]["fields"]["StartPosition"])
        landed=targets[impact["target"]-1] if impact["target"] else None
        control=probe_flight(sim,frames,geometry,lambda t:t/30)
        if control!=(impact["tick"],impact["target"]):raise ValueError("Diagnostic differs from the private solver at 30 Hz")
        original_clock_tick,original_clock_target=probe_flight(sim,frames,geometry,lambda t:clock[first+t]/1000)
        actual_damage=next((p for p in private if p["kind"]=="impact" and p["tick"]==impact["tick"] and p["target"]==impact["target"]),None)
        comparisons.append({"originalLaunch":observed["tick"],"privateLaunchOnOriginalTimeline":first+sim["tick"],
                            "launchPositionError":math.dist(expected,[sim["x"],sim["y"]]),
                            "originalImpact":observed["end"],"privateImpactOnOriginalTimeline":first+impact["tick"],
                            "originalTarget":key,"privateTarget":landed,
                            "sameGeometryWithRecordedClock":{"impact":first+original_clock_tick if original_clock_tick is not None else None,
                                                             "target":targets[original_clock_target-1] if original_clock_target else None},
                            "firstReportedTargetPoseTick":first_pose.get(key),
                            "startingPoseSource":("replay" if key in first_pose and first_pose[key]<=observed["tick"]
                                                  else "map spawner" if key in map_starts and map_starts[key]["tick"]<=observed["tick"] else None),"originalHealth":original_damage.get((observed["end"],key)),
                            "privateDamage":actual_damage["damage"] if actual_damage else None})
    return {"recording":rec["recording"],"map":rec["map"],"version":rec["version"],"rites":cast["equippedBattlerites"],
            "ability":cast["ability"],"mapSpawnerStarts":[dict(v,actor=k) for k,v in map_starts.items()],"targetTypes":[kinds[key] for key in targets],"originalFirstObservedCast":first,"originalChannel":release,"privateChannelOnOriginalTimeline":first+next(e["tick"] for e in private if e["kind"]=="channel"),
            "originalChannelEnd":cast["end"],"privateChannelEndOnOriginalTimeline":first+next(e["tick"] for e in private if e["kind"]=="end"),
            "bolts":comparisons}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("reference","headers","game","actor_reader","room","output"):cli.add_argument(key,type=Path)
    cli.add_argument("--wildfire",action="store_true")
    cli.add_argument("--state-reader",type=Path,help="Read center orb position and health from the original object state table")
    a=cli.parse_args()
    headers={Path(h["file"]).name:h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    cases=[compare(r,c,headers[r["recording"]],a.game,a.actor_reader,a.room,a.state_reader)
           for r in json.loads(a.reference.read_bytes())["recordings"] for c in r["casts"]
           if c["ability"]==(1359088453 if a.wildfire else 5) and len(c["bolts"])==(4 if a.wildfire else 3) and all(b["terminalTarget"] for b in c["bolts"])]
    if not cases:raise ValueError("No complete base cast with observed targets")
    report={"scope":"First observed casting flag aligned to private M2. The private solver receives the latest observed caster and target poses each tick and the recorded headings at each launch. For a center orb with no transmitted position yet, the sole Rune spawner in the installed map supplies its starting point from the object spawn tick. Original removals end its availability after the removal tick. Travel is tested against those targets in open space. Original health changes can include other sources. Knockback motion, input latency, and arena geometry are outside this comparison.","cases":[c for c in cases if "bolts" in c],"unmodeled":[c for c in cases if "unmodeledTargets" in c]}
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    for c in report["cases"]:print(c["recording"],[(b["privateImpactOnOriginalTimeline"]-b["originalImpact"],b["privateTarget"]==b["originalTarget"]) for b in c["bolts"]])
