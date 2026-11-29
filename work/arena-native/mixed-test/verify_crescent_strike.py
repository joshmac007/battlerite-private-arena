"""Read the Sirius, Raigon and Zander interaction from each private client's replay."""
import argparse
import csv
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"combat"))
from cast_trace import trace
from raigon_sword_slash import CRESCENTS, RAIGON, SIRIUS, SWINGS, read


def inspect(replay, registry, reader, actors, rites):
    cases = read(replay,registry,reader,actors,[SIRIUS,RAIGON],CRESCENTS|SWINGS)["cases"]
    crescent = [c for c in cases if c["object"] in CRESCENTS]
    slash = [c for c in cases if c["object"] in SWINGS]
    assert [c["object"] for c in crescent] == [818600880,1576996439,222924065,818600880]
    assert [c["targetTypes"] for c in crescent] == [[RAIGON],[RAIGON],[RAIGON],[]]
    assert [c["ownerAfter"]["Energy"] for c in crescent] == [5,10,15,20]
    assert all(c["expiration"]-c["release"]==9 for c in cases)
    raigonHealth=[c["targets"][0]["after"]["Health"] for c in crescent[:3]]
    saros="SarosSlash" in rites
    enhanced="DebilitatingSlash" in rites
    assert raigonHealth == ([214,206,198] if saros else [216,208,200])
    assert len(slash)==3 and all(c["targetTypes"]==[SIRIUS] for c in slash)
    for c in slash[:2]:
        weaken, = c["weakens"]
        assert weaken["start"]==crescent[0]["release"] and weaken["end"]-weaken["start"]==(105 if enhanced else 90)
        assert c["targets"][0]["hearts"]
    health = [c["targets"][0]["after"]["Health"] for c in slash]
    assert health == ([206.6,203.2,203.2] if enhanced else [205.8,201.5,201.5])
    assert slash[2]["targets"][0]["countered"]
    assert [c["ownerAfter"]["Rage"] for c in slash]==[1,2,2]
    assert [c["ownerAfter"]["Energy"] for c in slash]==[6,12,12]
    miss=crescent[-1]
    assert miss["ownerBefore"]["Rage"]==1 and miss["ownerAfter"]["Rage"]==0
    assert miss["ownerBefore"]["Energy"]==miss["ownerAfter"]["Energy"]
    states=trace(replay,registry,actors,[],[SIRIUS,RAIGON],full_history_types=[SIRIUS,RAIGON])
    assert not states["unparsedWorldSnapshots"] and not states["unparsedActorEntries"]
    recharged=next(s["tick"] for s in states["samples"] if s["actor"]==miss["owner"][0] and s["tick"]>miss["release"] and s["fields"].get("Rage")=="1")
    expected=204 if saros else 240
    assert expected<=recharged-miss["release"]<=expected+1
    counts={}
    increments=[]
    for s in states["samples"]:
        if "AbilityCastCount" not in s["fields"]:continue
        actor=s["actor"];v=int(s["fields"]["AbilityCastCount"])
        if v!=counts.get(actor,0):
            increments.append((actor,s["tick"]))
        counts[actor]=v
    for c in cases:assert (c["owner"][0],c["release"]) in increments
    return dict(crescent=[dict(ability=c["ability"],release=c["release"],windup=c["windupTicks"],
                               targetTypes=c["targetTypes"],duration=c["expiration"]-c["release"]) for c in crescent],
                weakenedAndFortified=[c["release"] for c in slash[:2]],targetHealth=health,raigonHealth=raigonHealth,
                weakenTicks=slash[0]["weakens"][0]["end"]-slash[0]["weakens"][0]["start"],
                counter=slash[2]["release"],chargeRestored=recharged,rechargeTicks=recharged-miss["release"],
                castCountAdvancesOnRelease=len(cases))


def main(args):
    registry=Path((args.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients=sorted(args.run.glob("client-*"))
    rites=(args.run/"roster.txt").read_text().split(",")[1].split("+")[1:]
    rows=[inspect(next((client/"Battlerite/ClientReplays").glob("*.clientreplay")),registry,args.reader,args.actors,rites) for client in clients]
    assert len(rows)==4 and all(r==rows[0] for r in rows)
    result=rows[0]
    if args.charge:
        charge=json.loads(args.charge.read_bytes())["recordings"]
        comparable=[(r,c) for r in charge for c in r["intervals"] if
                    (398341013 in (c["equipped"] or []))==("SarosSlash" in rites)]
        referenceMs=round(result["rechargeTicks"]*1000/30)
        times=[(r,c) for r,c in comparable if not c["sunrise"] and abs(referenceMs-c["elapsedMs"])<=40]
        damage=240-result["raigonHealth"][0]
        hits=[(r,c) for r,c in comparable if any(abs(h["healthLoss"]-damage)<.01 for h in c["contacts"])]
        assert times and hits
        result["originalChargeReference"]=dict(gameplayVersions=sorted({r["version"] for r,_ in times}),
            observedReturnsWithin40ms=len(times),nativeRechargeMs=referenceMs,matchingHitHealthLoss=damage,
            observedHitsWithSameLoss=len(hits),exampleCharge=[times[0][0]["recording"],times[0][1]["release"],times[0][1]["restored"]],
            exampleHit=[hits[0][0]["recording"],hits[0][1]["release"]])
    with (clients[1]/"mixed-owner-slots.csv").open() as f:
        hotbar=[r for r in csv.DictReader(f) if r["hero"]=="210" and r["slot"]=="0"]
    assert {int(r["abilityType"]) for r in hotbar}==set(CRESCENTS.values())
    assert int(hotbar[-1]["abilityType"])==CRESCENTS[818600880]
    originals=json.loads(args.original.read_bytes())["recordings"]
    for event in result["crescent"]:
        candidates=[(r["recording"],c) for r in originals for c in r["cases"] if c["ability"]==event["ability"]
                    and c["expiration"] is not None and c["expiration"]-c["release"]==event["duration"]
                    and bool(c["targets"])==bool(event["targetTypes"])]
        assert candidates
        event["originalWithSameWindup"]=sum(c["windupTicks"]==event["windup"] for _,c in candidates)
        candidates.sort(key=lambda pair:pair[1]["windupTicks"]!=event["windup"])
        name,c=candidates[0]
        event["originalExample"]=dict(recording=name,tick=c["release"],windup=c["windupTicks"],targetTypes=c["targetTypes"])
    result.update(gameplayVersion=410,run=args.run.name,equipped=rites,clients=[c.name for c in clients],
                  hostSha256=(args.run/"host-sha256.txt").read_text().strip())
    args.output.write_text(json.dumps(result,indent=2)+"\n")
    print("Four client recordings agree on Crescent Strike, Weaken with Hearts, the Sunrise counter and Solar Energy recharge.")


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","original","output"):parser.add_argument(name,type=Path)
    parser.add_argument("--charge",type=Path)
    main(parser.parse_args())
