"""Compare release-aligned Ashka movement from private and original match poses."""
import argparse
from collections import defaultdict
import json
import math
from pathlib import Path
from statistics import mean, median


def reference_intervals(original, ability):
    speeds=defaultdict(list)
    for recording in original["recordings"]:
        for cast in recording["cases"]:
            if cast["ability"]!=ability:
                continue
            previous=None
            direction=None
            unchanged=0
            for sample in cast["samples"]:
                age=sample["age"]
                fields=sample["observations"]
                current=fields.get("InputDirection",direction)
                unchanged=unchanged+1 if current==direction else 0
                direction=current
                pos=fields.get("position")
                ms=sample["millis"]
                if (pos is not None and previous and age==previous[0]+1 and ms>previous[1]
                        and direction not in (None,"{X:0 Y:0}") and unchanged>=3
                        and cast["end"] is not None and age<cast["end"]-cast["release"]):
                    speeds[age].append(math.dist(pos,previous[2])*1000/(ms-previous[1]))
                previous=(age,ms,pos) if pos is not None else None
    return speeds


def comparison(original, report):
    cast=report["clients"][0]["combat"]
    references=reference_intervals(original,cast["ability"])
    private={r["age"]:r["speed"] for r in cast["motion"]["transition"]}
    for phase in ("windup","channel"):
        field=cast["motion"][phase]
        private.update({tick-cast["release"]:speed for tick,speed in
                        zip(range(field["first"],field["last"]+1),field["speeds"],strict=True)})
    rows=[]
    for age,private_speed in sorted(private.items()):
        values=references[age]
        if values:
            speed=median(values)
            rows.append({"ticksFromRelease":age,"originalIntervals":len(values),"originalMedianSpeed":speed,
                         "privateSpeed":private_speed,"privateMinusOriginalMedian":private_speed-speed})
    phases={}
    for name,first,last in (("lateWindup",-18,0),("releaseTransition",1,6),("steadyChannel",7,cast["channelEnd"]-cast["release"]-2)):
        selected=[r for r in rows if first<=r["ticksFromRelease"]<=last]
        if selected:
            phases[name]={"comparedTicks":len(selected),"meanAbsoluteSpeedDifference":mean(abs(r["privateMinusOriginalMedian"]) for r in selected)}
    return {"ability":cast["ability"],"originalVersions":sorted({r["gameplayVersion"] for r in original["recordings"]}),
            "privateVersion":report["gameplayVersion"],"match":report["match"],"zipSha256":report["zipSha256"],
            "phases":phases,"rows":rows}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("original",type=Path)
    cli.add_argument("output",type=Path)
    cli.add_argument("private",nargs="+",type=Path)
    cli.add_argument("--baseline",nargs="+",type=Path,help="Prior native-client runs for the same loadouts.")
    args=cli.parse_args()
    original=json.loads(args.original.read_bytes())
    comparisons=[comparison(original,json.loads(path.read_bytes())) for path in args.private]
    result={"scope":"Speeds in map units per second. Original intervals require consecutive poses, a positive world clock step and unchanged nonzero reported input for at least three updates. Private speeds use the 30 Hz host clock. Each original median pools encounters at the same channel age. The players, map positions and movement inputs differ across encounters.",
            "comparisons":comparisons}
    if args.baseline:
        older=[comparison(original,json.loads(path.read_bytes())) for path in args.baseline]
        by_ability={c["ability"]:c for c in older}
        if len(by_ability)!=len(older) or set(by_ability)!={c["ability"] for c in comparisons}:
            raise ValueError("Expected one prior match for each compared loadout")
        result["priorMatches"]=[{k:v for k,v in c.items() if k!="rows"} for c in older]
    args.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
