"""Compare Fire Storm from independent Battlerite client replays with versioned original events."""
import argparse
from collections import Counter
import csv
import hashlib
import json
import math
from pathlib import Path
import re
import sys
import zipfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity,profile
from cast_trace import trace
from compare_fireball import vector
from fire_storm_evidence import study
from fireball_cast_timing import ashka_actor_fields
from projectile_encounters import encounters
from replay_world import stock_wire
from verify_fireball import FIREBALL, MAP
from verify_mixed import verify

HEAT,WILDFIRE=97984982,1057094168
LOADOUTS={5:(),1359088453:(WILDFIRE,),1755790702:(HEAT,),1373406035:(HEAT,WILDFIRE)}


def check(client,registry,reader,actor_reader,through,reference,curved_push,flight_clock=False,heat_transition=False):
    replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
    header={"file":str(replay),"version":410,"map":MAP,"matchType":"PRIVATE","championIds":[1,1422481252,1937802518,1463164578]}
    ability=reference["ability"]
    count=len(reference["bolts"])
    duration=float(reference["samples"][0]["fields"]["Duration"])
    manifest=profile((header,registry,reader,{1:{ability:reference["type"],**FIREBALL}}))
    assert not manifest["unparsedSnapshots"] and not manifest["unparsedObjectStates"]
    manifest["releases"]=[e for e in manifest["releases"] if e["tick"]<through and e["owner"]==(212,1)]
    observed=[(e["tick"],e["ability"]) for e in manifest["releases"]]
    assert [ability for _,ability in observed]==[ability,2031258179],(
        f"{client.name} expected Ashka to release Fire Storm then Fireball before tick {through}, observed {observed}")
    fireballs=encounters(header,manifest,FIREBALL,registry,reader,actor_reader)["casts"]
    full=study(header,manifest,registry,reader,fireballs,actor_reader)
    cast,=full["casts"]
    assert sorted(cast["equippedBattlerites"])==sorted(LOADOUTS[ability]) and cast["target"]==(212,1)
    release=cast["tick"]
    offsets=[b["tick"]-release for b in cast["bolts"]]
    assert offsets==[b["tick"]-reference["tick"] for b in reference["bolts"]]
    assert cast["end"]-release==reference["end"]-reference["tick"]
    keys={(t,212,1) for t in range(release-28,cast["end"]+2)}
    cast_fields=ashka_actor_fields(replay,keys,registry,reader,window_only=True)
    state={t:cast_fields[t,212,1][1] for t,_,_ in keys}
    with (client/"mixed-state.csv").open() as f:
        viewer=int(next(row["owner"] for row in csv.DictReader(f) if int(row["round"])==1))
    wire=str(stock_wire(registry,ability))
    assert all(state[t]["CastingAbilityType"]==wire for t in range(release-27,release+6))
    before=int(state[release-1]["AbilityCastCount"])
    after=int(state[release]["AbilityCastCount"])
    assert after==(before+1)%1024
    view={"actor":viewer,"observedCastCountAtRelease":after,"ownerCommandCounter":None}
    if viewer==212:
        old=int(state[release-28]["LastClientCastCounter"])
        pressed=int(state[release-27]["LastClientCastCounter"])
        assert pressed==(old+1)%1024 and int(state[release]["LastClientCastCounter"])==pressed
        view["ownerCommandCounter"]=pressed
    else:
        assert all("LastClientCastCounter" not in f for f in state.values())
    assert state[release-28]["IsCasting"]=="False"
    assert all(state[t]["CastingAbilityIsCasting"]=="True" for t in range(release-27,release))
    assert all(state[t]["IsPostCasting"]=="True" for t in range(release,release+6))
    assert state[release+6]["IsPostCasting"]=="False"
    for t in range(release,cast["end"]):
        assert entity(state[t]["ChannelObject"])==tuple(cast["entity"])
        assert abs(float(state[t]["ChannelPercent"])-(t-release)/(30*duration))<.006
    assert entity(state[cast["end"]]["ChannelObject"])==(0,0) and float(state[cast["end"]]["ChannelPercent"])==0
    impacts=[]
    ignites=[]
    endpoints={}
    for bolt in cast["bolts"]:
        assert bolt["terminalTarget"]==(210,1) and bolt["samples"][0]["fields"]["Range"]=="9"
        burn,=[e for e in bolt["effectsAtRemoval"] if e["type"]==26]
        push,=[e for e in bolt["effectsAtRemoval"] if e["type"]==39]
        assert burn["samples"][0]["fields"]["Duration"]=="4.5" and push["samples"][0]["fields"]["Duration"]=="0.11"
        assert "TargetPosition" in push["samples"][0]["fields"] and push["end"]-push["tick"]==4
        impacts.append(bolt["end"])
        endpoints[bolt["end"]]=vector(push["samples"][0]["fields"]["TargetPosition"])
        ignites.append(burn)
    ball,=fireballs
    assert tuple(ball["target"])==(210,1)
    health=trace(replay,registry,actor_reader,[release-27,cast["end"],*range(release,ball["end"],35),*impacts,ball["end"]],header["championIds"],window_only=True)
    assert not health["unparsedWorldSnapshots"] and not health["unparsedActorEntries"]
    fields={(r["tick"],r["actor"]):r["fields"] for r in health["samples"]}
    motion={}
    if HEAT in LOADOUTS[ability]:
        def observed_speed(tick):
            positions=[tuple(float(fields[t,212][key]) for key in ("x","y")) for t in (tick-1,tick)]
            return math.dist(*positions)*30
        motion["transition"]=[{"age":age,"speed":observed_speed(release+age)} for age in range(-5,7)]
        if heat_transition:
            for age,expected in enumerate((1.125,.5625,.5625,.5625,.84375,1.125),start=1):
                assert abs(observed_speed(release+age)-expected)<.06,(client.name,age,observed_speed(release+age),expected)
            assert all(float(state[t]["MovementSpeed"])==1.12 for t in range(release,cast["end"]))
            assert all(float(state[t]["MovementSpeed"])==3.75 for t in (release-1,cast["end"]))
            motion["nativeChannelSpeed"]=float(state[release]["MovementSpeed"])
        for phase,first,last,expected in (("windup",release-18,release-1,1.875),("channel",release+6,cast["end"]-2,1.125)):
            speeds=[observed_speed(tick) for tick in range(first,last+1)]
            close=sum(abs(speed-expected)<.06 for speed in speeds)
            assert close>=len(speeds)*.75,(client.name,phase,expected,speeds)
            motion[phase]={"first":first,"last":last,"expectedUnitsPerSecond":expected,"speeds":speeds,
                           "ticksWithinTolerance":close,"observedDistance":sum(speeds)/30}
    damage=[]
    push_motion=[]
    for when,endpoint in endpoints.items():
        origin=[float(fields[when,210][key]) for key in ("x","y")]
        errors=[]
        for age in range(1,5):
            t=min(1,age/(30*.11))
            fraction=t*(2.5+t*(-2+.5*t)) if curved_push else age/4
            expected=[a+(b-a)*fraction for a,b in zip(origin,endpoint)]
            actual=[float(fields[when+age,210][key]) for key in ("x","y")]
            errors.append(math.dist(expected,actual))
        if curved_push:assert max(errors)<.025,(when,errors)
        push_motion.append({"impact":when,"origin":origin,"endpoint":endpoint,"positionErrorsByTick":errors})
    for when,amount in zip([*impacts,ball["end"]],[16]*count+[15],strict=True):
        lost=float(fields[when-1,210]["Health"])-float(fields[when,210]["Health"])
        gain=float(fields[when,212]["Energy"])-float(fields[when-1,212]["Energy"])
        assert lost==amount and gain==6,(
            f"{client.name} tick {when}: expected {amount} damage and 6 energy, observed {lost} and {gain}")
        damage.append({"tick":when,"directHealthLoss":lost,"energyGain":gain})
    refreshed,=full["fireballHitsDuringObservedIgnite"]
    assert refreshed["replacementNamedInRemoval"] and refreshed["fireballTerminalTick"]==ball["end"]
    final,=[s for s in full["completeIgniteDurations"] if s["entity"]==refreshed["replacementNamedInRemoval"]]
    links=[]
    for old,new in zip(ignites,[*ignites[1:],final],strict=True):
        successor=old["removal"][236468642][1]
        assert list(successor)==new["entity"] and old["end"]==new.get("start",new.get("tick"))
        links.append({"tick":old["end"],"old":old["entity"],"new":successor})
    pulses=final["observedHealthChanges"]
    assert [p["age"] for p in pulses]==[1,45,90,135] and all(p["change"]==-2 for p in pulses)
    expected_hp=260
    preceding_pulses=[s["tick"]+age for s in ignites for age in (1,45,90,135) if s["tick"]+age<s["end"]]
    for t in range(release,ball["end"]+1):
        expected_hp-=16*impacts.count(t)+2*preceding_pulses.count(t)+(15 if t==ball["end"] else 0)
        assert float(fields[t,210]["Health"])==expected_hp,(client.name,t,expected_hp,fields[t,210]["Health"])
    assert pulses[-1]["after"]==expected_hp-8
    elapsed=[]
    if flight_clock:
        for missile in [*cast["bolts"],ball]:
            # Components without a terminal target may use a different removal layout.
            started=missile["millis"] if "millis" in missile else missile["worldMillis"]
            age=(missile["endMillis"]-started)/1000
            tag,encoded=missile["removal"][-845891075]
            assert tag==4 and abs(encoded-age)<.002,(client.name,missile["tick"],encoded,age)
            elapsed.append({"release":missile["tick"],"end":missile["end"],"recordedSeconds":encoded,"elapsedSeconds":age})
    receipt={"motion":motion,"flightClocks":elapsed,"ability":ability,"rites":cast["equippedBattlerites"],"release":release,"channelEnd":cast["end"],"firstCastingFlag":release-27,"postCastClear":release+6,
             "nativeChannelProgressSamples":cast["end"]-release,"boltOffsets":offsets,"impacts":damage,
             "replacementLinks":links,"preRefreshIgnitePulses":preceding_pulses,"lastIgnitePulses":pulses,"allProjectilesHitTarget":[210,1],"knockbackMotion":push_motion}
    capture=client/"ashka-native-model.csv"
    owner=None
    if capture.is_file():
        with capture.open() as f:
            rows=[r for r in csv.DictReader(f) if int(r["renderers"])>0 and r["root"].startswith("Igniter_")
                  and "Igniter_Firestorm_Base_Exec" in r["clips"].split("|") and release-27<=int(r["tick"])<=cast["end"]]
        clips=sorted({clip for r in rows for clip in r["clips"].split("|") if "firestorm" in clip.lower()})
        assert "Igniter_Firestorm_Base_Exec" in clips,clips
        moving_clips=sorted({clip for r in rows for clip in r["clips"].split("|") if clip.startswith(("Igniter_Strafe","Igniter_Run"))})
        if HEAT in LOADOUTS[ability]:assert moving_clips
        with (client/"mixed-owner-slots.csv").open() as f:
            deadlines={float(r["end"]) for r in csv.DictReader(f) if r["viewer"]==r["hero"]=="212" and r["slot"]=="1"
                       and r["abilityType"]==str(ability) and release<=int(r["tick"])<through}
        assert any(abs(end-cast["millis"]/1000-7)<.12 for end in deadlines),deadlines
        owner={"renderedClips":clips,"concurrentLocomotionClips":moving_clips,"nativeM2Deadlines":sorted(deadlines)}
    return {"client":client.name,"replay":replay.name,"combat":receipt,"view":view,"owner":owner}


