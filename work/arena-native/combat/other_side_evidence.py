"""Index original self and ally Other Side casts and the target's public state switches."""
import argparse
import json
import math
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories,trace
from replay_world import stock_wire
from trick_shot_impacts import actor_states

ABILITY, BUFF = 887586317, 218763730
LINK = 941011687
VORTEX_EXPOSURE = 1279946239
HEARTS, SPIRIT_GUIDE_TRAVEL = 1988960424, 602658307
GUIDE_ANCHOR, GUIDE_SHOT = 54921853, 618024029


def targeted(o,key,tick):
    return (o["tick"] <= tick < (o["end"] or tick+1)
            and entity(o["samples"][0]["fields"]["Target"]) == key)


def recovery_evidence(actors, exposures, hearts):
    previous = {}
    compared = 0
    exceptions = []
    vortex_pulses = []
    for row in actors["samples"]:
        key = row["actor"], row["generation"]
        current = previous.setdefault(key, {})
        before = current.copy()
        current.update({k: float(v) for k, v in row["fields"].items()
                        if k in ("Health", "MaxRecoveryHealth")})
        if len(before) != 2 or not 0 < current["Health"] < before["Health"]:
            continue
        compared += 1
        predicted = min(before["MaxRecoveryHealth"], current["Health"] + 40)
        ordinary_matches = abs(predicted - current["MaxRecoveryHealth"]) <= .11
        for o in exposures:
            if not o["tick"] < row["tick"] <= (o["end"] or row["tick"]):
                continue
            if entity(o["samples"][0]["fields"]["Target"]) != key:
                continue
            elapsed = row["worldMillis"] - o["millis"]
            pulse = round(elapsed / 1000)
            if pulse < 1 or abs(elapsed - pulse*1000) > 35:
                continue
            loss = before["Health"] - current["Health"]
            vortex_pulses.append(dict(tick=row["tick"], entity=key, exposureStart=o["tick"], pulse=pulse,
                                      elapsedMillis=elapsed, before=before, observed=current.copy(),
                                      healthLoss=round(loss, 2), ordinaryMatches=ordinary_matches,
                                      hearts=any(targeted(h,key,row["tick"]) for h in hearts),
                                      equalCeilingLoss=abs(before["MaxRecoveryHealth"]-loss-current["MaxRecoveryHealth"]) <= .11))
            break
        if not ordinary_matches:
            exceptions.append(dict(tick=row["tick"], entity=key, before=before, observed=current.copy(),
                                   predictedRecoveryCeiling=round(predicted, 2)))
    return dict(nonfatalHealthDecreases=compared, matched=compared-len(exceptions), exceptions=exceptions,
                vortexPulseCandidates=vortex_pulses,
                scope="Ordinary ceiling prediction across all nonfatal decreases. Vortex candidates have a target-specific exposure within one snapshot of a scheduled pulse. Other same-tick damage may contribute.")


