"""Replay Heroic Charge reference poses through the same private combat code used for matches."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import tempfile
from replay_world import stock_wire


def latest(actor, end):
    state = dict(actor["lastReportedBeforeWindow"])
    for row in actor["samples"]:
        if row["tick"] <= end:
            for k,v in row["fields"].items():
                state[k] = {"atTick":row["tick"], "value":v}
    return state


def compare(case, executable, game, closed):
    release = case["release"]
    actors = case["actors"]
    by_id = {tuple(actor["actor"]):i for i,actor in enumerate(actors)}
    starts = [latest(a, release) for a in actors]
    fixture = {"Map":case["map"], "Closed":closed, "Mammoth":1649637372 in case["cast"]["equippedBattlerites"],
               "Endpoint":case["cast"]["endpoint"],
               "Positions":[[float(s[k]["value"]) for k in ("x","y")] for s in starts],
               "Health":[int(float(s["Health"]["value"])) for s in starts]}
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "charge.json"
        path.write_text(json.dumps(fixture))
        raw = subprocess.check_output([str(executable),str(game),"--original-charge",str(path)])
    frames = {r["age"]:r for r in (json.loads(line) for line in raw.splitlines() if line.startswith(b"{"))}
    if set(frames) != set(range(51)):
        raise ValueError("Incomplete private simulation")
    samples = []
    for seat,a in enumerate(actors):
        for r in a["samples"]:
            age = r["tick"]-release
            if age not in frames:
                continue
            stock = r["fields"]
            private = frames[age]["actors"][seat]
            diff = {}
            if "x" in stock and "y" in stock:
                diff["positionDistance"] = math.dist([float(stock["x"]),float(stock["y"])],[private["x"],private["y"]])
            if "Health" in stock:
                diff["healthDelta"] = private["hp"] - float(stock["Health"])
            if seat == 0 and "Energy" in stock:
                diff["energyDelta"] = frames[age]["energy"] - float(stock["Energy"])
            if diff:
                samples.append({"actor":a["actor"], "fromRelease":age,"original":stock,"private":private,**diff})
    native = [{"age":e["tick"]-release,"object":e["object"],"seat":by_id[tuple(e["target"])],
               "lifetime":e["removedTick"]-e["tick"] if e["removedTick"] is not None else None}
              for e in case["cast"]["effects"]]
    private = [{"age":age,"object":kind,"seat":seat,"declaredLifetime":ticks} for age,f in frames.items()
               for kind,seat,ticks in f["events"] if kind != case["cast"]["object"]]
    onset = {}
    for i, a in enumerate(actors):
        start = fixture["Positions"][i]
        def moved(x,y):
            return math.dist(start,[float(x),float(y)])>.015
        original = next((s["fromRelease"] for s in samples if s["actor"]==a["actor"]
                         and "x" in s["original"] and moved(s["original"]["x"],s["original"]["y"])),None)
        simulated = next((age for age,f in frames.items() if moved(f["actors"][i]["x"],f["actors"][i]["y"])),None)
        onset[i]={"originalFirstObservedMotion":original,"privateFirstMotion":simulated}
    effects_agree=sorted((e["age"],e["object"],e["seat"]) for e in native)==sorted(
        (e["age"],e["object"],e["seat"]) for e in private)
    wire=str(stock_wire(game/"Old/409/NetworkStructure.bin",case["cast"]["ability"]))
    observed_cast=min((r["tick"] for r in actors[0]["samples"] if r["tick"]<=release
                       and r["fields"].get("IsCasting")=="True" and r["fields"].get("CastingAbilityType")==wire),default=None)
    return {"recording":case["recording"], "release":release,"case":case["case"],"referenceVersion":409,
            "fixture":fixture,"equippedInOriginal":case["cast"]["equippedBattlerites"],
            "actorsBySeat":[a["actor"] for a in actors],"datedStartObservations":starts,
            "originalEffects":native,"privateEffects":private,"samples":samples,
            "releaseRelativeEffectOnsetsAndTargetsMatch":effects_agree,"motionOnsetBySeat":onset,
            "firstOriginalCastFlag":observed_cast,"privateWindupTicks":frames[0]["windup"],"firstActionableOriginalTick":None,
            "privateChargeLockClearsAfterRelease":next((age for age,f in frames.items() if not f["active"]),None),
            "maxSampledPositionDifference":max((s["positionDistance"] for s in samples if "positionDistance" in s),default=None),
            "abilityMatched":False}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for field in ("references","room","game","output"):
        parser.add_argument(field,type=Path)
    args=parser.parse_args()
    cases=json.loads(args.references.read_bytes())["cases"]
    result={"scope":"Cases use archived v409 map and definitions, original aim endpoint and latest observed actor positions. Private players at dummy radii stand in for recorded dummies. Only the caster and confirmed victims are reconstructed. Both gate states are evaluated because the reference does not identify collision state. The multi-target fixture equips Mammoth Stomp. Other recorded rites and original inputs are listed or unknown. Samples are server states. Original dummy health can go below zero while a private champion stops at zero.",
            "comparisons":[compare(case,args.room,args.game,closed) for case in cases for closed in (False,True)]}
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
