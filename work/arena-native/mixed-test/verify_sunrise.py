"""Verify a native guest's Sunrise intercept, retargeted teleport, health and owner cooldown."""
import argparse
import csv
import json
import math
from pathlib import Path
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories,trace
from compare_fireball import vector
from compare_intervene import DASH,SIRIUS,SUNRISE_TRANCE,SUNRISE_FLY,PENITENCE,PUSH
from owner_changes import changes
from replay_world import stock_wire


def inspect(client,registry,args):
    replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
    travel,throw,image=629318720,780270201,1542592337
    kinds={DASH,SUNRISE_TRANCE,SUNRISE_FLY,7318554,PENITENCE,PUSH}
    if args.mirror:kinds.update((travel,throw,image))
    objs,_=object_histories(replay,registry,args.object_reader,kinds,all_fields=True)
    def one(kind):
        obj,=[o for o in objs if o["type"]==kind]
        return obj
    hammer,dash,trance,flight=map(one,(7318554,DASH,SUNRISE_TRANCE,SUNRISE_FLY))
    trigger,heal=flight["tick"],flight["end"]
    assert trance["tick"]<dash["tick"]<trigger and trance["end"]==dash["end"]==trigger
    assert not any(o["type"] in (PENITENCE,PUSH) for o in objs)
    for o in (trance,flight):
        fields=o["samples"][0]["fields"]
        assert entity(fields["Owner"])==entity(fields["Target"])==(212,1) and int(fields["AbilityType"])==stock_wire(registry,812246817)
    early=vector(flight["samples"][0]["fields"]["TargetPosition"])
    update=next(s for s in flight["samples"] if s["tick"]>trigger+2 and "TargetPosition" in s["fields"])
    target=vector(update["fields"]["TargetPosition"])
    assert update["tick"]==trigger+21 and math.dist(early,target)>1.9
    actors=trace(replay,registry,args.actor_reader,[hammer["tick"],trigger,heal],[SIRIUS,1496688063 if args.mirror else 1422481252],window_only=True)
    assert not actors["unparsedActorEntries"] and not actors["unparsedWorldSnapshots"]
    states={s["tick"]:s["fields"] for s in actors["samples"] if s["actor"]==212}
    wounded=float(states[hammer["tick"]]["Health"])
    assert float(states[hammer["tick"]-1]["Health"])-wounded==20
    land=next(t for t in range(trigger,heal+1) if states[t]["IsUnHitable"]=="False")
    assert land==heal-6
    origin=vector_at(states[trigger])
    for t in range(trigger,heal+1):
        f=states[t]
        assert float(f["Energy"])==5 and float(f["Health"])==wounded+(12 if t==heal else 0)
        assert f["IsTravelling"]==str(t<heal) and f["IsUnHitable"]==f["IsImmaterial"]==str(t<land)
        if t<=trigger+21:assert math.dist(origin,vector_at(f))<.02
        if t>=land and not (args.occupied or args.mirror):assert math.dist(target,vector_at(f))<.02
    contact={}
    if args.mirror:
        move,toss,clone=map(one,(travel,throw,image))
        assert move["end"]==toss["tick"] and toss["end"]==clone["tick"]==toss["tick"]+1
        assert clone["end"]-clone["tick"]==120 and clone["tick"]<land<clone["end"]
        for obj in (move,toss,clone):
            first=obj["samples"][0]["fields"]
            assert entity(first["Owner"])==(214,1) and int(first["AbilityType"])==stock_wire(registry,646180756)
        fields=clone["samples"][0]["fields"]
        assert float(fields["Health"])==30 and float(fields["Duration"])==4 and entity(fields["Target"])==(214,1)
        at=vector(fields["Position"])
        assert at==vector(fields["LastPosition"])==vector(fields["SpawnPosition"])==vector(move["samples"][0]["fields"]["StartPosition"])
        zander=next(s["fields"] for s in actors["samples"] if s["actor"]==214 and s["tick"]==land)
        assert math.dist(vector_at(zander),at)>3 and math.dist(at,target)<1.1
        before=math.dist(at,target);after=math.dist(at,vector_at(states[land+1]))
        assert after>before+.1 and math.dist(target,vector_at(states[heal]))<math.dist(target,vector_at(states[land+1]))
        contact={"zanderTravel":move["tick"],"imageSpawn":clone["tick"],"imageRemoval":clone["end"],"imagePosition":at,
                 "zanderAtSiriusLanding":vector_at(zander),"siriusAfterSeparation":vector_at(states[land+1])}
        with (client/"mixed-owner-slots.csv").open() as stream:
            bindings=[r for r in csv.DictReader(stream) if r["viewer"]==r["hero"]=="214" and r["slot"]=="2"]
        if bindings:
            assert all(int(r["abilityType"])==646180756 and float(r["cooldown"])==9 for r in bindings)
            with (client/"mixed-children.csv").open() as stream:
                child,={(int(r["child"]),int(r["generation"])) for r in csv.DictReader(stream)
                        if r["owner"]==r["actor"]=="214" and r["field"]=="AbilityStateSystem"}
            release=move["tick"];history=changes(replay,registry,args.owner_reader,child,release-1,release+2)
            assert not history["unparsedSnapshots"]
            deadline,=[float(a["fields"]["CooldownEndTime"]) for e in history["events"] if e["tick"]==release
                       for a in e["abilities"] if a["type"]==646180756]
            assert abs(deadline-float(move["samples"][0]["fields"]["ServerCreateTime"])-9)<.1
        contact["zanderOwnerCooldownChecked"]=bool(bindings)
    if args.occupied:
        bakko={s["tick"]:vector_at(s["fields"]) for s in actors["samples"] if s["actor"]==214 and "x" in s["fields"]}
        before=bakko[land-1]
        assert math.dist(before,target)<.5
        for tick in (land,land+1):
            caster=vector_at(states[tick])
            if tick>land:assert math.dist(caster,bakko[tick])>math.dist(vector_at(states[tick-1]),bakko[tick-1])
            assert math.dist(target,caster)>.15 and math.dist(before,bakko[tick])>.15
            assert sum((caster[i]-target[i])*(bakko[tick][i]-before[i]) for i in range(2))<0
        assert math.dist(target,vector_at(states[heal]))<math.dist(target,vector_at(states[heal-1]))
        contact={"bakkoBeforeLanding":before,"siriusAfterSeparation":vector_at(states[land+1]),
                 "bakkoAfterSeparation":bakko[land+1],"siriusOnHeal":vector_at(states[heal])}
    with (client/"mixed-children.csv").open() as stream:
        children={(int(r["child"]),int(r["generation"])) for r in csv.DictReader(stream) if r["owner"]==r["actor"]=="212" and r["field"]=="AbilityStateSystem"}
    if children:
        child,=children
        data=changes(replay,registry,args.owner_reader,child,trance["tick"]-1,heal+2)
        assert not data["unparsedSnapshots"] and all("error" not in e for e in data["events"])
        (tick,deadline),=[(e["tick"],float(r["fields"]["CooldownEndTime"])) for e in data["events"] for r in e["abilities"]
                           if r["type"]==812246817 and "CooldownEndTime" in r["fields"]]
        assert tick==trance["tick"] and abs(deadline-float(trance["samples"][0]["fields"]["ServerCreateTime"])-9)<.1
    return {"client":client.name,"ownerCooldownChecked":bool(children),"stance":trance["tick"],"intercept":trigger,"land":land,
            "heal":heal,"healing":12,"originalDestination":early,"revisedDestination":target,**contact}


