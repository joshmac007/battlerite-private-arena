"""Measure original Fire Storm knockback using the target's position and the transmitted endpoint."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
from statistics import median

from cast_trace import trace
from compare_fireball import vector


def tracks(header,record,registry,reader):
    pushes=[{**e,"rites":c["equippedBattlerites"]} for c in record["casts"] for b in c["bolts"] for e in b["effectsAtRemoval"] if e["type"]==39]
    return motion_rows(header,record["recording"],pushes,registry,reader)


def motion_rows(header,recording,pushes,registry,reader):
    if not pushes:return []
    types=set(header["championIds"])|{402645651}
    actors=trace(Path(header["file"]),registry,reader,[p["tick"] for p in pushes],sorted(types))
    if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:raise ValueError("Incomplete actor observations")
    poses={}
    for s in actors["samples"]:
        f=s["fields"]
        if "x" in f and "y" in f:
            poses[s["tick"],s["actor"],s["generation"]]=([float(f["x"]),float(f["y"])],s["worldMillis"])
    rows=[]
    for p in pushes:
        t=p["tick"]
        actor=tuple(p["target"])
        f=p["samples"][0]["fields"]
        endpoint=vector(f["TargetPosition"])
        start=next((i for i in range(t,t-19,-1) if (i,*actor) in poses),None)
        row={"ability":p["ability"],"owner":p["owner"],"rites":p["rites"],"recording":recording,"map":header["map"],
             "impact":t,"end":p["end"],"target":actor,"endpoint":endpoint,"startObservation":start,"samples":[]}
        row["duration"]=float(f["Duration"])
        rows.append(row)
        if start is None or p["end"] is None:continue
        origin=poses[start,*actor][0]
        row["origin"]=origin
        dx,dy=endpoint[0]-origin[0],endpoint[1]-origin[1]
        length=math.hypot(dx,dy)
        row["distanceToEndpoint"]=length
        if length<.01:continue
        duration=row["duration"]
        for tick in range(t+1,p["end"]+2):
            observation=poses.get((tick,*actor))
            if observation is None:continue
            xy,ms=observation
            x,y=xy[0]-origin[0],xy[1]-origin[1]
            elapsed=(ms-p["millis"])/1000
            row["samples"].append({"age":tick-t,"elapsed":elapsed,"durationFraction":min(1,elapsed/duration),
                "position":xy,"along":(x*dx+y*dy)/(length*length),"offAxis":abs(x*dy-y*dx)/length})
    return rows


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","reference","registry","reader","output"):cli.add_argument(key,type=Path)
    a=cli.parse_args()
    hs={Path(h["file"]).name:h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    all_tracks=[row for r in json.loads(a.reference.read_bytes())["recordings"] for row in tracks(hs[r["recording"]],r,a.registry,a.reader)]
    by_age={}
    selected=[r for r in all_tracks if r["startObservation"]==r["impact"] and .97<=r.get("distanceToEndpoint",0)<=1.03
              and all(s["offAxis"]<.05 for s in r["samples"]) and any(s["age"]>=3 and abs(s["along"]-1)<.1 for s in r["samples"])]
    for age in range(1,5):
        points=[s for r in selected for s in r["samples"] if s["age"]==age]
        t=min(1,age/(30*.11))
        curve=t*(2.5+t*(-2+.5*t))
        if points:by_age[age]={"n":len(points),"medianAlong":median(s["along"] for s in points),
                               "medianDurationFraction":median(s["durationFraction"] for s in points),
                               "previousLinearFraction":min(1,age/4),"privateCurvedFraction":curve,
                               "medianErrorBefore":median(abs(s["along"]-min(1,age/4)) for s in points),
                               "medianErrorAfter":median(abs(s["along"]-curve) for s in points)}
    report={"scope":"Original v410 trajectories begin at the last transmitted target pose on or before impact. Summary requires a pose on the impact tick, a one-unit endpoint within 0.03, at most 0.05 units off axis, and a late pose within 10% of the endpoint. The previous linear and revised Hermite motions are evaluated at the private clock's 30 Hz. Other tracks remain available below.","tracks":all_tracks,
            "samplesByAge":by_age,"selected":len(selected),"selectedByAbility":dict(Counter(r["ability"] for r in selected))}
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(len(all_tracks),"observed pushes;",len(selected),"qualify for the motion comparison",by_age)
