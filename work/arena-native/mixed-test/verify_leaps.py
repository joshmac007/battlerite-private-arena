"""Verify Bakko's native Space and EX casts from each private client's recording."""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
import re
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from cast_trace import trace
from leap_evidence import BAKKO, scan
from replay_world import stock_types

BASE,EX,THORN=1353508382,1383890402,1463164578


def check_cast(cast,samples,wire):
    tick=cast["release"]
    ex=cast["ability"]==EX
    impact=tick+(23 if ex else 30)
    assert cast["removedTick"]-tick==(30 if ex else 37)
    expected={1092904491} if ex else {39,37}
    hits=[e for e in cast["landingEffects"] if e["target"]==(212,1)]
    assert {e["object"] for e in hits}==expected and all(e["tick"]==impact for e in hits)
    def frames(actor):
        return {r["tick"]:r["fields"] for r in samples if r["actor"]==actor}
    owner,target=frames(210),frames(212)
    assert any(tick-7<=t<tick and f.get("IsCasting")=="True" and f.get("CastingAbilityType")==str(wire)
               for t,f in owner.items())
    health_before=float(target[impact-1]["Health"])
    health_after=float(target[impact]["Health"])
    assert health_before-health_after==(8 if ex else 22),(health_before,health_after)
    if ex:
        assert hits[0]["removedTick"]-impact==66
    else:
        snare=next(e for e in hits if e["object"]==37)
        assert snare["factor"]==.3 and snare["duration"]==1 and snare["removedTick"]==impact+30
    def xy(t):
        return [float(owner[t][a]) for a in ("x","y")]
    origin,end=xy(tick),xy(impact)
    distance=math.dist(origin,end)
    end_error=math.dist(end,cast["endpoint"])
    assert end_error<.02,end_error
    cost=float(owner[tick-1]["Energy"])-float(owner[tick]["Energy"])
    gain=float(owner[impact]["Energy"])-float(owner[impact-1]["Energy"])
    assert cost==(25 if ex else 0) and gain==(0 if ex else 5),(cost,gain)
    return {"cast":cast,"impactTick":impact,"damage":health_before-health_after,"travel":distance,
            "energySpentAtRelease":cost,"energyGainedAtImpact":gain,
            "endpointDifference":end_error,"progress":[math.dist(origin,xy(t))/distance if distance>.02 else None
                for t in range(tick,impact+1)]}


