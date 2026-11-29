"""Extract original Heroic Charge reference cases with dated, observed vitals."""
import argparse
import json
from pathlib import Path

from cast_trace import trace
from leap_evidence import BAKKO


CASES=(("260506-133736.clientreplay",549,"empty loadout, no recorded victim"),
       ("251029-050819.clientreplay",798,"empty loadout, one carried dummy"),
       ("250728-060024.clientreplay",2066,"carried dummy and two nearby dummies"))


def observations(history,owner,start,end):
    before={}
    frames=[]
    for sample in history["samples"]:
        if [sample["actor"],sample["generation"]]!=owner or sample["tick"]>end:continue
        fields=sample["fields"]
        tick=sample["tick"]
        if tick<start:
            for key in ("Health","Energy","x","y"):
                if key in fields:before[key]={"atTick":tick,"value":float(fields[key])}
        else:
            values={k:fields[k] for k in ("IsCasting","CastingAbilityType","Health","Energy","x","y") if k in fields}
            if values:frames.append({"tick":tick,"fields":values})
    return {"actor":owner,"lastReportedBeforeWindow":before,"samples":frames}


def build(headers,index,game,reader):
    result=[]
    for filename,tick,description in CASES:
        recording=next(r for r in index if r["recording"]==filename)
        cast=next(c for c in recording["casts"] if c["release"]==tick)
        path=next(Path(h["file"]) for h in headers if Path(h["file"]).name==filename)
        registry=game/"Old"/str(recording["gameplayVersion"])/"NetworkStructure.bin"
        start,end=tick-27,cast["removedTick"]+6
        # Include all entries up to the chosen window to recover previous
        # observations even when the dummy only sends a changed health value.
        centers=[*range(18,end,50),end]
        history=trace(path,registry,reader,centers,[BAKKO,402645651],window_only=True)
        if history["unparsedWorldSnapshots"] or history["unparsedActorEntries"]:
            raise ValueError("Incomplete original cast in "+filename)
        targets=sorted({tuple(e["target"]) for e in cast["effects"]})
        actors=[observations(history,who,start,end) for who in [cast["owner"],*map(list,targets)]]
        if not all(a["samples"] for a in actors):raise ValueError("Missing actor in "+filename)
        result.append({"case":description,"gameplayVersion":recording["gameplayVersion"],"recording":filename,
            "map":recording["map"],"release":tick,"cast":cast,"actors":actors,
            "unparsedWorldSnapshots":history["unparsedWorldSnapshots"],"unparsedActorEntries":history["unparsedActorEntries"],
            "matchedAgainstRetail":False})
    return {"scope":"Original replay state only. Each previous value includes its last observation tick. A missing field is unknown. Cast-object release is the alignment point. These are reference cases for the private implementation.","cases":result}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","index","game","reader","output"):parser.add_argument(name,type=Path)
    args=parser.parse_args()
    result=build([json.loads(s) for s in args.headers.read_text("utf-8-sig").splitlines() if s],
                 json.loads(args.index.read_bytes()),args.game,args.reader)
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
