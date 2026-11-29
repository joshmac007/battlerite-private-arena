"""Check one native Space cast, its travel update, landing, and owner cooldown."""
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
from fireball_cast_timing import ashka_actor_fields
from replay_world import stock_wire


def check(client,registry,reader,actor_reader,fire_ward=False):
    replay,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
    objects,coverage=object_histories(replay,registry,reader,{46,400055458})
    cast,=[o for o in objects if o["type"]==46]
    wards=[o for o in objects if o["type"]==400055458]
    assert len(wards)==int(fire_ward)
    t,end=cast["tick"],cast["end"]
    first=cast["samples"][0]["fields"]
    assert entity(first["Owner"])==entity(first["Target"])==(212,1)
    assert int(first["AbilityType"])==stock_wire(registry,47) and float(first["Duration"])==.55
    updates=[s for s in cast["samples"][1:] if "TargetPosition" in s["fields"]]
    update,=updates
    assert update["tick"]==t+6 and "Direction" in update["fields"]
    endpoint=vector(update["fields"]["TargetPosition"])
    state=ashka_actor_fields(replay,{(i,212,1) for i in range(t-4,end+2)},registry,reader,window_only=True)
    for i in range(t-3,t):
        assert state[i,212,1][1]["IsCasting"]=="True" and int(state[i,212,1][1]["CastingAbilityType"])==stock_wire(registry,47)
    with (client/"mixed-state.csv").open() as f:
        viewer=int(next(r["owner"] for r in csv.DictReader(f) if r["round"]=="1"))
    assert int(state[t,212,1][1]["AbilityCastCount"])==(int(state[t-1,212,1][1]["AbilityCastCount"])+1)%1024
    if viewer==212:
        assert int(state[t-3,212,1][1]["LastClientCastCounter"])==(int(state[t-4,212,1][1]["LastClientCastCounter"])+1)%1024
    else:
        assert all("LastClientCastCounter" not in fields for _,fields in state.values())
    for i in range(t,end+1):
        flags=state[i,212,1][1]
        assert all(flags[key]==str(i<end) for key in ("IsTravelling","IsImmaterial","IsUnHitable"))
    actors=trace(replay,registry,actor_reader,[t,end],[1,1422481252],window_only=True)
    assert not actors["unparsedActorEntries"] and not actors["unparsedWorldSnapshots"]
    fields={(r["tick"],r["actor"]):r["fields"] for r in actors["samples"]}
    def pos(i):
        return [float(fields[i,212][k]) for k in ("x","y")]
    start=pos(t)
    assert all(math.dist(pos(i),start)<.02 for i in range(t,t+6))
    assert math.dist(start,endpoint)>3.8 and math.dist(pos(end),endpoint)<.03
    assert float(fields[end-1,210]["Health"])-float(fields[end,210]["Health"])==10
    assert float(fields[end,212]["Energy"])-float(fields[end-1,212]["Energy"])==5
    summary={"release":t,"destinationLocked":t+6,"land":end,"initial":start,"endpoint":endpoint,"landingPosition":pos(end),
             "damage":10,"energyGain":5,"unparsedSnapshots":dict(coverage.failures)}
    if fire_ward:
        ward,=wards
        initial=ward["samples"][0]["fields"]
        assert ward["tick"]==end and ward["end"]==end+90
        assert entity(initial["Owner"])==entity(initial["Target"])==(212,1)
        assert float(initial["Duration"])==3 and int(initial["AbilityType"])==stock_wire(registry,47)
        amount=ashka_actor_fields(replay,{(i,212,1) for i in (end-1,end,end+89,end+90)},registry,reader,window_only=True)
        assert [float(amount[i,212,1][1]["Shield"]) for i in (end-1,end,end+89,end+90)]==[0,16,16,0]
        seconds=float(update["fields"]["Duration"])
        assert .40<=seconds<.55 and 0<=(end-update["tick"])/30-seconds<.044
        equipped=next(r["equippedBattlerites"] for r in actors["samples"] if r["actor"]==212 and r["tick"]==end)
        assert equipped==[1357081579],equipped
        summary.update(wardStart=ward["tick"],wardEnd=ward["end"],landingShield=16,retargetDuration=seconds)
    view=None
    model=client/"ashka-native-model.csv"
    if model.exists():
        with model.open() as f:
            clips=sorted({clip for r in csv.DictReader(f) if t-3<=int(r["tick"])<=end+3 and int(r["renderers"])>0
                          for clip in r["clips"].split("|") if clip})
        with (client/"mixed-owner-slots.csv").open() as f:
            deadlines=[float(r["end"]) for r in csv.DictReader(f) if r["viewer"]==r["hero"]=="212" and r["slot"]=="2"
                       and int(r["abilityType"])==47 and t<=int(r["tick"])<=end+100]
        assert any(abs(x-float(first["ServerCreateTime"])-9)<.12 for x in deadlines),deadlines
        with (client/"searing-particles.csv").open() as f:
            effects=sorted({r["object"] for r in csv.DictReader(f) if t-3<=int(r["tick"])<=end+8})
        view={"ownerCooldownDeadlines":sorted(set(deadlines)),"renderedClipsInCastWindow":clips,"activeParticleObjectsNearCaster":effects}
    return {"client":client.name,"viewer":viewer,"replay":replay.name,"observed":summary,"ownerView":view}


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("run","reader","actor_reader","output"):p.add_argument(key,type=Path)
    a=p.parse_args()
    registry=Path((a.run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    loadout=(a.run/"roster.txt").read_text().split(",")[2]
    ward="FireWard" in loadout.split("+")
    rows=[check(c,registry,a.reader,a.actor_reader,ward) for c in sorted(a.run.glob("client-*"))]
    assert len(rows)==4 and all(r["observed"]==rows[0]["observed"] for r in rows)
    assert sum(r["ownerView"] is not None for r in rows)==1
    out={"gameplayVersion":410,"run":a.run.name,"scope":"Short native-client encounter on one PC.","loadout":loadout,
         "hostSha256":(a.run/"host-sha256.txt").read_text().strip(),"clients":rows}
    a.output.write_text(json.dumps(out,indent=2)+"\n",encoding="utf8")
    print(rows[0]["observed"])
