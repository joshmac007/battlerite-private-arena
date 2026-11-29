"""Measure Parry lifetimes, counterattacks, projectile redirects and end-of-channel healing."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from compare_trick_shot import TYPES as CARDS
from other_side_evidence import ABILITY as OTHER_SIDE, BUFF as OTHER_SIDE_BUFF
from raigon_sword_slash import CRESCENTS, WEAKEN
from replay_world import Coverage, resolved_snapshots, stock_types, stock_wire
from trick_shot_impacts import actor_states

RAIGON, ABILITY, PARRY, COUNTER, STUN = 1749055646, 690503554, 946779441, 441688232, 34
OTHER_SIDE_ENTRY = 1689015582


def measure(header, registry, reader, actors):
    replay=Path(header["file"])
    cards=CARDS|{624923570,840760244}
    objects,coverage=object_histories(replay,registry,reader,cards|set(CRESCENTS)|{PARRY,COUNTER,STUN,WEAKEN,OTHER_SIDE_ENTRY,OTHER_SIDE_BUFF},all_fields=True,precise_vectors=True)
    obs=trace(replay,registry,actors,[],header["championIds"],full_history_types=header["championIds"])
    rites={}
    for s in obs["samples"]:
        if s["equippedBattlerites"]:
            rites[s["actor"],s["generation"]]=s["equippedBattlerites"]
        f=s["fields"]
        if "AimDirection" in f:f["aimX"],f["aimY"]=vector(f["AimDirection"])
        if "AimDirectionOffset" in f:f["cursorX"],f["cursorY"]=vector(f["AimDirectionOffset"])
    at=actor_states(obs,("Health","MaxRecoveryHealth","Energy","x","y","aimX","aimY","cursorX","cursorY","Team"))
    wire=str(stock_wire(registry,ABILITY))
    types=stock_types(registry)
    ticks={o["tick"] for o in objects if o["type"]==COUNTER}|{o["end"] for o in objects if o["type"]==PARRY}
    live={};rosters={}
    for _,tick,_,removed,changed in resolved_snapshots(replay.read_bytes(),Coverage(),registry):
        for i,g,_ in removed:live.pop((i,g),None)
        for i,g,w,_ in changed:
            if w and types[w] in header["championIds"]:live[i,g]=types[w]
        if tick in ticks:rosters[tick]=dict(live)
    def first(o):return o["samples"][0]["fields"]
    def owner(o):return entity(first(o)["Owner"])
    cases=[]
    for guard in (o for o in objects if o["type"]==PARRY):
        key=owner(guard);t,end=guard["tick"],guard["end"]
        counters=[];redirects=[]
        for o in objects:
            if o["type"]==COUNTER and owner(o)==key and t<=o["tick"]<=end:
                tick=o["tick"]
                stuns=[z for z in objects if z["type"]==STUN and z["tick"]==tick and owner(z)==key and first(z).get("AbilityType")==wire]
                incoming=[a for a in objects if a["type"] in CRESCENTS and a["tick"]==tick and key in target_ids(first(a).get("TargetsHit",""))]
                prior=at(key,tick-1)
                enemies=[dict(id=k,kind=kind,before=at(k,tick-1),after=at(k,tick)) for k,kind in rosters[tick].items()
                         if at(k,tick-1) and at(k,tick-1).get("Health",0)>0 and at(k,tick-1).get("Team")!=prior["Team"]]
                counters.append(dict(tick=tick,end=o["end"],caster=prior,casterAtImpact=at(key,tick),enemies=enemies,targets=target_ids(first(o).get("TargetsHit","")),
                    incoming=[dict(type=a["type"],owner=owner(a)) for a in incoming],
                    stuns=[dict(target=entity(first(z)["Target"]),duration=float(first(z)["Duration"])) for z in stuns]))
            if o["type"] not in cards or o["tick"]>end or o["end"] is not None and o["end"]<t:continue
            prior=first(o).copy()
            for sample in o["samples"][1:]:
                f=sample["fields"];updated=dict(prior,**f);tick=sample["tick"]
                if t<=tick<end and "Owner" in f and entity(f["Owner"])==key and prior.get("Owner")!=f["Owner"]:
                    redirects.append(dict(tick=tick,type=o["type"],ability=types[int(updated["AbilityType"])],
                        beforeOwner=entity(prior["Owner"]),owner=key,originalOwner=entity(updated["OriginalOwner"]),
                        oldHeading=vector(prior["Direction"]),heading=vector(updated["Direction"]),start=vector(updated["StartPosition"]),
                        caster=at(key,tick),casterPrevious=at(key,tick-1),remaining=updated.get("Range")))
                prior=updated
        weak=any(o["type"]==WEAKEN and o["tick"]<end and (o["end"] is None or o["end"]>=end) and entity(first(o)["Target"])==key for o in objects)
        entry=next((o for o in objects if o["type"]==OTHER_SIDE_ENTRY and o["tick"]==end and entity(first(o)["Target"])==key
                    and types[int(first(o)["AbilityType"])]==OTHER_SIDE),None)
        buff=next((o for o in objects if o["type"]==OTHER_SIDE_BUFF and o["tick"]==(end+1 if entry else end)
                   and entity(first(o)["Target"])==key and types[int(first(o)["AbilityType"])]==OTHER_SIDE),None)
        phasing=entry or buff
        phase=dict(start=buff["tick"],end=buff["end"],beforeExit=at(key,buff["end"]-1),afterExit=at(key,buff["end"])) if buff and buff["end"] is not None else None
        allies=[dict(id=k,kind=kind,before=at(k,end-1),after=at(k,end)) for k,kind in rosters[end].items()
                if k!=key and at(k,end-1) and at(k,end-1).get("Team")==at(key,end-1)["Team"]]
        cases.append(dict(release=t,end=end,elapsedMs=guard["endMillis"]-guard["millis"],endWeakened=weak,owner=key,rites=rites.get(key),duration=float(first(guard)["Duration"]),
                          beforeEnd=at(key,end-1),afterEnd=at(key,end),alliesAtEnd=allies,otherSideCaster=owner(phasing) if phasing else None,otherSide=phase,counters=counters,redirects=redirects))
    return dict(recording=replay.name,version=header["version"],map=header["map"],decodedSnapshots=coverage.decoded,cases=cases)


def target_ids(text):
    import re
    return [tuple(map(int,p)) for p in re.findall(r"Id:\s*(\d+)\s+Gen:\s*(\d+)",text)]


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for arg in ("headers","game","reader","actors","output"):p.add_argument(arg,type=Path)
    a=p.parse_args()
    headers=[h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()) if h.get("version")==410 and RAIGON in h.get("championIds",[])]
    records=[measure(h,a.game/"Battlerite/NetworkStructure.bin",a.reader,a.actors) for h in headers]
    a.output.write_text(json.dumps(dict(recordings=records),indent=2)+"\n")
    print(sum(len(r["cases"]) for r in records),"Parry channels")