def verify(run,registry,reader,index,game,host=None):
    types=stock_types(registry)
    begin=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",(run/"host.txt").read_text())[1])
    clients=[]
    owner_rows={}
    for client in sorted(run.glob("client-*")):
        rec,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
        history=scan(rec,registry,begin+1050)
        casts=[c for c in history["casts"] if c["owner"]==(210,1)]
        assert [c["ability"] for c in casts]==[BASE,EX],(client.name,casts)
        assert casts[1]["release"]-casts[0]["release"]>=270
        data=trace(rec,registry,reader,[c["release"]+k for c in casts for k in (0,20)],[BAKKO,THORN],window_only=True)
        assert not data["unparsedWorldSnapshots"] and not data["unparsedActorEntries"]
        checks=[check_cast(c,data["samples"],types.index(c["ability"])) for c in casts]
        with (client/"mixed-owner-slots.csv").open() as f:
            for row in csv.DictReader(f):
                if row["viewer"]!=row["hero"] or row["viewer"]!="210" or row["abilityType"]!=str(BASE):continue
                if row["slot"]!="2" or float(row["cooldown"])!=9:continue
                for c in casts:
                    if c["release"]<=int(row["tick"])<c["release"]+200 and float(row["end"])>0:
                        owner_rows[c["ability"]]=float(row["end"])
        with (client/"mixed-leap-height.csv").open() as f:
            heights={int(row["tick"]):float(row["height"]) for row in csv.DictReader(f)}
        presentation=[]
        for c in casts:
            start,end=c["release"],c["removedTick"]
            airborne=[h for t,h in heights.items() if start<=t<end]
            after=[(t,h) for t,h in sorted(heights.items()) if end<=t<=start+90]
            assert airborne and after
            ground=next((t for t,h in after if abs(h)<.01),None)
            presentation.append({"ability":c["ability"],"peakSampledModelHeight":max(airborne),
                                 "groundedAfterTravelAtTick":ground,"observedThroughTick":after[-1][0],
                                 "riseAndLandingObserved":max(airborne)>.5 and ground is not None})
        clients.append({"client":client.name,"recording":rec.name,"unparsedSnapshots":history["unparsedSnapshots"],
                        "checks":checks,"presentation":presentation})
    assert len(clients) in (4,6) and all(v["checks"]==clients[0]["checks"] for v in clients)
    assert set(owner_rows)=={BASE,EX} and owner_rows[EX]>owner_rows[BASE]
    references={}
    for filename,t in (("250728-063437.clientreplay",2990),("240724-045057.clientreplay",1171)):
        r=next(r for r in index if r["recording"]==filename)
        c=next(c for c in r["casts"] if c["release"]==t)
        check=next(check for check in clients[0]["checks"] if check["cast"]["ability"]==c["ability"])
        assert c["removedTick"]-t==check["cast"]["removedTick"]-check["cast"]["release"]
        assert c["landingEffects"] and all(e["tick"]-t==check["impactTick"]-check["cast"]["release"] for e in c["landingEffects"])
        reg=game/"Old"/str(r["gameplayVersion"])/"NetworkStructure.bin"
        original=trace(game/"Battlerite/ClientReplays"/filename,reg,reader,[t,t+20],[BAKKO],window_only=True)
        assert not original["unparsedWorldSnapshots"] and not original["unparsedActorEntries"]
        coordinates={s["tick"]-t:[float(s["fields"][k]) for k in ("x","y")] for s in original["samples"]
                     if [s["actor"],s["generation"]]==c["owner"] and "x" in s["fields"]}
        flight=len(check["progress"])-1
        distance=math.dist(coordinates[0],coordinates[flight])
        progress=[math.dist(coordinates[0],coordinates[k])/distance if k in coordinates else None for k in range(flight+1)]
        pairs=[(a,b) for a,b in zip(progress,check["progress"]) if a is not None and b is not None]
        references[c["ability"]]={"recording":filename,"version":r["gameplayVersion"],"map":r["map"],"cast":c,
            "distance":distance,"progress":progress,"comparedTravelTicks":len(pairs),
            "maxFractionalTravelDifference":max((abs(a-b) for a,b in pairs),default=None)}
    stamp=run/"host-sha256.txt"
    binary_hash=stamp.read_text().strip() if stamp.exists() else None
    if host is not None:
        supplied=hashlib.sha256(host.read_bytes()).hexdigest()
        if binary_hash and binary_hash!=supplied:raise ValueError("Host binary differs from launch digest")
        binary_hash=supplied
    return {"privateGameplayVersion":410,"privateMatch":run.name,"hostSha256":binary_hash,
            "privateRegistrySha256":hashlib.sha256(registry.read_bytes()).hexdigest(),
            "nativeOwnerCooldownDeadlines":owner_rows,"originalReferences":references,
            "clients":clients,"scope":"Normal and EX travel-object lifetime and landing-effect timing compared to original v409 hits. Health loss, target, cooldown and endpoint were checked on private v410. Original loadouts and positioning differ. Full ability parity remains unverified."}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("run","registry","reader","index","output"):parser.add_argument(name,type=Path)
    parser.add_argument("--game",type=Path,required=True,help="Original install with v409 recordings and registry.")
    parser.add_argument("--host",type=Path,help="Host executable used to launch the recorded session.")
    args=parser.parse_args()
    result=verify(args.run,args.registry,args.reader,json.loads(args.index.read_bytes()),args.game,args.host)
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    print(len(result["clients"]),"clients verified Valiant Leap and War Stomp through their native input bindings.")