def main():
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("run","reader","actor_reader","reference","output"):cli.add_argument(key,type=Path)
    cli.add_argument("--zip",type=Path)
    cli.add_argument("--complete-match",action="store_true")
    cli.add_argument("--curved-push",action="store_true",help="Verify the shipped knockback against the original fitted curve at each private tick.")
    cli.add_argument("--flight-clock",action="store_true")
    cli.add_argument("--heat-transition",action="store_true",help="Check Heat's replicated speed and six recovery movement intervals.")
    a=cli.parse_args()
    roster=(a.run/"roster.txt").read_text().strip().split(",")
    rites=roster[2].split("+")[1:]
    ability,=[a for a,ids in LOADOUTS.items() if sorted(ids)==sorted({"Heat":HEAT,"Wildfire":WILDFIRE}[name] for name in rites)]
    count=4 if WILDFIRE in LOADOUTS[ability] else 3
    measured=[(r,c) for r in json.loads(a.reference.read_bytes())["recordings"] for c in r["casts"]
              if c["ability"]==ability and c["end"] is not None and len(c["bolts"])==count]
    def schedule(c):
        return (c["end"]-c["tick"],tuple(b["tick"]-c["tick"] for b in c["bolts"]))
    clocks=Counter(schedule(c) for _,c in measured)
    dominant,matching=clocks.most_common(1)[0]
    assert matching>len(measured)/2,clocks
    source,ref=next((r,c) for r,c in measured if schedule(c)==dominant)
    client_root=Path((a.run/"guest-source.txt").read_text())
    fight=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",(a.run/"host.txt").read_text())[1])
    clients=[check(c,client_root/"Battlerite/NetworkStructure.bin",a.reader,a.actor_reader,fight+970,ref,a.curved_push,a.flight_clock,a.heat_transition)
             for c in sorted(a.run.glob("client-*"))]
    assert len(clients) in (4,6) and all(c["combat"]==clients[0]["combat"] for c in clients)
    assert len([c for c in clients if c["owner"]])==1
    host=(a.run/"host-sha256.txt").read_text().strip()
    report={"gameplayVersion":410,"match":a.run.name,"roster":roster,"hostSha256":host,"clients":clients,
            "originalChannel":{"entity":ref["entity"],"recording":source["recording"],"gameplayVersion":source["version"],
                               "matchingCompleteSchedules":matching,"observedCompleteSchedules":len(measured),
                               "otherCompleteSchedules":[{"endOffset":key[0],"boltOffsets":key[1],"casts":n} for key,n in clocks.items() if key!=dominant],
                               "ability":ability,"tick":ref["tick"],"end":ref["end"],"boltOffsets":[b["tick"]-ref["tick"] for b in ref["bolts"]]},
            "scope":"Independent native clients on one PC. Compared the most frequent full original bolt schedule for this loadout. The private encounter uses a separate Bakko target; motions and impacts are measured on each client."}
    if a.zip:
        with zipfile.ZipFile(a.zip) as z:
            assert z.testzip() is None and hashlib.sha256(z.read("kit/MixedArenaHost.exe")).hexdigest()==host
        assert hashlib.sha256((client_root.parent/"server/MixedArenaHost.exe").read_bytes()).hexdigest()==host
        report["zipSha256"]=hashlib.sha256(a.zip.read_bytes()).hexdigest()
    if a.complete_match:report["completeMatch"]=verify(a.run)
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(a.run.name,len(clients),"native clients confirmed the Fire Storm channel, all refresh links, final health and energy")


if __name__=="__main__":main()
