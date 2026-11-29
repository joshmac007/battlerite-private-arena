"""Compare Zander's Space travel and summoned image with v410 cast lifetimes."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import tempfile

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from compare_intervene import pose

ZANDER,TRAVEL,THROW,IMAGE=1496688063,629318720,780270201,1542592337
IMAGE_CARD=1610903509


def compare(args):
    header,=[h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines())
             if h.get("version")==410 and Path(h["file"]).name=="261124-053721.clientreplay"]
    path=Path(header["file"])
    registry=args.game/"Battlerite/NetworkStructure.bin"
    objects,_=object_histories(path,registry,args.object_reader,{TRAVEL,THROW,IMAGE,IMAGE_CARD},all_fields=True)
    travels=[o for o in objects if o["type"]==TRAVEL]
    ticks=[o["tick"]+offset for o in travels for offset in range(0,200,28)]
    obs=trace(path,registry,args.actor_reader,ticks,[ZANDER],window_only=True,include_world_clock=True)
    if obs["unparsedActorEntries"] or obs["unparsedWorldSnapshots"]:raise ValueError("Incomplete original Mirror Image trace")
    fixtures=[];cases=[]
    for travel in travels:
        start=travel["tick"]
        f=travel["samples"][0]["fields"];owner=entity(f["Owner"])
        def following(kind,tick):
            o,=[v for v in objects if v["type"]==kind and v["tick"]==tick and entity(v["samples"][0]["fields"]["Owner"])==owner]
            return o
        toss=following(THROW,travel["end"]);image=following(IMAGE,toss["end"])
        target=next(s["fields"]["TargetPosition"] for s in reversed(travel["samples"]) if "TargetPosition" in s["fields"])
        actor=[s for s in obs["samples"] if (s["actor"],s["generation"])==owner and start-15<=s["tick"]<=travel["end"]]
        current={k:v for s in actor if s["tick"]<=start for k,v in s["fields"].items()}
        clock=obs["clockMillis"]
        fixtures.append({"Map":header["map"],"Start":pose(current),"FirstAim":vector(f["TargetPosition"]),"FinalAim":vector(target),
                         "Millis":[clock[start+t]-clock[start] for t in range(195)]})
        image_start=vector(image["samples"][0]["fields"]["SpawnPosition"])
        cards=[]
        for shot in objects:
            if shot["type"]!=IMAGE_CARD or not image["tick"]<=shot["tick"]<image["end"]:continue
            fields=shot["samples"][0]["fields"];at=vector(fields["StartPosition"])
            if entity(fields["OriginalOwner"])!=owner or math.dist(at,image_start)>1:continue
            cards.append({"tick":shot["tick"],"position":at,"direction":vector(fields["Direction"]),
                          "owner":entity(fields["Owner"]),"originalOwner":entity(fields["OriginalOwner"])})
        cases.append({"release":start,"owner":owner,"travelEnd":travel["end"]-start,"spawn":image["tick"]-start,
                      "imageEntity":image["entity"],"originalImageCards":cards,
                      "expiry":image["end"]-start,"image":vector(image["samples"][0]["fields"]["SpawnPosition"]),
                      "imageHealthChanges":[[s["tick"]-start,float(s["fields"]["Health"])] for s in image["samples"] if "Health" in s["fields"]],
                      "poses":{s["tick"]-start:pose(s["fields"]) for s in actor if s["tick"]>=start and "x" in s["fields"]},
                      "rites":next((s["equippedBattlerites"] for s in actor if s["tick"]==start),None)})
    with tempfile.TemporaryDirectory() as temp:
        fixture=Path(temp)/"casts.json";fixture.write_text(json.dumps(fixtures))
        rows=subprocess.check_output([args.room,args.game,"--original-mirror",fixture]).splitlines()
    for case,f,line in zip(cases,fixtures,rows,strict=True):
        p=json.loads(line);case.update(private=p,fixture=f)
        case["maxTravelError"]=max(math.dist(pos,p["poses"][age]) for age,pos in case["poses"].items())
        case["imagePositionError"]=math.dist(case["image"],p["image"])
    return {"gameplayVersion":410,"recording":path.name,
            "scope":"Local Space input. The actor starts at the retail pose and re-aims before departure using the two transmitted destinations. Other abilities, damage to the image and equipped rites are omitted. Expiry is compared separately from creation.","cases":cases}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("room","game","headers","actor_reader","object_reader","output"):parser.add_argument(arg,type=Path)
    args=parser.parse_args();report=compare(args);cases=report["cases"]
    args.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(len(cases),"casts;",sum(c["private"]["spawn"]==c["spawn"] for c in cases),"exact spawn ticks;",
          sum(c["maxTravelError"]<.25 for c in cases),"paths within .25 units;",
          sum(c["private"]["expiry"]==c["expiry"] for c in cases),"exact removal ticks")
    if len(cases)!=20 or any(c["imagePositionError"]>.05 or c["maxTravelError"]>=.25 or
            c["private"]["travelEnd"]!=c["travelEnd"] or c["private"]["spawn"]!=c["spawn"] or
            c["private"]["windup"]!=3 or c["private"]["cooldown"]!=270 for c in cases):
        raise SystemExit("Mirror Image travel, spawn, windup or cooldown regression")
