"""Index retail Blaze grants, consumption, projectile contacts and overlapping displacement."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire, snapshots, Coverage
from trick_shot_impacts import actor_states

ASHKA, FIST, REBOUND, BUFF, ABILITY, SHOT, IGNITE, PUSH = 1,1979824997,1627967686,1749434834,457292249,408290768,26,39


def measure(h,registry,reader,actors):
    f=Path(h["file"]);heroes=h["championIds"]
    objects,_=object_histories(f,registry,reader,{FIST,REBOUND,BUFF,SHOT,IGNITE,PUSH},all_fields=True,precise_vectors=True)
    buffs=[o for o in objects if o["type"]==BUFF]
    if not buffs:return []
    hist=trace(f,registry,actors,[],heroes,full_history_types=heroes)
    kind={};limits={};rites={}
    for s in hist["samples"]:
        actor=s["actor"],s["generation"]
        kind[actor]=s["type"];limits.setdefault(actor,[s["tick"],s["tick"]])[1]=s["tick"]
        loadout=rites.setdefault(actor,[])
        if s["equippedBattlerites"] is not None and (not loadout or s["equippedBattlerites"]!=loadout[-1][1]):
            loadout.append((s["tick"],s["equippedBattlerites"]))
        if "IsUnHitable" in s["fields"]:s["fields"]["unhittable"]=int(s["fields"]["IsUnHitable"]=="True")
        if "IsPostCasting" in s["fields"]:s["fields"]["post"]=int(s["fields"]["IsPostCasting"]=="True")
    at=actor_states(hist,("x","y","Team","Health","Shield","Energy","CastingAbilityType","CastingAbilityCastTime","unhittable","post"))
    coverage=Coverage();clock={t:ms for _,t,ms,_,_ in snapshots(f.read_bytes(),coverage,registry)}
    if coverage.failures:raise ValueError(coverage.failures)
    wire=stock_wire(registry,ABILITY)
    fields=lambda o:o["samples"][0]["fields"]
    cases=[]
    for buff in buffs:
        start,end=buff["tick"],buff["end"];owner=entity(fields(buff)["Owner"])
        dash,=[o for o in objects if o["type"]==FIST and o["end"]==start and entity(fields(o)["Owner"])==owner]
        bounce=any(o["type"]==REBOUND and o["tick"]==start and entity(fields(o)["Owner"])==owner for o in objects)
        # The ability can finish winding up after the two-second buff has expired.
        shot=next((o for o in objects if o["type"]==SHOT and end<=o["tick"]<=end+10 and entity(fields(o)["OriginalOwner"])==owner and
                   (o["tick"]==end or (at(owner,end) or {}).get("CastingAbilityType")==wire)),None)
        equipped=[v for t,v in rites[owner] if t<=start]
        row=dict(recording=f.name,map=h["map"],owner=owner,grant=start,end=end,grantMillis=clock[start],endMillis=clock[end],
                 rites=equipped[-1] if equipped else None,dash=dash["tick"],rebound=bounce,natural=(buff["removal"] or {}).get(-1194366619)==(1,1),
                 removal=buff["removal"],casterHealthAtEnd=at(owner,end)["Health"],castOnlyOnset=None,shot=None)
        if not shot and at(owner,end).get("post")==1 and at(owner,end-1).get("CastingAbilityType")==wire and at(owner,end-1).get("CastingAbilityCastTime",0)>0:
            onset=end-1
            while (at(owner,onset-1) or {}).get("CastingAbilityType")==wire and (at(owner,onset-1) or {}).get("CastingAbilityCastTime",0)>0:onset-=1
            row["castOnlyOnset"]=onset
        if shot:
            target=(shot["removal"] or {}).get(-2094430326,(None,None))[1]
            release=shot["tick"];hit=shot["end"];onset=release
            while (at(owner,onset-1) or {}).get("CastingAbilityType")==wire:onset-=1
            bodies=[]
            for actor,(first,last) in limits.items():
                if not first<=release<=last or at(actor,release)["Team"]==at(owner,release)["Team"]:continue
                bodies.append(dict(actor=actor,champion=kind[actor],track=[at(actor,t) for t in range(release,hit+1)]))
            impacts=[o for o in objects if o["type"] in (PUSH,IGNITE) and o["tick"]==hit and
                     entity(fields(o)["Owner"])==owner and entity(fields(o)["Target"])==target and fields(o).get("AbilityType")==str(wire)]
            row["shot"]=dict(onset=onset,release=release,end=hit,origin=vector(fields(shot)["StartPosition"]),
                direction=vector(fields(shot)["Direction"]),caster=at(owner,release),enemies=bodies,target=target,
                energyDelta=at(owner,hit)["Energy"]-at(owner,hit-1)["Energy"],
                wall=(shot["removal"] or {}).get(262886846,(None,None))[1],
                normal=(shot["removal"] or {}).get(-1404948945,(None,None))[1],
                removal=shot["removal"],effects=[dict(type=o["type"],end=o["end"],fields=fields(o)) for o in impacts])
        cases.append(row)
    if sum(c["shot"] is not None for c in cases)!=sum(o["type"]==SHOT for o in objects):raise ValueError("Unattributed empowered projectile")
    return cases


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("headers","registry","reader","actors","output"):p.add_argument(k,type=Path)
    a=p.parse_args();rows=[]
    for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()):
        if h.get("version")==410 and ASHKA in h["championIds"]:rows.extend(measure(h,a.registry,a.reader,a.actors))
    a.output.write_text(json.dumps(dict(version=410,cases=rows),indent=2)+"\n",encoding="utf8")
    print(len(rows),"grants;",sum(bool(r["shot"]) for r in rows),"empowered Fireballs")