def vector_at(state):
    return [float(state["x"]),float(state["y"])]


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","object_reader","actor_reader","owner_reader","output"):parser.add_argument(arg,type=Path)
    mode=parser.add_mutually_exclusive_group()
    mode.add_argument("--occupied",action="store_true",help="Verify both Sirius and Bakko moved away from an occupied landing point.")
    mode.add_argument("--mirror",action="store_true",help="Verify Zander's spawned image and its collision with Sirius.")
    args=parser.parse_args();registry=Path((args.run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    clients=[inspect(c,registry,args) for c in sorted(args.run.glob("client-*"))]
    assert len(clients)==4 and sum(c["ownerCooldownChecked"] for c in clients)==1
    assert all(all(c[k]==clients[0][k] for k in c if k not in ("client","ownerCooldownChecked","zanderOwnerCooldownChecked")) for c in clients)
    if args.mirror:assert sum(c["zanderOwnerCooldownChecked"] for c in clients)==1
    report={"gameplayVersion":410,"scope":"Four native private clients on one PC. Ulric wounded Sirius then used Intervene into Sunrise. Sirius changed aim before departing.",
            "run":args.run.name,"hostSha256":(args.run/"host-sha256.txt").read_text().strip(),"clients":clients}
    if args.occupied:report["scope"]+=" Sirius landed next to Bakko. Both players' positions were checked through recovery."
    if args.mirror:report["scope"]+=" Zander used Space and left his 30-health image at takeoff. Sirius landed beside the image while Zander was away."
    args.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(clients[0])
