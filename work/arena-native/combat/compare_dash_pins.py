"""Reconstruct original player contacts and score predicted carry and wall-stun ticks."""
import argparse
from collections import Counter,defaultdict
import json
from pathlib import Path
import subprocess
import tempfile

from shield_dash_evidence import DIZZYING_DASH, RAGING_RAM


def cases(record,trace,radii):
    frames=defaultdict(dict)
    for row in trace["samples"]:
        f=row["fields"]
        if "x" in f and "y" in f:
            frames[(row["actor"],row["generation"])][row["tick"]]=(row["type"],[float(f["x"]),float(f["y"])])
    setups=[]
    missing=[]
    for cast in record["releases"]:
        hit=cast["carry"] or cast["stun"]
        if not hit:continue
        t=cast["tick"]
        def latest(key):
            samples=frames[tuple(key)]
            return next(((j,*samples[j]) for j in (t,t-1,t-2) if j in samples),None)
        caster,target=latest(cast["owner"]),latest(hit["target"])
        if caster is None or target is None or str(target[1]) not in radii or target[1]==402645651:
            missing.append(t)
            continue
        r=radii[str(target[1])]
        observed={j-t:pos for j,(_,pos) in frames[tuple(hit["target"])].items() if t<j<hit["tick"]}
        setup={"map":record["map"],"caster":caster[2],"target":target[2],"endpoint":cast["targetPosition"],
               "targetMapRadius":r["map"],"targetSpellRadius":r["spell"],"spawnGatesOpen":True,
               "targetBeforeCarry":observed,"ragingRam":RAGING_RAM in cast["equippedBattlerites"],
               "dizzyingDash":DIZZYING_DASH in cast["equippedBattlerites"],"originalRelease":t}
        setups.append((setup,{"release":t,"originalContact":hit["tick"]-t,
                       "originalStun":cast["stun"]["tick"]-t if cast["stun"] else None,
                       "casterPositionAgeTicks":t-caster[0],"targetPositionAgeTicks":t-target[0]}))
    return setups,missing


def compare(index,game,radii,traces,runners):
    indexed={r["recording"]:r for r in index}
    reports=[]
    for path in traces:
        trace=json.loads(path.read_bytes())
        record=indexed[trace["recording"]]
        if trace["unparsedActorEntries"] or trace["unparsedWorldSnapshots"] or record["gameplayVersion"]!=409:
            raise ValueError("Expected a fully decoded v409 trace")
        setups,missing=cases(record,trace,radii)
        rows={r["release"]:r for _,r in setups}
        with tempfile.TemporaryDirectory() as folder:
            scenarios=Path(folder)/"scenarios.json"
            scenarios.write_text(json.dumps([s for s,_ in setups]),"utf-8")
            for name,runner in runners.items():
                data=subprocess.check_output([str(runner),str(game),str(game/"Old/409"),str(scenarios)])
                for line in data.splitlines():
                    frame=json.loads(line)
                    row=rows[frame["originalRelease"]].setdefault(name,{"contact":None,"stun":None})
                    if frame["firstCarry"]>=0:row["contact"]=frame["firstCarry"]-frame["release"]
                    if frame["stunned"] and row["stun"] is None:row["stun"]=frame["tick"]-frame["release"]
                if any(name not in r for r in rows.values()):raise ValueError("Missing private simulation")
        reports.append({"recording":record["recording"],"map":record["map"],"skipped":missing,"cases":list(rows.values())})
    totals={}
    for name in runners:
        score=Counter()
        for report in reports:
            for r in report["cases"]:
                sim,orig=r[name]["stun"],r["originalStun"]
                score["compared"]+=1
                score["exactContact"]+=r[name]["contact"]==r["originalContact"]
                if orig is None:
                    score["openInOriginal"]+=1
                    score["falseWallStun"]+=sim is not None
                else:
                    score["pinnedInOriginal"]+=1
                    score["missedWallStun"]+=sim is None
                    score["exactWallStun"]+=sim==orig
                    score["wallStunOnOtherTick"]+=sim is not None and sim!=orig
        totals[name]=score
    return {"scope":"Archived v409 player contacts with target and caster transforms at release or up to two ticks earlier. Prior observed target motion is applied strictly before either first contact. Private tests use open gates and static map geometry. Other heroes, temporary obstacles, player inputs and unrelated rites are unavailable. Casts with no reported target are excluded.",
            "totals":totals,"recordings":reports}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for arg in ("index","game","radii","output"):cli.add_argument(arg,type=Path)
    cli.add_argument("--traces",nargs="+",type=Path,required=True)
    cli.add_argument("--runner",nargs=2,action="append",required=True,metavar=("NAME","EXE"))
    args=cli.parse_args()
    result=compare(json.loads(args.index.read_bytes()),args.game,json.loads(args.radii.read_bytes()),args.traces,
                   {n:Path(p) for n,p in args.runner})
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    print(json.dumps(result["totals"],indent=2))
