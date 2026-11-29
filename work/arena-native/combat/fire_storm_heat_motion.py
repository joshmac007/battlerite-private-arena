"""Measure Ashka's mobility during Heat channels in archived Arena recordings."""
import argparse
from collections import defaultdict
import json
import math
from pathlib import Path
from statistics import median

from cast_trace import trace
from fireball_cast_timing import ashka_actor_fields
from replay_world import Coverage, resolved_snapshots, stock_types


CHANNELS={5:30,1359088453:1653942488,1755790702:340051398,1373406035:1913660326}
HEAT={1755790702,1373406035}
FIELDS=("IsCasting","CastingAbilityType","CastingAbilityCastTime","MovementSpeed","InputDirection",
        "IsMovementControlled","IsMovementImpaired","IsInterrupted","IsTravelling","ChannelObject","ChannelPercent")


def report(header,record,registry,reader,actor_reader):
    rows=[e for e in record["releases"] if e["ability"] in HEAT]
    if not rows:return None
    path=Path(header["file"])
    types=stock_types(registry)
    wanted={(e["tick"],*e["entity"]):e for e in rows}
    active={}
    cases=[]
    coverage=Coverage()
    for _,tick,_,removed,changed in resolved_snapshots(path.read_bytes(),coverage,registry):
        for i,g,_ in removed:
            case=active.pop((i,g),None)
            if case is not None:case["end"]=tick
        for i,g,w,_ in changed:
            reference=wanted.get((tick,i,g))
            if reference and w and (i,g) not in active:
                if types[w]!=CHANNELS[reference["ability"]]:raise ValueError("Unexpected channel type")
                case={"release":tick,"end":None,"owner":reference["owner"],"entity":[i,g],
                      "ability":reference["ability"],"rites":reference["equippedBattlerites"]}
                cases.append(case)
                active[i,g]=case
    if coverage.failures or len(cases)!=len(wanted):raise ValueError("Incomplete channel coverage")
    windows={k for c in cases for k in range(c["release"]-35,(c["end"] or c["release"]+46)+2)}
    centers=sorted({c["release"]+offset for c in cases for offset in (-18,15,45)})
    actor=trace(path,registry,actor_reader,centers,[1])
    if actor["unparsedActorEntries"] or actor["unparsedWorldSnapshots"]:raise ValueError("Incomplete actor poses")
    poses={(s["tick"],s["actor"],s["generation"]):[float(s["fields"][k]) for k in ("x","y")]
           for s in actor["samples"] if s["tick"] in windows and "x" in s["fields"] and "y" in s["fields"]}
    keys={(t,*c["owner"]) for c in cases for t in range(c["release"]-35,(c["end"] or c["release"]+46)+2)}
    states=ashka_actor_fields(path,keys,registry,reader)
    for case in cases:
        start,end=case["release"],case["end"]
        samples=[]
        velocities=[]
        previous=None
        for t in range(start-35,(end or start+46)+2):
            key=(t,*case["owner"])
            if key not in states:continue
            ms,f=states[key]
            fields={k:f[k] for k in FIELDS if k in f}
            pos=poses.get(key)
            if pos is not None:
                fields["position"]=pos
                if previous and previous[0]==t-1 and start<t and end is not None and t<end and ms>previous[1]:
                    velocities.append(math.dist(pos,previous[2])*1000/(ms-previous[1]))
                previous=(t,ms,pos)
            if fields:samples.append({"age":t-start,"millis":ms,"observations":fields})
        case["samples"]=samples
        case["consecutiveChannelIntervals"]=len(velocities)
        case["medianObservedWorldSpeed"]=median(velocities) if velocities else None
    return {"recording":record["recording"],"gameplayVersion":record["gameplayVersion"],"map":record["map"],
            "matchType":record["matchType"],"unparsedSnapshots":dict(coverage.failures),"cases":cases}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","index","registry","reader","actor_reader","output"):cli.add_argument(name,type=Path)
    a=cli.parse_args()
    headers={Path(h["file"]).name:h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    recordings=[data for r in json.loads(a.index.read_bytes())["recordings"]
                if (data:=report(headers[r["recording"]],r,a.registry,a.reader,a.actor_reader))]
    if not recordings or any(r["gameplayVersion"]!=409 for r in recordings):
        raise ValueError("Expected original v409 recordings with Heat-equipped casts")
    groups=defaultdict(list)
    for r in recordings:
        for c in r["cases"]:groups[c["ability"]].append(c["medianObservedWorldSpeed"])
    summary={}
    for ability,speeds in groups.items():
        measured=[v for v in speeds if v is not None]
        summary[ability]={"casts":len(speeds),"withConsecutivePoses":len(measured),
                          "medianOfCastMedians":median(measured) if measured else None}
    result={"scope":"Original v409 only. World speeds use consecutive observed positions strictly during a channel and its server clock. Inputs, forced movement and interruptions can all affect these speeds. Loadouts and sparse actor observations accompany each cast.","byAbility":summary,"recordings":recordings}
    a.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
    print(summary)
