"""Align two replay traces at the first observed cast flag and at release."""
import argparse
import json
import math
from pathlib import Path


def describe(trace, release, caster, ability_wire, target=None):
    def actor_frames(actor):
        if actor is None:
            return {}
        return {r["tick"]: r for r in trace["samples"]
                if [r["actor"], r["generation"]] == list(actor) and release-18 <= r["tick"] <= release+30}

    actors = actor_frames(caster)
    targets = actor_frames(target)
    def position(row):
        f = row.get("fields", {})
        if "x" in f and "y" in f:
            return [float(f["x"]), float(f["y"])]

    origin = position(actors.get(release, {}))
    target_origin = position(targets.get(release, {}))
    cast_ticks = [t for t, r in sorted(actors.items()) if t <= release and
                  r["fields"].get("CastingAbilityType") == str(ability_wire) and
                  r["fields"].get("IsCasting") == "True"]
    start = None
    if cast_ticks:
        # An earlier press of the same slot may have been interrupted in the
        # search window. Separate the casts only on explicit state evidence.
        boundary=max((t for t,r in actors.items() if t<cast_ticks[-1] and
                      (r["fields"].get("IsCasting")=="False" or
                       r["fields"].get("CastingAbilityType") not in (None,str(ability_wire)))),default=release-19)
        start=next(t for t in cast_ticks if t>boundary)
    rows = []
    for t in range(start if start is not None else release, release + 31):
        a = actors.get(t, {})
        b = targets.get(t, {})
        point = position(a)
        target_point = position(b)
        rows.append({"tick":t, "fromCastFlag":t-start if start is not None else None,
                     "fromRelease":t-release, "worldMillis":a.get("worldMillis", b.get("worldMillis")),
                     "caster":point, "target":target_point,
                     "casterTravel":math.dist(origin,point) if origin is not None and point is not None else None,
                     "targetTravel":math.dist(target_origin,target_point) if target_origin is not None and target_point is not None else None,
                     "targetHealthSample":b.get("fields",{}).get("Health")})
    return {"recording":trace["recording"], "caster":caster, "target":target, "release":release,
            "firstObservedCastFlag":start, "firstActionableCasterTick":None, "firstActionableTargetTick":None,
            "firstObservedMotionAfterRelease":{
                actor:next((r["tick"] for r in rows if r["tick"]>release and
                            r[actor+"Travel"] is not None and r[actor+"Travel"]>.01),None)
                for actor in ("caster","target")},
            "samples":rows}


def compare(left,right):
    output={}
    for key in ("fromCastFlag","fromRelease"):
        a={r[key]:r for r in left["samples"] if r[key] is not None}
        b={r[key]:r for r in right["samples"] if r[key] is not None}
        errors=[]
        for tick in sorted(a.keys() & b.keys()):
            left_row,right_row=a[tick],b[tick]
            row={"tick":tick}
            for actor,travel_key in (("caster","absoluteTravelDifference"),("target","absoluteTargetTravelDifference")):
                x,y=left_row[actor+"Travel"],right_row[actor+"Travel"]
                row[travel_key]=abs(x-y) if None not in (x,y) else None
                first,last=left_row[actor],right_row[actor]
                row[actor+"WorldPositionDifference"]=math.dist(first,last) if first is not None and last is not None else None
            errors.append(row)
        output[key]=errors
    return output


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for side in ("retail","private"):
        parser.add_argument("--"+side, type=Path, required=True)
        parser.add_argument("--"+side+"-release", type=int, required=True)
        parser.add_argument("--"+side+"-caster", type=int, nargs=2, required=True, metavar=("ID","GEN"))
        parser.add_argument("--"+side+"-target", type=int, nargs=2, metavar=("ID","GEN"))
        parser.add_argument("--"+side+"-wire", type=int, required=True)
    args=vars(parser.parse_args())
    def read(side):
        return describe(json.loads(args[side].read_bytes()),args[side+"_release"],args[side+"_caster"],
                        args[side+"_wire"],args[side+"_target"])
    a,b=read("retail"),read("private")
    print(json.dumps({"retail":a,"private":b,"comparison":compare(a,b)},indent=2))
