"""Measure Ashka's cast and channel states around every observed original Fire Storm."""
import argparse
from collections import Counter
import json
from pathlib import Path

from attributed_casts import entity
from fireball_cast_timing import ashka_actor_fields
from replay_world import stock_types


def measure(record,header,registry,reader):
    types=stock_types(registry)
    casts=record["casts"]
    wanted={(i,*c["owner"]) for c in casts for i in range(c["tick"]-65,(c["end"] or c["tick"]+45)+31)}
    states=ashka_actor_fields(Path(header["file"]),wanted,registry,reader)
    cases=[]
    for c in casts:
        release=c["tick"]
        end=c["end"]
        owner=tuple(c["owner"])
        channel=tuple(c["entity"])
        source=str(types.index(c["ability"]))
        observations=[(t,*states[t,*owner]) for t in range(release-65,(end or release+45)+31) if (t,*owner) in states]
        flags=[t for t,_,f in observations if t<release and f.get("IsCasting")=="True" and f.get("CastingAbilityType")==source]
        clears=[t for t,_,f in observations if t<release and f.get("IsCasting")=="False"]
        first=min((t for t in flags if not clears or t>clears[-1]),default=None)
        post=next((t for t,_,f in observations if t>=release and f.get("IsPostCasting")=="True"),None)
        post_end=next((t for t,_,f in observations if post is not None and t>post and f.get("IsPostCasting")=="False"),None)
        bound=next((t for t,_,f in observations if t>=release and entity(f.get("ChannelObject"))==channel),None)
        cleared=next((t for t,_,f in observations if bound is not None and t>bound and entity(f.get("ChannelObject"))==(0,0)),None)
        recovery=next(((t,types[int(f["CastingAbilityType"])]) for t,_,f in observations if end is not None and t>=end and
                       f.get("CastingAbilityIsCasting")=="True" and int(f.get("CastingAbilityType",0))>0),None)
        samples=[{"tick":t,"millis":ms,"progress":float(f["ChannelPercent"])} for t,ms,f in observations
                 if release<=t<=(end or release+45) and "ChannelPercent" in f]
        end_fields=next((f for t,_,f in observations if t==end),{})
        control_fields=("IsInterrupted","IsMovementControlled","IsMovementImpaired","IsRotationImpaired",
                        "IsTravelling","CastingAbilityIsCasting","CastingAbilityType","ChannelObject","ChannelPercent")
        cases.append({"release":release,"end":end,"owner":owner,"channel":channel,"ability":c["ability"],"rites":c["equippedBattlerites"],
                      "firstObservedCast":first,"windupTicks":None if first is None else release-first,
                      "firstObservedPostCast":post,"postCastClear":post_end,"channelObservedOnActor":bound,"channelClearOnActor":cleared,
                      "projectileOffsets":[b["tick"]-release for b in c["bolts"]],"removal":c.get("removal"),
                      "nextObservedCastWithin30Ticks":recovery,"channelProgress":samples,
                      "actorChangesAtRemoval":{k:end_fields[k] for k in control_fields if k in end_fields}})
    return {"recording":record["recording"],"map":record["map"],"version":record["version"],"cases":cases}


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("headers","source","registry","reader","output"):p.add_argument(k,type=Path)
    a=p.parse_args()
    h={Path(v["file"]).name:v for v in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    records=[measure(r,h[r["recording"]],a.registry,a.reader) for r in json.loads(a.source.read_bytes())["recordings"]]
    report={"scope":"Explicit actor cast flags, post-cast state, channel entity and progress from the gameplay version indicated on each recording. A later observed cast bounds recovery. The cause of a shortened channel may be unknown.","recordings":records}
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(Counter((c["ability"],c["windupTicks"]) for r in records for c in r["cases"]))
