"""Compare the private EX volley with original dummy hits along the recorded caster paths."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import tempfile

from cast_trace import trace
from compare_dire_thorns import BARRAGE, profile
from replay_world import stock_wire


def flight_comparisons(bolts, starts, hits, fixture):
    poses={int(t):(float(x),float(y)) for t,_,_,x,y,_,_ in fixture}
    results=[]
    for bolt, event, hit in zip(bolts,starts,hits,strict=True):
        _,age,x,y,dx,dy,speed,radius=event
        x,y,dx,dy,speed,radius=map(float,(x,y,dx,dy,speed,radius))
        age=int(age)
        clock_seconds=(bolt["removedWorldMillis"]-bolt["worldMillis"])/1000
        tick_seconds=(bolt["removedTick"]-bolt["tick"])/30
        impact_age=bolt["removedTick"]-bolt["tick"]+bolt["fromChannel"]
        tx,ty=poses[impact_age]
        # Distance to the swept segment. Endpoint distance alone can miss a bolt
        # that has already passed the target centre during the impact tick.
        def clearance(elapsed):
            along=max(0,min(elapsed*speed,(tx-x)*dx+(ty-y)*dy))
            return math.hypot(x+along*dx-tx,y+along*dy-ty)-(.6+radius)
        results.append({"spawnOffset":age,"originalImpactOffset":impact_age,"privateImpactOffset":hit[0],
                        "privateLaunchPosition":[x,y],"originalLaunchPosition":bolt["start"],
                        "launchPositionDifference":math.dist([x,y],bolt["start"]),
                        "originalTargetAtImpact":[tx,ty],"originalElapsedSeconds":clock_seconds,
                        "nominalElapsedSeconds":tick_seconds,
                        "clearanceAtOriginalImpactUsingOriginalClock":clearance(clock_seconds),
                        "clearanceAtOriginalImpactUsingPrivateClock":clearance(tick_seconds)})
    return results


def target_health_comparison(initial, release, victim, health, private_hits):
    """Compare reconstructed health on ticks where either recording reports a change."""
    first_difference = None
    retail_hp = private_hp = initial
    private_changes = dict(private_hits)
    for tick in sorted(set(health) | private_changes.keys()):
        if tick < release:
            continue
        retail_hp = health.get(tick, retail_hp)
        private_hp = private_changes.get(tick, private_hp)
        if retail_hp != private_hp:
            first_difference = {"tick": tick, "fromRelease": tick-release, "actor": victim,
                                "field": "Health", "original": retail_hp, "private": private_hp}
            break
    return first_difference


def compare(header,game,reader,runner):
    path=Path(header["file"])
    registry=game/"Old/409/NetworkStructure.bin"
    ability_wire=str(stock_wire(registry,BARRAGE))
    history=profile(path,registry,barrage=True)
    for c in history["casts"]:
        start=c["tick"]
        targets={e["target"] for e in c["barbs"]}
        if len(targets)!=1:raise ValueError("Expected one recorded dummy")
        target=targets.pop()
        end=start+158
        actors=trace(path,registry,reader,[*range(18,end,50),end],[1463164578,402645651],window_only=True)
        if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:raise ValueError("Incomplete actor states")
        states={c["owner"]:{},target:{}}
        by_tick={}
        for row in actors["samples"]:
            key=(row["actor"],row["generation"])
            if key in states:by_tick.setdefault(row["tick"],[]).append((key,row["fields"]))
        fixture=[]
        headings={b["tick"]:b["heading"] for b in c["bolts"]}
        flags=[r["tick"] for r in actors["samples"] if (r["actor"],r["generation"])==c["owner"]
               and start-19<=r["tick"]<=start and r["fields"].get("IsCasting")=="True"
               and r["fields"].get("CastingAbilityType")==ability_wire]
        health,energy={},{}
        for tick in range(end+1):
            for key,f in by_tick.get(tick,[]):
                states[key].update(f)
                if key==target and "Health" in f:health[tick]=float(f["Health"])
                if key==c["owner"] and "Energy" in f:energy[tick]=float(f["Energy"])
            if tick<start-17:continue
            x,y=(states[c["owner"]][k] for k in ("x","y"))
            dx,dy=(states[target][k] for k in ("x","y"))
            fixture.append([tick-start,x,y,dx,dy,*headings.get(tick,[0,0])])
        _,cx,cy,tx,ty,_,_=next(p for p in fixture if p[0]==0)
        c["setup"]={"originalCasterAtRelease":[float(cx),float(cy)],"originalTarget":target,
                    "originalTargetAtRelease":[float(tx),float(ty)],"originalGateState":None,
                    "firstObservedOriginalCastFlag":min(flags,default=None),"privateInputOffset":-18,
                    "firstActionableOriginalTick":None}
        initialHp=health[max(t for t in health if t<start)]
        if initialHp!=60:raise ValueError("Expected a full-health retail dummy")
        with tempfile.TemporaryDirectory() as temp:
            tsv=Path(temp)/"poses.tsv"
            tsv.write_text("\n".join("\t".join(map(str,row)) for row in fixture))
            args=[str(runner.resolve()),str(game),"--original-barrage",str(tsv)]
            if c["equippedBattlerites"] and 2096305174 in c["equippedBattlerites"]:
                args.append("--stems")
            raw=subprocess.check_output(args,text=True)
        events=[line.split() for line in raw.splitlines()]
        launches=[v for v in events if v[0]=="shot"]
        shots=[int(v[1]) for v in launches]
        hits=[(int(v[1]),int(v[2])) for v in events if v[0]=="hit"]
        drains=[(int(v[1]),float(v[2])) for v in events if v[0]=="drain"]
        stock=[]
        for b in c["bolts"]:
            t=b["removedTick"]
            if b["removalFields"][-2094430326][1]!=target:raise ValueError("Original bolt victim differs")
            stock.append((t-start,health[t]))
        first_health=target_health_comparison(initialHp,start,target,health,[(start+t,hp) for t,hp in hits+drains])
        final_bolt=c["bolts"][-1]
        last_hp=stock[-1][1]
        later=[]
        for t,hp in sorted(health.items()):
            if final_bolt["removedTick"]<t<=end and hp!=last_hp:
                later.append({"fromRelease":t-start,"afterLastImpact":t-final_bolt["removedTick"],
                              "loss":last_hp-hp,"remainingHealth":hp})
                last_hp=hp
        c["comparison"]={"originalShots":[b["fromChannel"] for b in c["bolts"]],"privateShots":shots,
            "originalImpactAndHealth":stock,"privateImpactAndHealth":hits,"originalChannelEnd":c["removedTick"]-start,
            "privateChannelEnd":next(int(v[1]) for v in events if v[0]=="end"),
            "privatePeriodicDamageAndHealth":drains,"originalLaterTargetHealthChanges":later,
            "firstTargetHealthDivergence":first_health,
            "originalParasiticStemsEquipped":None if c["equippedBattlerites"] is None else 2096305174 in c["equippedBattlerites"],
            "projectileComparison":flight_comparisons(c["bolts"],launches,hits,fixture) if
                len(c["bolts"])==len(launches)==len(hits) else None,
            "originalEnergyAtRelease":energy.get(start),"previousOriginalEnergy":next(
                ({"tick":t,"value":energy[t]} for t in sorted(energy,reverse=True) if t<start),None),
            "firstDifferentImpact":next((i+1 for i,(a,b) in enumerate(zip(stock,hits)) if a!=b),
                                        min(len(stock),len(hits))+1 if len(stock)!=len(hits) else None)}
    return dict(history,gameplayVersion=header["version"],map=header["map"],
                matchType=header.get("matchType"),assetRevision=header.get("assetRevision"))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","game","reader","runner","output"):parser.add_argument(name,type=Path)
    args=parser.parse_args()
    names={"250728-055002.clientreplay","250811-052814.clientreplay","251029-042822.clientreplay"}
    headers=[json.loads(s) for s in args.headers.read_text("utf-8-sig").splitlines() if s]
    records=[compare(h,args.game,args.reader,args.runner) for h in headers if Path(h["file"]).name in names]
    if len(records)!=len(names):raise ValueError("Missing original cast recording")
    result={"scope":"Original v409 actor positions, sent aim directions, hit targets and loadouts. The private solver uses v410 volley definitions, the recorded Parasitic Stems selection, a 0.6-radius enemy dummy and the most recent reported poses. The isolated fixture omits other combatants, terrain and other rite effects. Later original health changes include damage from any source.",
            "ability":491882699,"privateGameplayVersion":410,"matchedAgainstRetail":False,"records":records}
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    for r in records:print(r["recording"],r["casts"][0]["comparison"])
