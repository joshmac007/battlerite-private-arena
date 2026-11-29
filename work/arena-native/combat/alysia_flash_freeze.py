"""Join each original Flash Freeze throw to its area, actors and observed status changes."""
import argparse
import json
from pathlib import Path

from alysia_frost_bolt import ALYSIA, CHILL, actor_states, entity, object_histories, trace, vector
from alysia_glacial_prism import PRISM
from replay_world import Coverage, snapshots, stock_types

ABILITY, THROW, AREA, FROZEN = 1136590280, 716903160, 2025831158, 1641118681


def measure(replay, registry, readers, rec):
    types=stock_types(registry)
    wanted={THROW,AREA,CHILL,PRISM,FROZEN}
    objs,cov=object_histories(replay,registry,readers/"EntangleReadObjects.exe",wanted,all_fields=True,precise_vectors=True)
    def first(o):return o["samples"][0]["fields"]
    def spell(o):return types[int(first(o)["AbilityType"])]
    throws=[o for o in objs if o["type"]==THROW and spell(o)==ABILITY]
    areas={(entity(first(o)["Owner"]),o["tick"]):o for o in objs if o["type"]==AREA and spell(o)==ABILITY}
    indexed={tuple(r["entity"]):r for r in rec["releases"] if r["ability"]==ABILITY and r["object"]==THROW}
    kinds={r["champion"] for r in rec["releases"]}|{402645651}
    hist=trace(replay,registry,readers/"GraspCastTrace.exe",[],kinds,full_history_types=kinds)
    at=actor_states(hist,("Team","x","y","Health","Shield","Energy","CastingAbilityType","CastingAbilityCastTime"))
    actors={(s["actor"],s["generation"]):s["type"] for s in hist["samples"]}
    clocks=Coverage();times={};present={};active=set()
    needed={t for o in areas.values() for t in range(o["tick"]-1,o["end"]+1)}
    for _,tick,ms,removed,changes in snapshots(replay.read_bytes(),clocks,registry):
        times[tick]=ms
        for i,g,_ in removed:active.discard((i,g))
        active.update((i,g) for i,g,w,_ in changes if w and (i,g) in actors)
        if tick in needed:present[tick]=sorted(active)
    cases=[]
    for o in throws:
        f=first(o);owner=entity(f["Owner"]);land=o["end"];area=areas.pop((owner,land))
        r=indexed.pop(tuple(o["entity"]));af=first(area);end=area["end"]
        if r["tick"]!=o["tick"] or tuple(r["owner"])!=owner or vector(af["Position"])!=vector(f["TargetPosition"]):
            raise ValueError("Ambiguous Flash Freeze release")
        onset=o["tick"]
        while (at(owner,onset-1) or {}).get("CastingAbilityType")==int(f["AbilityType"]):onset-=1
        tracks={}
        for t in range(land-1,end+1):
            for key in present[t]:
                state=at(key,t)
                if not state or "x" not in state:continue
                track=tracks.setdefault(key,dict(actor=key,kind=actors[key],team=state.get("Team"),samples=[]))
                track["samples"].append([t,state["x"],state["y"],state.get("Health"),state.get("Shield"),state.get("Energy")])
        statuses=[]
        for z in objs:
            if z["type"] not in (PRISM,FROZEN,CHILL) or z["tick"]>end or z["end"] is not None and z["end"]<land-1:continue
            sf=first(z)
            statuses.append(dict(kind=z["type"],actor=z["entity"],owner=entity(sf["Owner"]),target=entity(sf["Target"]),
                                 ability=spell(z),start=z["tick"],end=z["end"],duration=float(sf["Duration"]),removal=z.get("removal"),
                                 strength=[[s["tick"],float(s["fields"]["FrostFactor"])] for s in z["samples"]
                                           if "FrostFactor" in s["fields"] and land-1<=s["tick"]<=end]))
        cases.append(dict(owner=owner,rites=r["equippedBattlerites"],onset=onset,release=o["tick"],land=land,end=end,
                          throwEntity=o["entity"],areaEntity=area["entity"],origin=vector(f["StartPosition"]),center=vector(af["Position"]),
                          throwDuration=float(f["Duration"]),radius=float(af["Radius"]),innerRadius=float(af["InnerRadius"]),
                          areaRemoval=area.get("removal"),ms=[times[t] for t in range(onset-1,end+1)],actors=list(tracks.values()),statuses=statuses))
    if areas or indexed or not cases or clocks.failures or cov.failures:raise ValueError("Incomplete Flash Freeze encounters")
    return dict(recording=replay.name,version=rec["gameplayVersion"],map=rec["map"],decoded=cov.decoded,cases=cases,
                sampleFields=["tick","x","y","health","shield","energy"],
                scope="Status overlaps include all observed sources. Attribution is recorded for each status. Missing actor values are unknown.")


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("replay","registry","readers","index","output"):p.add_argument(k,type=Path)
    a=p.parse_args()
    record,=[r for r in json.loads(a.index.read_bytes())["recordings"] if r["recording"]==a.replay.name]
    a.output.write_text(json.dumps(measure(a.replay,a.registry,a.readers,record),separators=(",",":"))+"\n",encoding="utf8")
