"""Verify the Raging Ram replacement on the native hotbar and each receiving client."""
import argparse
import csv
import json
import math
import re
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from cast_trace import trace
from replay_world import Coverage, snapshots, stock_types
from shield_dash_evidence import DIZZYING_DASH, EXTENDED_DASH, EXTENDED_ABILITY, RAGING_RAM, ShieldDashEvidence


def verify(run,registry,reader,index):
    types=stock_types(registry)
    start=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",(run/"host.txt").read_text())[1])
    results=[]
    owner_cooldown=None
    for client in sorted(run.glob("client-*")):
        rec,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
        coverage=Coverage()
        evidence=ShieldDashEvidence(types,EXTENDED_DASH,EXTENDED_ABILITY)
        for _,tick,_,removed,changes in snapshots(rec.read_bytes(),coverage,registry):
            if tick>start+1050:break
            evidence.snapshot(tick,removed,changes)
        else:raise ValueError(f"Missing full cast window in {rec}")
        assert not coverage.failures
        cast=next(e for e in evidence.releases.values() if e["owner"]==(210,1) and e["carry"])
        assert cast["equippedBattlerites"]==[RAGING_RAM] and cast["carry"]["target"]==(212,1)
        assert evidence.loadouts.rites[(214,1)]==[DIZZYING_DASH]
        assert cast["stun"] is None and cast["snare"] is None
        assert cast["carry"]["removedTick"]==cast["tick"]+15
        t=cast["tick"]
        sample=trace(rec,registry,reader,[t],[1422481252],window_only=True)
        assert not sample["unparsedActorEntries"] and not sample["unparsedWorldSnapshots"]
        fields={r["tick"]:r["fields"] for r in sample["samples"] if r["actor"]==210}
        assert any(t-9<=tick<t and row.get("IsCasting")=="True" and
                   row.get("CastingAbilityType")==str(types.index(EXTENDED_ABILITY)) for tick,row in fields.items())
        def pos(tick):
            return tuple(float(fields[tick][axis]) for axis in ("x","y"))
        distance=math.dist(pos(t),pos(t+15))
        endpoint_error=math.dist(pos(t+15),cast["targetPosition"])
        assert abs(distance-6)<.015 and endpoint_error<.015,(distance,endpoint_error)
        with (client/"mixed-owner-slots.csv").open() as file:
            for row in csv.DictReader(file):
                if row["viewer"]==row["hero"]=="210" and row["abilityType"]==str(EXTENDED_ABILITY) and int(row["slot"])==4:
                    assert float(row["cooldown"])==7
                    if t<=int(row["tick"])<t+210 and float(row["end"])>0:
                        owner_cooldown={"seconds":7,"end":float(row["end"]),"owner":210,"slot":4,"abilityIndex":int(row["abilityIndex"])}
        results.append({"client":client.name,"recording":rec.name,"cast":cast,"travelUnits":distance,
                        "endpointError":endpoint_error,"decodedThroughTick":start+1050})
    assert owner_cooldown and len(results) in (4,6)
    assert all(r["cast"]==results[0]["cast"] for r in results)
    originals=[e for r in index for e in r.get("releases",[]) if RAGING_RAM in (e.get("equippedBattlerites") or [])]
    open_original=next(e for e in originals if e["carry"] and not e["stun"] and e["carry"]["removedTick"]==e["tick"]+15)
    return {"originalCastsWithRite":len(originals),"v409OpenCarryExample":open_original,"v410OwnerHotbar":owner_cooldown,
            "clients":results,"scope":"Equipped rite, replacement ability, travel endpoint, open carry release and native owner cooldown. Original player inputs and private starting positions differ."}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","registry","reader","index","output"):cli.add_argument(arg,type=Path)
    args=cli.parse_args()
    report=verify(args.run,args.registry,args.reader,json.loads(args.index.read_bytes()))
    args.output.write_text(json.dumps(report,indent=2)+"\n","utf-8")
    print(len(report["clients"]),"clients verified the native six-unit Raging Ram cast and carry.")
