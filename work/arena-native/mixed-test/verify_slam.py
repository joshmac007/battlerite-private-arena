"""Verify Shield Slam using the incoming snapshots of each private match client."""
import argparse
import csv
import json
import math
import re
from pathlib import Path
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from cast_trace import trace
from replay_world import Coverage, snapshots, stock_types
from shield_dash_evidence import entity_id, state_fields

SLAM, TRAVEL, PUSH, SLOW, STUN = 414600496, 2036877811, 245740170, 2046833332, 34


def position(bits):
    return [round(bits.get(16)/100-300,2) for _ in range(2)]


def releases(recording,registry,through_tick=None):
    types=stock_types(registry)
    coverage=Coverage()
    events=[]
    seen=set()
    reached_end=False
    for _,tick,_,_,changes in snapshots(recording.read_bytes(),coverage,registry):
        if through_tick is not None and tick>through_tick:
            reached_end=True
            break
        for entity,gen,wire,entry in changes:
            if not wire or wire>=len(types) or (entity,gen) in seen:
                continue
            kind=types[wire]
            if kind==TRAVEL:
                f=state_fields(entry,(6,9,18,19),(12,10,"label",1,1,1,7,18,32,7,11,19,10,position,entity_id,entity_id,14,1,1))
                duration,target,owner,ability=7,14,15,16
            elif kind==PUSH:
                f=state_fields(entry,(3,5,10),(position,"label",1,7,18,7,19,entity_id,entity_id,14))
                duration,target,owner,ability=4,7,8,9
            elif kind in (SLOW,STUN):
                f=state_fields(entry,(2,4,9),("label",1,7,18,7,19,entity_id,entity_id,14))
                duration,target,owner,ability=3,6,7,8
            else:
                continue
            if ability not in f or types[f[ability]]!=SLAM:
                continue
            seen.add((entity,gen))
            events.append(dict(tick=tick,kind=kind,entity=(entity,gen),target=f[target],owner=f[owner],
                               seconds=f[duration]/100,endpoint=f.get(0 if kind==PUSH else 13)))
    if coverage.decoded!=coverage.snapshots or through_tick is not None and not reached_end:
        raise ValueError(f"Incomplete world coverage in {recording}")
    return events


def verify(run,registry,reader,retail_knockback=False):
    results=[]
    caster_cooldown=None
    cast_wire=stock_types(registry).index(SLAM)
    start=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",(run/"host.txt").read_text()).group(1))
    for client in sorted(run.glob("client-*")):
        rec,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
        events=releases(rec,registry,start+1050)
        travel=next(e for e in events if e["kind"]==TRAVEL and e["owner"]==(210,1))
        hit=next(e for e in events if e["kind"]==PUSH and e["owner"]==(210,1) and e["target"]==(212,1))
        slow=next(e for e in events if e["kind"]==SLOW and e["tick"]==hit["tick"] and e["owner"]==hit["owner"] and e["target"]==hit["target"])
        assert (travel["seconds"],hit["seconds"],slow["seconds"])==(.5,.6,2.5)
        assert travel["tick"]<hit["tick"]<=travel["tick"]+15
        samples=trace(rec,registry,reader,[travel["tick"],hit["tick"]],[1422481252,1463164578],window_only=True)
        if samples["unparsedActorEntries"]:raise ValueError(samples["unparsedActorEntries"])
        frames={(r["tick"],r["actor"]):r["fields"] for r in samples["samples"]}
        cast_ticks=[t for (t,actor),f in frames.items() if actor==210 and t<travel["tick"] and
                    f.get("CastingAbilityType")==str(cast_wire) and f.get("IsCasting")=="True"]
        assert cast_ticks,"private client never received the Shield Slam windup"
        def number(t,actor,key):
            return float(frames[t,actor][key])
        def pos(t,actor):
            return [number(t,actor,k) for k in ("x","y")]
        t=hit["tick"]
        damage=number(t-1,212,"Health")-number(t,212,"Health")
        cost=number(travel["tick"]-1,210,"Energy")-number(travel["tick"],210,"Energy")
        travel_by_tick=[math.dist(pos(t,212),pos(t+dt,212)) for dt in range(19)]
        displacement=travel_by_tick[-1]
        # Compare the complete flight, so the old constant-speed implementation
        # cannot pass by arriving at the same endpoint on the same tick.
        errors=[]
        for dt,measured in enumerate(travel_by_tick):
            x=dt/18
            expected=6*(2.5*x*(1-x)**2+3*x*x-2*x**3)
            errors.append(abs(measured-expected))
        if retail_knockback:
            assert max(errors)<.015,(client.name,travel_by_tick,max(errors))
        assert (damage,cost)==(12,25) and abs(displacement-6)<.015,(damage,cost,displacement)
        with (client/"mixed-owner-slots.csv").open() as file:
            dates={}
            for row in csv.DictReader(file):
                if row["viewer"]==row["hero"]=="210" and t<=int(row["tick"])<t+240 and row["abilityType"] in ("1546404495",str(SLAM)):
                    dates.setdefault(int(row["tick"]),{})[int(row["abilityType"])]=float(row["end"])
            if dates:
                caster_cooldown=next(d for d in dates.values() if len(d)==2 and d[SLAM]>0 and d[SLAM]==d[1546404495])
        results.append(dict(client=client.name,recording=rec.name,eventsScannedThroughTick=start+1050,firstCastFlag=min(cast_ticks),events=[travel,hit,slow],
                            energySpent=cost,damage=damage,knockback=displacement,
                            knockbackByTick=travel_by_tick,maximumCurveErrorUnits=max(errors)))
    assert len(results) in (4,6) and all(r["events"]==results[0]["events"] for r in results)
    assert caster_cooldown,"no shared owner cooldown observed"
    for r in results:r["observedOwnerCooldownEnds"]=caster_cooldown
    return results


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","registry","reader","output"):cli.add_argument(arg,type=Path)
    cli.add_argument("--retail-knockback",action="store_true",help="Require agreement with the fitted original movement curve on every push tick.")
    args=cli.parse_args()
    result=verify(args.run,args.registry,args.reader,args.retail_knockback)
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    print(f"All {len(result)} clients agree on the EX release, contact, damage, energy cost, knockback and fading snare.")
