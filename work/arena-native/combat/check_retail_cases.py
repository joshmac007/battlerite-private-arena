"""Replay saved retail encounters and locate the first measurable private discrepancy."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
import subprocess
import tempfile

from compare_charge import compare


def discrepancy(events, tick, actor, field, original, private):
    if original is not None and private is not None and original != private:
        events.append({"fromRelease":tick,"actor":actor,"field":field,"original":original,"private":private})


def summarize(events, positions):
    events.sort(key=lambda r:(r["fromRelease"],str(r["actor"]),r["field"]))
    return {"firstDivergence":next(iter(events),None),"sampledDivergences":len(events),
            "maxSampledPositionDifference":max(positions,default=None)}


def from_cast_start(case,private,tolerance):
    first=case["originalFirstObservedCastFlag"]
    if first is None:return None
    press=case["privatePress"]
    release=case["originalRelease"]-first
    frames={f["tick"]-press:f for f in private}
    private_release=next(f["release"]-press for f in private if f["release"]>0)
    differences=[]
    if release!=private_release:
        age=min(release,private_release)
        differences.append({"fromObservedCastStart":age,"actor":"caster","field":"released",
                            "original":age>=release,"private":age>=private_release})
    for sample in case["samples"]:
        t=sample["original"]["tick"]-first
        if t<0 or t not in frames:continue
        frame=frames[t]
        def compare(actor,field,expected,actual):
            if expected!=actual:
                differences.append({"fromObservedCastStart":t,"actor":actor,"field":field,
                                    "original":expected,"private":actual})
        for actor in ("caster","target"):
            before,after=sample["original"][actor],frame[actor]
            if before is not None and after is not None and math.dist(before,after)>tolerance:
                compare(actor,"position",before,after)
        for key,field in (("originalCarry","carried"),("originalStun","stunned")):
            status=case[key]
            if status and status["removedTick"] is None and first+t>status["tick"]:continue
            active=bool(status and status["tick"]<=first+t and
                        (status["removedTick"] is None or first+t<status["removedTick"]))
            if frame["target"] is not None:compare("target",field,active,frame[field])
    return {"originalObservedFlagToRelease":release,"privatePressToRelease":private_release,
            "firstDivergence":min(differences,key=lambda e:(e["fromObservedCastStart"],e["actor"],e["field"]),default=None)}


def dash(case,room,game,tolerance):
    with tempfile.TemporaryDirectory() as temp:
        scenario=Path(temp)/"case.json"
        scenario.write_text(json.dumps(case["scenario"]))
        data=subprocess.check_output([str(room),str(game),"--original-dash",str(scenario)])
    private=[json.loads(line) for line in data.splitlines()]
    release=next(f["release"] for f in private if f["release"]>0)
    frames={f["tick"]-release:f for f in private}
    original_release=case["originalRelease"]
    differences,distances=[],[]
    last_positions={}
    for row in case["samples"]:
        age=row["fromRelease"]
        if age<0 or age not in frames:continue
        source=row["original"]
        actual=frames[age]
        for actor in ("caster","target"):
            if source[actor] is None or actual[actor] is None:continue
            distance=math.dist(source[actor],actual[actor])
            distances.append(distance)
            last_positions[actor]={"fromRelease":age,"original":source[actor],"private":actual[actor],"error":distance}
            if distance>tolerance:discrepancy(differences,age,actor,"position",source[actor],actual[actor])
        for field,active in (("originalCarry","carried"),("originalStun","stunned")):
            status=case[field]
            if status and status["removedTick"] is None and original_release+age>status["tick"]:continue
            expected=bool(status and status["tick"]<=original_release+age and
                          (status["removedTick"] is None or original_release+age<status["removedTick"]))
            discrepancy(differences,age,"target",active,expected,actual[active])
    unlock={}
    for actor in ("caster","target"):
        key=actor+"CanCast"
        unlock[actor]=next((now["tick"]-release for before,now in zip(private,private[1:])
                            if before[key] is False and now[key] is True),None)
    return {"ability":"Shield Dash","recording":case["originalRecording"],"release":original_release,
            "case":case["case"],"scenario":case["scenario"],"originalRites":case["originalEquippedBattlerites"],
            "originalFirstObservedCastFlag":case["originalFirstObservedCastFlag"],"privateWindupTicks":release-case["privatePress"],
            "originalFirstObservedMotionAfterRelease":case["originalFirstObservedMotionAfterRelease"],
            "lastComparablePositions":last_positions,"privateFirstTickFreeOfDashLockFromRelease":unlock,
            "originalFirstActionableTick":case["originalFirstActionableTick"],
            "originalCouldActByTick":{"caster":case["originalCasterCouldActByTick"],"target":case["originalTargetCouldActByTick"]},
            "originalAttributableDamage":case["originalDamageAttributableToThisAbility"],
            "originalHealthObservationAtWallStun":case["originalTargetHealthAtWallStun"],
            "privateCumulativeDamage":private[-1]["damage"],
            "alignedAtFirstObservedCast":from_cast_start(case,private,tolerance),**summarize(differences,distances)}


def charge(case,room,game,closed,tolerance):
    c=compare(case,room,game,closed)
    differences,distances=[],[]
    for row in c["samples"]:
        t,actor=row["fromRelease"],row["actor"]
        if "positionDistance" in row:
            distances.append(row["positionDistance"])
            if row["positionDistance"]>tolerance:
                discrepancy(differences,t,actor,"position",[float(row["original"][k]) for k in ("x","y")],
                            [row["private"][k] for k in ("x","y")])
        if "healthDelta" in row:discrepancy(differences,t,actor,"health",float(row["original"]["Health"]),row["private"]["hp"])
        if row.get("energyDelta"):
            energy=float(row["original"]["Energy"])
            discrepancy(differences,t,actor,"energy",energy,energy+row["energyDelta"])
    original,private=(Counter((e["age"],e["seat"],e["object"]) for e in c[key])
                      for key in ("originalEffects","privateEffects"))
    for age,seat,kind in original.keys() | private.keys():
        key=(age,seat,kind)
        discrepancy(differences,age,c["actorsBySeat"][seat],"effect count "+str(kind),original[key],private[key])
    return {"ability":"Heroic Charge","recording":c["recording"],"release":c["release"],"case":c["case"],
            "scenario":c["fixture"],"originalRites":c["equippedInOriginal"],"originalFirstObservedCastFlag":c["firstOriginalCastFlag"],
            "privateWindupTicks":c["privateWindupTicks"],"originalFirstActionableTick":None,**summarize(differences,distances)}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for field in ("room","game","directory"):parser.add_argument(field,type=Path)
    parser.add_argument("--position-tolerance",type=float,default=.05)
    args=parser.parse_args()
    def read(name):return json.loads((args.directory/name).read_bytes())
    checks=[]
    for filename in ("Bakko Shield Dash - empty loadout open travel.json","Bakko Dizzying Dash - original cast comparisons.json",
                     "Bakko Shield Dash - no battlerite wall test.json"):
        report=read(filename)
        for c in [*report["cases"],*report.get("casesWithSpawnBlockers",[])]:
            checks.append(dash(c,args.room,args.game,args.position_tolerance))
    for c in read("Bakko Heroic Charge - three original cases.json")["cases"]:
        for closed in (False,True):checks.append(charge(c,args.room,args.game,closed,args.position_tolerance))
    result={"originalGameplayVersion":409,"privateDefinitionsVersion":409,"positionDiagnosticThreshold":args.position_tolerance,
            "originalGateState":None,"scope":"Current private combat code using archived definitions. Release-aligned position comparisons use reported samples only. Effect and health comparisons use exact values. No first divergence means the observed fields passed these diagnostics. Recovery inputs and presentation need separate native evidence.",
            "castAlignmentScope":"Shield Dash also aligns the first observed original casting flag to the private input. The fixture starts at the observed release pose, so motion during the original windup can give an immediate position difference. Release timing can include delay before the original flag was transmitted. Damage attribution is recorded only when the source is established.",
            "checks":checks}
    (args.directory/"Bakko - retail encounter diagnostics.json").write_text(json.dumps(result,indent=2)+"\n","utf-8")
    for r in checks:
        print(r["ability"],r["release"],r["case"],r["firstDivergence"] or "no sampled divergence")
