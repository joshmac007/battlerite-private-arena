"""Extract Root Network transport and impact from original v410 snapshots."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from thorn_burrow import FLYING, THORN
from trick_shot_impacts import actor_states

ABILITY, SELF, ALLY = 97621559, 1599299060, 801468163


def encounters(header, registry, readers):
    path=Path(header["file"])
    objects,cov=object_histories(path,registry,readers/"EntangleReadObjects.exe",{SELF,ALLY,FLYING},all_fields=True)
    wire=stock_wire(registry,ABILITY)
    casts=[o for o in objects if o["type"]==SELF and int(o["samples"][0]["fields"]["AbilityType"])==wire]
    if not casts:return []
    champions=[*header["championIds"],402645651]  # Arena dummy in the team spawn room.
    hist=trace(path,registry,readers/"GraspCastTrace.exe",[],champions,full_history_types=champions)
    actors={};times={}
    for r in hist["samples"]:
        actors[(r["actor"],r["generation"])]=r["type"]
        times[r["tick"]]=r["worldMillis"]
        for k in ("IsUnHitable","IsImmaterial","IsTravelling","IsMovementImpaired"):
            if k in r["fields"]:r["fields"][k]=int(r["fields"][k]=="True")
    state=actor_states(hist,("x","y","Energy","Health","Team","IsUnHitable","IsImmaterial","IsTravelling","IsMovementImpaired"))
    cases=[]
    for cast in casts:
        start,end=cast["tick"],cast["end"]
        fields=cast["samples"][0]["fields"]
        caster=entity(fields["Target"])
        assert actors[caster]==THORN and entity(fields["Owner"])==caster
        events=[o for o in objects if start<=o["tick"]<=end and o["samples"] and
                int(o["samples"][0]["fields"].get("AbilityType",0))==wire and
                entity(o["samples"][0]["fields"].get("Owner"))==caster]
        lifts=[o for o in events if o["type"]==FLYING]
        impact=next(t for t in range(start,end+1) if state(caster,t).get("IsUnHitable")==0)
        victims=[]
        for o in lifts:
            target=entity(o["samples"][0]["fields"]["Target"])
            victims.append(dict(champion=actors[target],tick=o["tick"],end=o["end"],before=state(target,impact-1),after=state(target,impact)))
        cases.append(dict(recording=path.name,map=header["map"],version=header["version"],matchType=header.get("matchType"),decodedSnapshots=cov.decoded,
                          start=start,end=end,impact=impact,endpoint=vector(fields["TargetPosition"]),direction=vector(fields["Direction"]),
                          travel=float(fields["Duration"]),owner=caster,victims=victims,
                          allies=[dict(entity=o["entity"],target=entity(a["Target"]),start=o["tick"],end=o["end"],
                                       duration=float(a["Duration"]),direction=vector(a["Direction"]),endpoint=vector(a["TargetPosition"]),
                                       origin=state(entity(a["Target"]),start)) for o in events if o["type"]==ALLY
                                  for a in [o["samples"][0]["fields"]]],
                          samples=[dict(tick=t,ms=times[t],**state(caster,t)) for t in range(start-1,end+1)]))
    return cases


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","registry","readers","output"):parser.add_argument(key,type=Path)
    parser.add_argument("--version",type=int,default=410)
    a=parser.parse_args()
    result=[]
    for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()):
        if h.get("version")==a.version and THORN in h.get("championIds",[]):result.extend(encounters(h,a.registry,a.readers))
    if not result:raise ValueError("No original Root Network casts")
    a.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
