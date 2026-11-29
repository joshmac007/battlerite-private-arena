"""Drive the private room from original Searing Flight poses and aim endpoints."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
import statistics
import subprocess
import tempfile

from compare_fireball import vector


def compare(original,room,game):
    fixtures=[]
    cases=[]
    skipped=[]
    for record in original["recordings"]:
        for c in record["cases"]:
            if c["ability"]!=47:continue
            base={"recording":record["recording"],"release":c["release"],"owner":c["owner"],"rites":c["rites"]}
            poses={s["age"]:s["fields"]["position"] for s in c["actor"] if "position" in s["fields"]}
            changes=[s for s in c["stateChanges"] if "TargetPosition" in s["fields"]]
            if 0 not in poses or c["end"] is None or not changes:
                skipped.append(base);continue
            origin=poses[0]
            first=vector(c["initialState"]["TargetPosition"])
            final=vector(changes[-1]["fields"]["TargetPosition"])
            fixtures.append({"Map":record["map"],"Origin":origin,"InitialAim":first,"LockedAim":final,
                             "Victim":[origin[0]-15,origin[1]],"FireWard":1357081579 in c["rites"]})
            cases.append((base,c,poses,changes[-1]["tick"]-c["release"]))
    with tempfile.TemporaryDirectory() as tmp:
        path=Path(tmp)/"aim.json"
        path.write_text(json.dumps(fixtures),encoding="utf8")
        raw=subprocess.check_output([str(room),str(game),"--original-searing-flight",str(path)])
    rows=[]
    for (base,c,poses,lock),line in zip(cases,raw.splitlines(),strict=True):
        sim=json.loads(line)
        duration=c["end"]-c["release"]
        distances=[{"age":t,"error":math.dist(p,sim["poses"][t])} for t,p in sorted(poses.items()) if 0<=t<=min(duration,sim["landAge"])]
        clock={s["age"]:s["millis"] for s in c["actor"]}
        clock_errors=[]
        if 0 in clock:
            for age,observed in sorted(poses.items()):
                if age<0 or age>duration:continue
                elapsed=(clock[age]-clock[0])/1000
                fraction=max(0,min(1,(elapsed-sim["waitSeconds"])/sim["flightSeconds"]))
                predicted=[x+(y-x)*fraction for x,y in zip(poses[0],sim["poses"][-1])]
                clock_errors.append(math.dist(observed,predicted))
        retail_duration=float(c["initialState"]["Duration"])
        for change in c["stateChanges"]:
            if "Duration" in change["fields"]:
                retail_duration=float(change["fields"]["Duration"])
        rows.append({**base,"originalLockAge":lock,"privateLockAge":sim["lockAge"],"originalLandingAge":duration,
                     "retailDurationHundredths":round(retail_duration*100),"privateDurationHundredths":sim["durationHundredths"],
                     "privateWardStartAge":sim["wardStartAge"],"privateLandingShield":sim["landingShield"],
                     "privateLandingAge":sim["landAge"],"finalPositionError":math.dist(poses[duration],sim["poses"][-1]) if duration in poses else None,
                     "originalLandingElapsedMillis":clock[duration]-clock[0] if duration in clock and 0 in clock else None,
                     "firstPositionErrorAbove0.1":next((x for x in distances if x["error"]>.1),None),"positionErrors":distances,
                     "maxPositionErrorUsingOriginalClock":max(clock_errors,default=None)})
    ends=[r["finalPositionError"] for r in rows if r["finalPositionError"] is not None]
    counts=Counter(r["privateLandingAge"]-r["originalLandingAge"] for r in rows)
    return {"scope":"v410. The original release pose and transmitted initial and locked endpoints drive private Arena inputs. The simulated caster equips Fire Ward when recorded. Other recorded battlerites, original mouse input, intervening actors and landing damage are outside this trajectory comparison. Endpoints in the recording have two decimal places.",
            "clockDiagnostic":"For each transmitted original pose, interpolate between the private start and endpoint using the private wait and flight durations, sampled on the original world clock.",
            "summary":{"compared":len(rows),"skipped":len(skipped),"landingTickErrors":dict(counts),
                       "exactTravelDurations":sum(r["retailDurationHundredths"]==r["privateDurationHundredths"] for r in rows),
                       "comparableFinalPositions":len(ends),"finalWithin0.08":sum(e<=.08 for e in ends),
                       "medianFinalPositionError":statistics.median(ends) if ends else None},"cases":rows,"skipped":skipped}

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("original","room","game","output"):p.add_argument(name,type=Path)
    a=p.parse_args()
    result=compare(json.loads(a.original.read_bytes()),a.room,a.game)
    a.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
    print(result["summary"])