def measure(header,game,reader,actor_reader,grand):
    reg=game/"Battlerite/NetworkStructure.bin"
    recording=Path(header["file"])
    effects,_=object_histories(recording,reg,reader,{BUFF,LINK,VORTEX_EXPOSURE,HEARTS,SPIRIT_GUIDE_TRAVEL,GUIDE_ANCHOR,GUIDE_SHOT},all_fields=True)
    objects=[o for o in effects if o["type"]==BUFF]
    links=[o for o in effects if o["type"]==LINK]
    if grand["recording"] != recording.name or grand["gameplayVersion"] != header["version"] or grand["map"] != header["map"]:
        raise ValueError("Grand Conjuration contacts are from a different match")
    types=header["championIds"]
    actors=trace(recording,reg,actor_reader,[o["tick"] for o in objects],types,full_history_types=types)
    if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:
        raise ValueError("Incomplete actor trace")
    wire=stock_wire(reg,ABILITY)
    states=actor_states(actors,("x","y","Health","Team","MaxRecoveryHealth"))
    spans={}
    for row in actors["samples"]:
        key=row["actor"],row["generation"]
        spans.setdefault(key,[row["tick"],row["tick"]])[1]=row["tick"]
    cases=[]
    for obj in objects:
        f=obj["samples"][0]["fields"]
        if int(f["AbilityType"])!=wire:
            continue
        caster,target=entity(f["Owner"]),entity(f["Target"])
        start,end=obj["tick"],obj["end"]
        prior={};during=[];rites=None
        for row in actors["samples"]:
            t=row["tick"]
            if t>end+1:break
            actor=row["actor"],row["generation"]
            if actor==caster and t<=start and row.get("equippedBattlerites") is not None:
                rites=row["equippedBattlerites"]
            if actor!=target:continue
            switches={k:v for k,v in row["fields"].items() if k in ("IsImmaterial","IsUnHitable")}
            if t<start:prior.update(switches)
            elif switches:during.append({"tick":t,**switches})
        center=states(target,end)
        allies=[]
        for peer,(earliest,latest) in spans.items():
            if not earliest<end<=latest:continue
            old=states(peer,end-1);new=states(peer,end)
            if not old or old.get("Health",0)<=0 or new["Team"]!=center["Team"]:continue
            travel=next((e for e in effects if e["type"]==SPIRIT_GUIDE_TRAVEL and targeted(e,peer,end)),None)
            trip=None
            if travel:
                depart=travel["tick"]
                anchor=next(e for e in effects if e["type"]==GUIDE_ANCHOR and targeted(e,peer,depart))
                shot=next(e for e in effects if e["type"]==GUIDE_SHOT and e["end"]==anchor["tick"] and
                          entity(e["samples"][0]["fields"]["Owner"])==peer)
                locked=entity(anchor["samples"][0]["fields"]["RecastTarget"])
                def xy(actor,t):
                    state=states(actor,t)
                    return [state["x"],state["y"]]
                trip=dict(start=depart,end=travel["end"],launch=shot["tick"],casterAtLaunch=xy(peer,shot["tick"]),
                          targetAtImpact=xy(locked,shot["end"]-1),casterAtDeparture=xy(peer,depart),
                          targetAtDeparture=xy(locked,depart),allyAtExit=xy(target,end-1))
            allies.append(dict(entity=peer,before=old["Health"],after=new["Health"],
                               spiritGuideTravel=trip,
                               recoveryCeiling=old["MaxRecoveryHealth"],
                               linked=any(o["tick"]<end and (o["end"] is None or end<o["end"]) and
                                          entity(o["samples"][0]["fields"]["Owner"])==caster and
                                          entity(o["samples"][0]["fields"]["Target"])==peer for o in links),
                               distance=round(math.hypot(new["x"]-center["x"],new["y"]-center["y"]),4)))
        coincident=[]
        for shot in grand["cases"]:
            for hit in shot["hits"]:
                if hit["tick"]!=end or not any(a["entity"]==tuple(hit["target"]) for a in allies):
                    continue
                peers=[tuple(a["entity"]) for a in allies]
                paths=[]
                for peer in peers:
                    positions=[states(peer,t-1) for t in range(shot["release"],end+1)]
                    paths.append(dict(entity=peer,positions=[[p["x"],p["y"]] for p in positions]))
                coincident.append(dict(ability=1501923214,owner=hit["owner"],target=hit["target"],release=shot["release"],
                                       caster=[shot["caster"]["x"],shot["caster"]["y"]],heading=shot["direction"],
                                       battlerites=shot["battlerites"],paths=paths,
                                       millis=shot["flightInputs"]["millis"][:end-shot["release"]+1]))
        cases.append(dict(start=start,end=end,observedSeconds=(obj["endMillis"]-obj["millis"])/1000,
                          declaredSeconds=float(f["Duration"]),caster=caster,target=target,selfCast=caster==target,
                          equippedRites=rites,before=prior,stateChanges=during,removal=obj.get("removal"),alliesAtExit=allies,
                          concurrentGrandHits=coincident))
    return dict(gameplayVersion=header["version"],recording=recording.name,map=header["map"],cases=cases,
                recoveryEvidence=recovery_evidence(actors,[o for o in effects if o["type"]==VORTEX_EXPOSURE],
                                                   [o for o in effects if o["type"]==HEARTS]),
                scope="Successful observed buff applications. Cursor, blocked inputs and cleansed effects are outside this trace.")

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","game","reader","actors","output"):
        p.add_argument(name,type=Path)
    args=p.parse_args()
    h,=[h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines()) if Path(h["file"]).name=="261124-053721.clientreplay"]
    contacts=args.output.with_name("Zander Grand Conjuration - v410 contacts.json")
    result=measure(h,args.game,args.reader,args.actors,json.loads(contacts.read_bytes()))
    args.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
    print(len(result["cases"]),"original Other Side applications")
