"""Run both private Fireball casts at measured caster and dummy poses in original Training."""
import argparse
import json
import math
from pathlib import Path
import re
import subprocess
import tempfile


def vector(encoded):
    match=re.fullmatch(r"\{X:([-+\d.eE]+) Y:([-+\d.eE]+)\}",encoded)
    return [float(value) for value in match.groups()]


def compare(record,room,game):
    cases=[]
    for cast in record["casts"]:
        if not cast.get("targetPoseAtLaunch") or "x" not in cast["ownerAtRelease"]:
            continue
        cases.append({"tick":cast["tick"],"ability":cast["ability"],"direction":vector(cast["launchState"]["Direction"]),
                      "caster":[cast["ownerAtRelease"][k] for k in ("x","y")],
                      "dummy":[cast["targetPoseAtLaunch"][k] for k in ("x","y")]})
    by_tick={row["tick"]:row for row in record["casts"]}
    with tempfile.TemporaryDirectory() as temp:
        path=Path(temp)/"cases.json"
        path.write_text(json.dumps(cases))
        data=subprocess.check_output([str(room),str(game),"--original-fireball",str(path)])
    for case,line in zip(cases,data.splitlines(),strict=True):
        result=json.loads(line)
        original=by_tick[case["tick"]]
        assert result["ability"]==case["ability"] and result["tick"]==case["tick"]
        case["originalStart"]=vector(original["launchState"]["StartPosition"])
        case["launchPositionError"]=math.dist(result["launch"],case["originalStart"])
        case["originalFlightTicks"]=original["end"]-original["tick"]
        case["privateFlightTicks"]=result["impact"]-result["release"] if result["impact"]>=0 else None
        case["privateContactSeconds"]=result["contactSeconds"] if result["impact"]>=0 else None
        clock=original["flightClockMillis"]
        if None not in clock and result["impact"]>=0:
            case["firstOriginalTickAtOrAfterComputedContact"]=next((i for i,ms in enumerate(clock)
                        if ms-clock[0]>=1000*result["contactSeconds"]),None)
            case["originalRemovalSeconds"]=(clock[-1]-clock[0])/1000
        case["privateWindupTicks"]=result["release"]-result["start"]
        case["originalDamage"]=original["lastReportedPriorTargetHealth"]["health"]-original["targetHealthReportedAtRemoval"]
        case["privateDamage"]=result["damage"]
        case["privateEnergyGain"]=result["gain"]
    return {"recording":record["recording"],"map":record["map"],"gameplayVersion":record["gameplayVersion"],"cases":cases}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for name in ("encounters","room","game","output"):cli.add_argument(name,type=Path)
    args=cli.parse_args()
    records=[compare(r,args.room,args.game) for r in json.loads(args.encounters.read_bytes())["recordings"] if r["matchType"]=="TRAINING"]
    cases=[c for r in records for c in r["cases"]]
    if not cases:raise ValueError("No eligible original dummy encounters")
    report={"scope":"Each case reconstructs one Fireball using measured release transforms and the last observed target pose. The attack runs at the private simulation clock of 30 Hz. Recorded directional components have two decimal places. Additional actors, terrain and unrelated damage are outside the fixture.",
            "casts":len(cases),"sameDamage":sum(c["privateDamage"]==c["originalDamage"] for c in cases),
            "sameImpactTick":sum(c["privateFlightTicks"]==c["originalFlightTicks"] for c in cases),
            "sameImpactAtOriginalClock":sum(c.get("firstOriginalTickAtOrAfterComputedContact")==c["originalFlightTicks"] for c in cases),
            "maxLaunchPositionError":max(c["launchPositionError"] for c in cases),"recordings":records}
    args.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print({k:v for k,v in report.items() if k not in ("recordings","scope")})
