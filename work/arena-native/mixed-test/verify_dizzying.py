"""Compare a privately equipped Dizzying Dash against the original open-carry status."""
import argparse
import json
import re
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from replay_world import Coverage, snapshots, stock_types
from cast_trace import trace
from compare_casts import describe, compare
from shield_dash_evidence import DIZZYING_DASH, RAGING_RAM, ShieldDashEvidence


def wall_impact(client, rec, registry, reader, cast):
    impact=cast["stun"]["tick"]
    assert cast["stun"]["target"]==cast["carry"]["target"]
    assert impact==cast["snare"]["tick"]
    assert cast["stun"]["removedTick"]==impact+14
    sample=trace(rec,registry,reader,[cast["tick"]],[1422481252,1463164578],window_only=True)
    assert not sample["unparsedActorEntries"] and not sample["unparsedWorldSnapshots"]
    targets={r["tick"]:r["fields"] for r in sample["samples"] if r["actor"]==212}
    prior=[(tick,float(fields["Health"])) for tick,fields in targets.items() if tick<impact and "Health" in fields]
    before_tick,before_hp=max(prior)
    hp=float(targets[impact]["Health"])
    assert before_hp-hp==18,(before_tick,before_hp,impact,hp)
    positions={str(r["actor"]):[float(r["fields"][axis]) for axis in ("x","y")]
               for r in sample["samples"] if r["actor"] in (210,212) and r["tick"]==cast["tick"] and "x" in r["fields"]}
    return {"releasePositions":positions,"previousHealthSampleTick":before_tick,"healthBefore":before_hp,
            "healthAtStun":hp,"damage":before_hp-hp,"stunTicks":14}


def wall_motion(run, registry, reader, report, original_trace, original_registry):
    original=report["originalCast"]
    client=report["clients"][0]
    cast=client["cast"]
    path=run/client["client"]/"Battlerite"/"ClientReplays"/client["recording"]
    private_trace=trace(path,registry,reader,[cast["tick"]],[1422481252,1463164578],window_only=True)
    raw=json.loads(original_trace.read_bytes())
    if raw["recording"]!=report["originalRecording"] or original["tick"] not in raw["releaseTicks"]:
        raise ValueError("The original trace does not cover this recording and cast")
    if any(t[k] for t in (raw,private_trace) for k in ("unparsedActorEntries","unparsedWorldSnapshots")):
        raise ValueError("Incomplete actor or world data in wall comparison")
    ability=original["snare"]["sourceType"]
    sides=[describe(t,e["tick"],e["owner"],stock_types(reg).index(ability),e["carry"]["target"])
           for t,e,reg in ((raw,original,original_registry),(private_trace,cast,registry))]
    impact=original["stun"]["tick"]
    hp={r["tick"]:float(r["fields"]["Health"]) for r in raw["samples"] if
        impact-30<=r["tick"]<=impact and [r["actor"],r["generation"]]==original["carry"]["target"] and "Health" in r["fields"]}
    before=max((t for t in hp if t<impact),default=None)
    return {"original":sides[0],"private":sides[1],"comparison":compare(*sides),
            "originalTargetHealthAtImpact":hp.get(impact),"originalPreviousHealthSampleTick":before,
            "originalHealthLossSincePreviousSample":round(hp[before]-hp[impact],4) if before is not None and impact in hp else None,
            "originalDamageAttributableToDash":None,
            "scope":"Actual captured caster and target transforms aligned at cast flag and at travel release. The private target is Thorn. Movement is first observed displacement greater than 0.01 units after release. Different starting positions, target champion and other rites limit the comparison."}


def verify(run, registry, index, wall_reader=None):
    original_tick=6049 if wall_reader else 2745
    original=next(e for r in index if r["recording"]=="250728-063437.clientreplay"
                  for e in r["releases"] if e["tick"]==original_tick)
    assert DIZZYING_DASH in original["equippedBattlerites"] and original["carry"] and bool(original["stun"])==bool(wall_reader)
    def signature(e):
        snare=e["snare"]
        return [snare["tick"]-e["tick"],snare["sourceType"],snare["durationSeconds"],snare["factor"]]
    expected=signature(original)
    types=stock_types(registry)
    start=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",(run/"host.txt").read_text())[1])
    results=[]
    for client in sorted(run.glob("client-*")):
        rec,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
        coverage=Coverage()
        evidence=ShieldDashEvidence(types)
        for _,tick,_,removed,changes in snapshots(rec.read_bytes(),coverage,registry):
            if tick>start+1050:break
            evidence.snapshot(tick,removed,changes)
        else:raise ValueError(f"Missing full cast window in {rec}")
        assert not coverage.failures,(client.name,coverage.failures)
        cast=next(e for e in evidence.releases.values() if e["owner"]==(210,1) and e["carry"] and e["snare"])
        assert bool(cast["stun"])==bool(wall_reader) and cast["carry"]["target"]==cast["snare"]["target"]==(212,1)
        assert cast["carry"]["removedTick"]==cast["snare"]["tick"]
        assert original["carry"]["removedTick"]==original["snare"]["tick"]
        assert cast["snare"]["removedTick"]==cast["snare"]["tick"]+75
        other_bakko=(run/"roster.txt").read_text().split(",")[3]
        expected_other=[{"DizzyingDash":DIZZYING_DASH,"RagingRam":RAGING_RAM}[name] for name in other_bakko.split("+")[1:]]
        assert cast["equippedBattlerites"]==[DIZZYING_DASH] and evidence.loadouts.rites[(214,1)]==expected_other
        actual=signature(cast)
        assert actual[1:]==expected[1:],(actual,expected)
        if not wall_reader:
            assert actual[0]==expected[0],(actual,expected)
        results.append({"client":client.name,"recording":rec.name,"throughTick":start+1050,
                        "unparsedSnapshots":dict(coverage.failures),"cast":cast,
                        **({"wallImpact":wall_impact(client,rec,registry,wall_reader,cast),
                            "stunTimingDifferenceTicks":actual[0]-expected[0]} if wall_reader else {})})
    assert len(results) in (4,6) and all(r["cast"]==results[0]["cast"] for r in results)
    return {"originalRecording":"250728-063437.clientreplay","originalGameplayVersion":409,
            "privateGameplayVersion":410,"originalCast":original,"clients":results,
            "compared":"Carry release, snare source, declared duration and strength. The original and private cast have different starting positions and other equipped rites. The wall case also measures private damage and stun duration. The original wall snare was removed early for an unknown reason." if wall_reader else
                       "Snare start relative to travel spawn, source ability, duration and strength on the carried target. The original and private cast have different starting positions and other equipped rites."}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for name in ("run","registry","index","output"):cli.add_argument(name,type=Path)
    cli.add_argument("--wall-reader",type=Path,help="Verify the wall-pin drill and decode impact health with CastTrace.")
    cli.add_argument("--wall-reference",type=Path,nargs=2,metavar=("TRACE","REGISTRY"),help="Add a tick-by-tick motion comparison to the original wall cast.")
    args=cli.parse_args()
    if args.wall_reference and not args.wall_reader:cli.error("--wall-reference requires --wall-reader")
    result=verify(args.run,args.registry,json.loads(args.index.read_bytes()),args.wall_reader)
    if args.wall_reference:result["motion"]=wall_motion(args.run,args.registry,args.wall_reader,result,*args.wall_reference)
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    print(len(result["clients"]),"independent clients verified", "the wall stun, damage and snare." if args.wall_reader else "the open-carry snare.")
