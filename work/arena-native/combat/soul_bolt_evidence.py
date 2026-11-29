"""Index Poloma's primary Soul Bolt contacts against original champion and illusion vitals."""
from collections import defaultdict
import argparse
import json
import math
from pathlib import Path
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from trick_shot_impacts import actor_states
from replay_world import stock_wire

ABILITY, BOLT, BIND, LINK = 540689967, 574221259, 1178645011, 941011687

def measure(game, header, reader, actor_reader):
    reg=game/"Battlerite/NetworkStructure.bin"
    replay=Path(header["file"])
    objects,_=object_histories(replay,reg,reader,{BOLT,BIND,LINK},all_fields=True)
    wire=stock_wire(reg,ABILITY)
    bolts=[o for o in objects if o["type"]==BOLT and int(o["samples"][0]["fields"]["AbilityType"])==wire]
    states=actor_states(trace(replay,reg,actor_reader,[o["tick"] for o in bolts],header["championIds"],full_history_types=header["championIds"]),
                        ("Health","Energy","Team","x","y"))
    statuses=defaultdict(list)
    for o in objects:
        if o["type"] not in (BIND,LINK):continue
        f=o["samples"][0]["fields"]
        if int(f["AbilityType"])==wire:
            statuses[o["tick"],entity(f["Owner"])].append([o["type"],entity(f["Target"])])
    cases=[]
    for o in bolts:
        first=o["samples"][0]["fields"];source=entity(first["Owner"]);end=o["end"]
        hit=(o.get("removal") or {}).get(-2094430326)
        target=hit[1] if hit else None
        peers={}
        target_state=states(target,end-1) if target else None
        if target_state:
            for status in objects:
                if status["type"] not in (BIND,LINK) or status["tick"]>end or status["end"] is not None and status["end"]<=end:continue
                f=status["samples"][0]["fields"];other=entity(f["Target"])
                prior=states(other,end-1)
                if not prior or other in (source,target) or prior["Team"]!=target_state["Team"]:continue
                peers[other]={"target":other,"status":status["type"],"before":prior,"after":states(other,end),
                              "subsequentHealth":[states(other,end+i).get("Health") for i in (1,2,3)],
                              "distance":math.hypot(prior["x"]-target_state["x"],prior["y"]-target_state["y"])}
        cases.append({"release":o["tick"],"end":end,"range":float(first["Range"]),"owner":source,"target":target,
                      "origin":vector(first["StartPosition"]),"direction":vector(first["Direction"]),
                      "ownerBefore":states(source,end-1),"ownerAfter":states(source,end),
                      "targetBefore":states(target,end-1) if target else None,"targetAfter":states(target,end) if target else None,
                      "createdStatuses":statuses[end,source],"linkedBystanders":list(peers.values()),
                      "redirected":any("ReflectTime" in s["fields"] for s in o["samples"])})
    return {"gameplayVersion":header["version"],"recording":replay.name,"map":header["map"],"cases":cases,
            "scope":"Vitals are net changes in the impact tick. Summon contacts require a separate summon health trace."}

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for k in ("game","headers","reader","actor_reader","output"):p.add_argument(k,type=Path)
    a=p.parse_args()
    header,=[h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()) if Path(h["file"]).name=="261124-053721.clientreplay"]
    result=measure(a.game,header,a.reader,a.actor_reader)
    a.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
    print(len(result["cases"]),"original Soul Bolt releases")
