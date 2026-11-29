"""Replay three original Bakko release situations through the private movement code."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import tempfile

from compare_casts import describe
from replay_world import stock_wire
from shield_dash_evidence import ABILITY, DIZZYING_DASH


def run(game, runner, index, trace, dummy=False, closed_gates=False, observed_setup=False):
    recording = next(item for item in index if item["recording"] == trace["recording"])
    by_tick = {event["tick"]: event for event in recording["releases"]}
    ability_wire=stock_wire(game/"Old"/str(recording["gameplayVersion"])/"NetworkStructure.bin",ABILITY)
    # Target spell and map radii from the installed v409 hero and its Character base.
    sparse_open=recording["recording"]=="260506-133736.clientreplay"
    cases = ([(410,"no recorded contact with an empty loadout",None,None)] if sparse_open else
             [(430, "immediate wall stun on the arena dummy", .6, .6),
              (740, "carry into wall on the arena dummy", .6, .6)] if dummy else
             [(6424, "full travel without observed contact", None, None),
             (2745, "open carry", .5, .6), (6049, "wall stun after carry", .6, .6)]
             )
    results = []
    if observed_setup and not dummy and not sparse_open:
        cases += [(3033,"open carry against Mirror Mage",.6,.6),(6718,"immediate wall impact against Druid",.5,.6),
                  (8842,"carry into wall against Druid",.5,.6),(9545,"late open carry against Druid",.5,.6)]
    for release, name, spell_radius, map_radius in cases:
        event = by_tick[release]
        status = event["carry"] or event["stun"]
        target = status["target"] if status else None
        ref = describe(trace, release, event["owner"], ability_wire, target)
        zero = next(row for row in ref["samples"] if row["fromRelease"] == 0)
        dummy_state={}
        if dummy:
            # The original dummy replicates deltas. Read through the whole
            # recorded round and retain the previous value for this generation.
            for row in trace["samples"]:
                if row["tick"]>release or [row["actor"],row["generation"]]!=target:
                    continue
                if row["error"]:
                    raise ValueError("Unparsed dummy state before release")
                for key in ("x","y","Health"):
                    if key in row["fields"]:
                        dummy_state[key]={"tick":row["tick"],"value":float(row["fields"][key])}
            zero["target"]=[dummy_state[k]["value"] for k in ("x","y")]
        caster_origin=zero["caster"]
        origin_tick=release
        if sparse_open and caster_origin is None:
            origin_tick,caster_origin=next((r["tick"],r["caster"]) for r in reversed(ref["samples"])
                                            if r["tick"]<release and r["caster"] is not None)
        target_origin=zero["target"]
        target_origin_tick=release if target_origin is not None else None
        if observed_setup and target and target_origin is None:
            last=next((r for r in reversed(ref["samples"]) if r["tick"]<release and r["target"] is not None),None)
            if last:
                target_origin,target_origin_tick=last["target"],last["tick"]
        if caster_origin is None or (target and target_origin is None):
            raise ValueError(f"Missing release transform at {release}")
        for actor,origin in (("caster",caster_origin),("target",target_origin)):
            if origin is None:continue
            travel=actor+"Travel"
            for row in ref["samples"]:
                if row[actor] is not None:
                    row[travel]=math.dist(row[actor],origin)
            ref["firstObservedMotionAfterRelease"][actor]=next((row["tick"] for row in ref["samples"]
                if row["tick"]>release and row[travel] is not None and row[travel]>.01),None)
        scenario = dict(map=recording["map"], caster=caster_origin, target=target_origin,
                        endpoint=event["targetPosition"], targetSpellRadius=spell_radius or 0,
                        targetMapRadius=map_radius or 0,spawnGatesOpen=not closed_gates)
        equipped=observed_setup and DIZZYING_DASH in (event["equippedBattlerites"] or [])
        if observed_setup:
            scenario["dizzyingDash"]=equipped
            first_contact=status["tick"] if status else release
            scenario["targetBeforeCarry"]={r["fromRelease"]:r["target"] for r in ref["samples"]
                if release<r["tick"]<first_contact and r["target"] is not None}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory)/"case.json"
            path.write_text(json.dumps(scenario), "utf-8")
            data = subprocess.check_output([str(runner), str(game), str(game/"Old/409"), str(path)])
        simulation = [json.loads(line) for line in data.splitlines()]
        host_release = next(s["release"] for s in simulation if s["release"] > 0)
        retail = {r["fromRelease"]:r for r in ref["samples"]}
        samples = []
        for s in simulation:
            relative = s["tick"]-host_release
            r = retail.get(relative)
            if r is None:
                continue
            row = {"fromRelease":relative, "original":r, "private":s}
            if dummy:
                s["targetCanCast"]=None
            for key in ("caster","target"):
                row[key+"PositionError"] = (math.dist(r[key],s[key]) if r[key] and s[key] else None)
            samples.append(row)
        # A subsequent distinct cast proves the caster could act by then. Even
        # with a full snapshot stream it cannot establish their first free tick.
        next_cast=next((r["tick"] for r in trace["samples"] if release<r["tick"]<=release+30
                        and [r["actor"],r["generation"]]==list(event["owner"])
                        and r["fields"].get("IsCasting")=="True"
                        and r["fields"].get("CastingAbilityType") not in (None,"0",str(ability_wire))),None)
        from_start=[]
        if ref["firstObservedCastFlag"] is not None:
            private_at={s["tick"]:s for s in simulation}
            for r in ref["samples"]:
                s=private_at.get(r["fromCastFlag"])
                if s is None:continue
                from_start.append({"fromFirstObservedCastFlag":r["fromCastFlag"],"originalTick":r["tick"],
                    "privateTickFromPress":s["tick"],"originalCaster":r["caster"],"privateCaster":s["caster"],
                    "originalTarget":r["target"],"privateTarget":s["target"]})
        health_at_contact=None
        if event["stun"] and target:
            impact=event["stun"]["tick"]
            health=[(r["tick"],float(r["fields"]["Health"])) for r in trace["samples"]
                    if [r["actor"],r["generation"]]==list(target) and "Health" in r["fields"] and r["tick"]<=impact]
            before=[h for h in health if h[0]<impact]
            if before and health[-1][0]==impact:
                health_at_contact={"previousTick":before[-1][0],"previousHealth":before[-1][1],
                                   "atTick":impact,"health":health[-1][1],"lossSincePreviousSample":round(before[-1][1]-health[-1][1],4)}
        private_unlock={}
        for actor in ("caster","target"):
            key=actor+"CanCast"
            private_unlock[actor]=next((now["tick"]-host_release for prev,now in zip(simulation,simulation[1:])
                if prev[key] is False and now[key] is True),None)
        # A public cast edge after the last control effect gives an upper
        # bound. A cast that was already running gives no such bound.
        target_cast=None
        if target and not dummy:
            control_end=max((e["removedTick"] for e in (event["carry"],event["stun"])
                             if e and e["removedTick"] is not None),default=release)
            idle_seen=False
            for row in trace["samples"]:
                if [row["actor"],row["generation"]]!=target or not control_end<=row["tick"]<=release+30:continue
                state=row["fields"].get("IsCasting")
                if state=="False":idle_seen=True
                if idle_seen and state=="True":
                    target_cast=row["tick"]
                    break
        results.append({"case":name, "originalRecording":recording["recording"], "gameplayDefinitions":409,
                        "geometry":recording["map"], "scenario":scenario, "originalRelease":release,
                        "originalFirstObservedCastFlag":ref["firstObservedCastFlag"],
                        "originalFirstObservedMotionAfterRelease":ref["firstObservedMotionAfterRelease"],
                        "originalCarry":event["carry"], "originalStun":event["stun"],"originalSnare":event.get("snare"),
                        "originalTargetHealthAtWallStun":health_at_contact,
                        "originalEquippedBattlerites":event["equippedBattlerites"], "privateEquippedBattlerites":[DIZZYING_DASH] if equipped else [],
                        "lastReportedDummyStateAtRelease":dummy_state or None,
                        "originalFirstActionableTick":{"caster":None,"target":None},
                        "originalDamageAttributableToThisAbility":None,
                        "originalTargetCouldActByTick":target_cast,
                        "privateFirstTickFreeOfDashLockFromRelease":private_unlock,
                        "originalCasterCouldActByTick":next_cast,"casterPositionUsedFromTick":origin_tick,
                        "targetPositionUsedFromTick":dummy_state.get("x",{}).get("tick",target_origin_tick),
                        "privatePress":0,"privateRelease":host_release, "matchedAgainstRetail":False,
                        "samplesAlignedAtObservedCastStart":from_start,"samples":samples})
    return {"scope":"Private ability simulation initialized at original release coordinates using archived geometry and definitions. "
                    "The private target starts at its recorded position. When supplied, targetBeforeCarry lists additional observed positions applied before first contact. "
                    "After either side's first contact the private simulation computes the target movement. Original player inputs and other combatants are unavailable. "
                    "The original endpoint is quantized to a hundredth of a unit. Cast flags are first observed network updates. "
                    "Missing positions remain unknown. casterPositionUsedFromTick identifies the original sample used to initialize the simulation.", "cases":results}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("game","runner","index","trace","output"):
        parser.add_argument(arg,type=Path)
    parser.add_argument("--dummy",action="store_true",help="Use the two no-battlerite arena-dummy cases from the full round trace.")
    gates=parser.add_mutually_exclusive_group()
    gates.add_argument("--closed-gates",action="store_true",help="Include spawn-block geometry in the private collision test.")
    gates.add_argument("--compare-gates",action="store_true",help="Repeat the same cases with spawn blockers active when the recorded gate state is unknown.")
    parser.add_argument("--observed-setup",action="store_true",help="Equip the supported recorded rite and apply target position samples strictly before the original and private carries.")
    args=parser.parse_args()
    index=json.loads(args.index.read_bytes())
    trace=json.loads(args.trace.read_bytes())
    result=run(args.game,args.runner,index,trace,args.dummy,args.closed_gates,args.observed_setup)
    if args.compare_gates:
        closed=run(args.game,args.runner,index,trace,args.dummy,True,args.observed_setup)
        result["originalGateState"]=None
        result["casesWithSpawnBlockers"]=closed["cases"]
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
