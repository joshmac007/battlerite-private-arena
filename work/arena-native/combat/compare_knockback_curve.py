"""Fit and score native KnockbackWallEffect motion using separate original recordings."""
import argparse
import json
import math
from collections import defaultdict
from pathlib import Path
from statistics import median

from replay_world import Coverage, snapshots

JADE, ROOK = 833520584, 1264792448


def summary(errors):
    ordered=sorted(errors)
    return {"samples":len(ordered), "median":median(ordered),
            "p90":ordered[math.ceil(.9*len(ordered))-1], "maximum":ordered[-1]}


def compare(corpus, headers):
    cases=corpus["cases"]
    paths={Path(h["file"]).name:Path(h["file"]) for h in headers if h.get("version")==corpus["gameplayVersion"]}
    recordings=defaultdict(list)
    for cast in cases:
        recordings[cast["recording"]].append(cast)
    for name,casts in recordings.items():
        path=paths[name]
        coverage=Coverage()
        clock={tick:ms for _,tick,ms,_,_ in snapshots(path.read_bytes(),coverage,path.parent.parent/"NetworkStructure.bin")}
        if coverage.failures:
            raise ValueError(f"Incomplete snapshot coverage in {name}: {coverage.failures}")
        for cast in casts:
            tick=cast["tick"]
            cast["elapsedMs"]=[clock[tick+i]-clock[tick] for i in range(len(cast["fractionOfEndpointByTick"]))]

    rook_files={c["recording"] for c in cases if c["ability"]==ROOK}
    fit_files=set(sorted(set(recordings)-rook_files)[::2])
    def points(cast):
        for ms,y in zip(cast["elapsedMs"],cast["fractionOfEndpointByTick"]):
            x=ms/(1000*cast["duration"])
            if y is not None and 0<x<=1:
                yield x,y
    tangents=[(y-3*x*x+2*x**3)/(x*(1-x)**2) for c in cases if c["recording"] in fit_files
              and c["ability"]==JADE for x,y in points(c) if .05<x<.5]
    fit=median(tangents)
    groups={}
    for label,ability in (("Jade - Junk Shot",JADE),("Rook - Smack",ROOK)):
        held=[c for c in cases if c["recording"] not in fit_files and c["ability"]==ability]
        errors,linear=[],[]
        for c in held:
            for x,y in points(c):
                errors.append(abs(y-(2.5*x*(1-x)**2+3*x*x-2*x**3)))
                linear.append(abs(y-x))
        missing=sum(y is None and 0<ms<=1000*c["duration"] for c in held
                    for ms,y in zip(c["elapsedMs"],c["fractionOfEndpointByTick"]))
        groups[label]={"casts":len(held),"missingInFlightPositions":missing,"recordings":sorted({c["recording"] for c in held}),
                       "curvedFractionError":summary(errors),"linearFractionError":summary(linear)}
    return {"gameplayVersion":corpus["gameplayVersion"], "status":corpus["nativeStatus"], "forceCurve":corpus["forceCurve"],
            "sampleSelection":corpus["scope"], "method":"Elapsed original world milliseconds, ending at the declared duration. Errors are absolute fractions of distance to the transmitted endpoint. Fit the start tangent using the median of training samples between 5% and 50% of the duration. End tangent fixed at zero. All Rook recordings reserved for evaluation.",
            "jadeTrainingRecordings":sorted(fit_files),"trainingCasts":sum(c["recording"] in fit_files for c in cases),
            "trainingSamplesForTangent":len(tangents),"fittedTangent":fit,"hostTangent":2.5,
            "heldOut":groups,"tracks":cases}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for name in ("corpus","headers","output"):cli.add_argument(name,type=Path)
    args=cli.parse_args()
    headers=[json.loads(line) for line in args.headers.read_text("utf-8-sig").splitlines() if line]
    result=compare(json.loads(args.corpus.read_bytes()),headers)
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    print(json.dumps({k:v for k,v in result.items() if k in ("fittedTangent","trainingCasts","heldOut")},indent=2))
