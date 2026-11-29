"""Associate each original Portal with its area, travelers and Showdown shields."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import Coverage,resolved_snapshots,stock_types,stock_wire
from trick_shot_impacts import actor_states

ZANDER, PORTAL = 1496688063, 450000284
THROW, AREA, TRAVEL, SHIELD = 54369833, 234661287, 1648421667, 1247743968


def measure(header,registry,reader,actors):
    replay=Path(header["file"])
    kinds={THROW,AREA,TRAVEL,SHIELD}
    objects,coverage=object_histories(replay,registry,reader,kinds,all_fields=True,precise_vectors=True)
    def first(o):return o["samples"][0]["fields"]
    ability=str(stock_wire(registry,PORTAL))
    objects=[o for o in objects if first(o).get("AbilityType")==ability]
    public=trace(replay,registry,actors,[],header["championIds"],full_history_types=header["championIds"])
    for sample in public["samples"]:
        fields=sample["fields"]
        if "IsUnHitable" in fields:fields["unhitable"]=int(fields["IsUnHitable"]=="True")
    at=actor_states(public,("Health","MaxRecoveryHealth","Team","x","y","unhitable"))
    clocks,rosters={},{}
    live={}
    types=stock_types(registry)
    position_coverage=Coverage()
    for _,t,ms,removed,changes in resolved_snapshots(replay.read_bytes(),position_coverage,registry):
        for i,g,_ in removed:live.pop((i,g),None)
        for i,g,w,_ in changes:
            if w and types[w] in header["championIds"]:live[i,g]=types[w]
        clocks[t]=ms
        rosters[t]=dict(live)
    if position_coverage.failures:raise ValueError("Incomplete Portal position coverage")
    cases=[]
    assigned=set()
    for shot in (o for o in objects if o["type"]==THROW):
        source=entity(first(shot)["Owner"])
        area,=[o for o in objects if o["type"]==AREA and entity(first(o)["Owner"])==source and o["tick"]==shot["end"]]
        entry=dict(release=shot["tick"],owner=source,start=vector(first(shot)["StartPosition"]),
                   requested=vector(first(shot)["TargetPosition"]),area=area["entity"],
                   opens=area["tick"],closes=area["end"],position=vector(first(area)["Position"]),
                   areaChanges=[s for s in area["samples"] if "IsInactive" in s["fields"] or "TeleportedCharacters" in s["fields"]],travelers=[])
        for trip in (o for o in objects if o["type"]==TRAVEL and entity(first(o)["Owner"])==source
                     and area["tick"]<=o["tick"]<(area["end"] or o["tick"]+1)):
            target=entity(first(trip)["Target"])
            shields=[o for o in objects if o["type"]==SHIELD and o["tick"]==trip["end"]
                     and entity(first(o)["Target"])==target and entity(first(o)["Owner"])==source]
            travel=dict(entity=trip["entity"],target=target,start=trip["tick"],end=trip["end"],
                        trajectory=[dict(tick=t,world=at(target,t)) for t in range(trip["tick"],trip["end"]+1)],
                        destinations=[dict(tick=s["tick"],position=vector(s["fields"]["TargetPosition"]))
                                      for s in trip["samples"] if "TargetPosition" in s["fields"]],
                        shields=[dict(entity=o["entity"],start=o["tick"],end=o["end"]) for o in shields])
            entry["travelers"].append(travel)
            for o in [trip,*shields]:
                key=tuple(o["entity"]),o["tick"]
                if key in assigned:raise ValueError("Portal object attributed twice")
                assigned.add(key)
        party=[(key,kind) for key,kind in rosters[shot["tick"]].items() if at(key,shot["tick"]) and
               at(key,shot["tick"]).get("Team")==at(source,shot["tick"])["Team"]]
        if len(party)!=2:raise ValueError(("Unexpected portal team",party))
        partner,= [key for key,kind in party if key!=source]
        entry["partner"]=partner
        entry["partnerType"]=rosters[shot["tick"]][partner]
        end=max([area["end"]]+[t["end"] for t in entry["travelers"]])
        entry["steps"]=[]
        for t in range(shot["tick"],end+2):
            def pos(key):
                state=at(key,t)
                return [state["x"],state["y"]] if key in rosters[t] and state and state.get("Health",0)>0 else None
            def unavailable(key):
                # Eligibility just before this tick. Keep Portal's own travel under test.
                state=at(key,t-1) or {}
                own_trip=any(tuple(tr["target"])==key and tr["start"]<=t-1<tr["end"] for tr in entry["travelers"])
                return bool(state.get("unhitable")) and not own_trip
            entry["steps"].append(dict(ms=clocks[t]-clocks[shot["tick"]],owner=pos(source),partner=pos(partner),
                                       ownerUnavailable=unavailable(source),partnerUnavailable=unavailable(partner)))
        cases.append(entry)
    if len(assigned)!=sum(o["type"] in (TRAVEL,SHIELD) for o in objects):
        raise ValueError("Unattributed Portal travel or shield")
    return dict(recording=replay.name,gameplayVersion=410,map=header["map"],decodedSnapshots=coverage.decoded,cases=cases)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","game","reader","actors","output"):parser.add_argument(name,type=Path)
    args=parser.parse_args()
    headers=[json.loads(s) for s in args.headers.read_text("utf-8-sig").splitlines()]
    records=[measure(h,args.game/"Battlerite/NetworkStructure.bin",args.reader,args.actors) for h in headers
             if h.get("version")==410 and ZANDER in h.get("championIds",[])]
    if not any(r["cases"] for r in records):raise ValueError("No v410 Portal cases")
    args.output.write_text(json.dumps(dict(recordings=records),indent=2)+"\n")
    print(sum(len(r["cases"]) for r in records),"original Portal placements")
