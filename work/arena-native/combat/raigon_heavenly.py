"""Extract Heavenly Strike paths, landing damage, Royal Descent and Overflowing Power from retail."""
import argparse
import json
from pathlib import Path
from attributed_casts import entity
from cast_trace import object_histories,trace
from compare_fireball import vector
from replay_world import Coverage,resolved_snapshots,stock_types,stock_wire
from trick_shot_impacts import actor_states

RAIGON,ABILITY,FLIGHT,SNARE,CHARGE=1749055646,1900368609,1211004004,2046833332,2019991535

def measure(h,registry,objects_reader,actors):
    replay=Path(h["file"]);wire=str(stock_wire(registry,ABILITY))
    objects,cov=object_histories(replay,registry,objects_reader,{FLIGHT,SNARE,CHARGE},all_fields=True,precise_vectors=True)
    obs=trace(replay,registry,actors,[],h["championIds"],full_history_types=h["championIds"])
    rites={}
    for s in obs["samples"]:
        f=s["fields"]
        for source,name in (("IsUnHitable","unhitable"),("IsTravelling","travel")):
            if source in f:f[name]=int(f[source]=="True")
        if s["equippedBattlerites"]:rites[s["actor"],s["generation"]]=s["equippedBattlerites"]
    at=actor_states(obs,("x","y","Health","Energy","Team","unhitable","travel","Shield","MaxRecoveryHealth"))
    clocks={};live={};rosters={};types=stock_types(registry);coverage=Coverage()
    for _,t,ms,removed,changes in resolved_snapshots(replay.read_bytes(),coverage,registry):
        for i,g,_ in removed:live.pop((i,g),None)
        for i,g,w,_ in changes:
            if w and types[w] in h["championIds"]:live[i,g]=types[w]
        clocks[t]=ms;rosters[t]=dict(live)
    if coverage.failures:raise ValueError("Incomplete world coverage")
    def first(o):return o["samples"][0]["fields"]
    def pos(s):return [s["x"],s["y"]]
    cases=[]
    for o in objects:
        if o["type"]!=FLIGHT:continue
        t=o["tick"];end=o["end"];f=first(o);owner=entity(f["Owner"])
        route=[dict(tick=z,ms=clocks[z]-clocks[t],**at(owner,z)) for z in range(t-1,end+1)]
        land=next(p["tick"] for p in route if p["tick"]>t and not p.get("unhitable",0))
        applied=[a for a in objects if a["type"]!=FLIGHT and a["tick"]==land and first(a).get("AbilityType")==wire and entity(first(a)["Owner"])==owner]
        snares=[entity(first(a)["Target"]) for a in applied if a["type"]==SNARE]
        enemies=[]
        for who,kind in rosters[land].items():
            before=at(who,land-1);after=at(who,land)
            if not before or before.get("Team")==at(owner,t)["Team"] or before.get("Health",0)<=0:continue
            enemies.append(dict(id=who,kind=kind,position=pos(before),afterPosition=pos(after),before=before,after=after,snared=who in snares))
        cases.append(dict(release=t,end=end,land=land,start=pos(at(owner,t)),requested=vector(f["TargetPosition"]),direction=vector(f["Direction"]),
                          owner=owner,rites=rites.get(owner),route=route,enemies=enemies,snares=snares,
                          charges=sum(a["type"]==CHARGE for a in applied)))
    return dict(recording=replay.name,version=h["version"],map=h["map"],cases=cases,decodedSnapshots=cov.decoded)

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("headers","game","reader","actors","output"):p.add_argument(k,type=Path)
    a=p.parse_args();hs=[h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()) if h.get("version")==410 and RAIGON in h.get("championIds",[])]
    rs=[measure(h,a.game/"Battlerite/NetworkStructure.bin",a.reader,a.actors) for h in hs]
    a.output.write_text(json.dumps(dict(recordings=rs),indent=2)+"\n")
    print(sum(len(r["cases"]) for r in rs),"retail leaps")
