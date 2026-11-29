"""Compare two Burrow casts across four native clients, with and without Lurker."""
import argparse
import csv
import json
import math
from pathlib import Path
import re
import sys
from bisect import bisect_right

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from thorn_burrow import ASCEND, BURROW, FLYING, THORN, UNDERGROUND, actor_states, entity, object_histories, stock_wire, trace
from freya_electric_shield import ABILITY as GUARD, SLOW, STATIC
from owner_changes import changes
from owner_hotbars import scan

CASTER = (200, 1)
ENEMIES = {(210, 1), (214, 1)}


def check(value, label):
    if not value:
        raise ValueError(label)


def read_client(replay, registry, readers, duration, dispels):
    objects, coverage = object_histories(replay, registry, readers / "EntangleReadObjects.exe",
                                         {UNDERGROUND, FLYING, SLOW, STATIC}, all_fields=True)
    check(not coverage.failures, "Incomplete world history")
    types = [THORN, 1, 1606711539]
    history = trace(replay, registry, readers / "GraspCastTrace.exe", [], types, full_history_types=types)
    flags = ("IsImmaterial", "IsUnHitable")
    for sample in history["samples"]:
        for key in (*flags,"IsMovementImpaired"):
            if key in sample["fields"]:
                sample["fields"][key] = int(sample["fields"][key] == "True")
    state = actor_states(history, ("Health", "Shield", "Energy", "x", "y", "MovementSpeed", "IsMovementImpaired", *flags))
    dives = [o for o in objects if o["type"] == UNDERGROUND]
    check(len(dives) == (3 if dispels else 2), "Dive count")
    wire = stock_wire(registry, BURROW)
    cases = []
    for index, dive in enumerate(dives):
        start, end = dive["tick"], dive["end"]
        fields = dive["samples"][0]["fields"]
        check(entity(fields["Owner"]) == entity(fields["Target"]) == CASTER and
              int(fields["AbilityType"]) == wire and float(fields["Duration"]) == duration and
              float(fields["DescentDuration"]) == .7, "Dive source or timing")
        check(dive["removal"] == {-1194366619: (1, 1)}, "Dive removal")
        updates = [s for s in dive["samples"][1:] if "Duration" in s["fields"]]
        check(len(updates) == int(index == 1), "Expected early recast only on second dive")
        if updates:
            check(end - updates[0]["tick"] == 14 and end-start < math.ceil(duration*30) and
                  abs(float(updates[0]["fields"]["Duration"]) - (end-start)/30) < .04, "Recast timing")
        else:
            check(end-start == math.ceil(duration*30), "Natural expiry")
        for flag in flags:
            check(all(state(CASTER, t).get(flag) == 1 for t in range(start, end)) and
                  state(CASTER, end).get(flag) == 0, flag)
        before, after = state(CASTER, start), state(CASTER, end)
        travel = math.hypot(after["x"] - before["x"], after["y"] - before["y"])
        if index == 0:
            check(travel > 2, "Steering underground")
        lifts = [o for o in objects if o["type"] == FLYING and o["tick"] == end]
        check(len(lifts) == 2, "Double eruption")
        targets = set()
        losses=[]
        for lift in lifts:
            f = lift["samples"][0]["fields"]
            target = entity(f["Target"])
            targets.add(target)
            check(entity(f["Owner"]) == CASTER and int(f["AbilityType"]) == wire and
                  float(f["FlyHeight"]) == 2 and float(f["FlyDuration"]) == .25 and
                  lift["end"] == end + 8, "Lift source, height or duration")
            before_hit, after_hit = state(target, end-1), state(target, end)
            hp_loss = before_hit["Health"] - after_hit["Health"]
            absorbed = before_hit.get("Shield",0) - after_hit.get("Shield",0)
            check(abs(absorbed - min(14,before_hit.get("Shield",0))) < .02 and abs(hp_loss + absorbed - 14) < .02,
                  "Damage after shield absorption")
            losses.append(dict(target=target[0],health=hp_loss,shield=absorbed))
        check(targets == ENEMIES and abs(after["Energy"]-state(CASTER,end-1)["Energy"]-12) < .02, "Targets or energy")
        case=dict(start=start,end=end,recast=updates[0]["tick"] if updates else None,
                  travel=round(travel,3),targets=sorted(t[0] for t in targets),damageEach=14,losses=losses,energyGained=12)
        if index==2:
            def freya_applied(o):
                f=o["samples"][0]["fields"]
                return (entity(f["Owner"])==(214,1) and entity(f["Target"])==CASTER and
                        int(f["AbilityType"])==stock_wire(registry,GUARD))
            slow, = [o for o in objects if o["type"]==SLOW and o["end"]==start and freya_applied(o)]
            mark, = [o for o in objects if o["type"]==STATIC and o["tick"]==slow["tick"] and freya_applied(o)]
            rf=slow["samples"][0]["fields"]
            check(start-slow["tick"] < float(rf["Duration"])*30 and mark["end"]>start, "Snare dispelled early while Static remains")
            level,mode=dispels[0]["level"],dispels[0]["mode"]
            check(slow["removal"]=={1571808440:(1,1),-391347891:(2,level),1117904551:(2,mode),
                                    -1133438167:(6,tuple(dive["entity"]))}, "Retail Burrow dispel payload")
            curve=max((d["speedBeforeDive"] for d in dispels),key=lambda s:s[-1]["ms"])
            times=[p["ms"] for p in curve]
            actor_times={s["tick"]:s["worldMillis"] for s in history["samples"] if (s["actor"],s["generation"])==CASTER}
            errors=[]
            for t in range(slow["tick"],start):
                elapsed=actor_times[t]-slow["millis"]
                if elapsed>times[-1]:break
                i=min(bisect_right(times,elapsed),len(curve)-1)
                lo,hi=curve[i-1],curve[i]
                expected=lo["speed"]+(hi["speed"]-lo["speed"])*(elapsed-lo["ms"])/(hi["ms"]-lo["ms"])
                errors.append(abs(state(CASTER,t)["MovementSpeed"]-expected))
            check(len(errors)==start-slow["tick"] and max(errors)<.025, "Public speed throughout Freya's snare")
            check(state(CASTER,start-1)["IsMovementImpaired"]==0 and state(CASTER,start)["MovementSpeed"]==8,
                  "Control flags after the pull and speed at dive start")
            case.update(snareApplied=slow["tick"],snareRemoved=start,staticRemoved=mark["end"],dispelLevel=level,dispelMode=mode,
                        slowSpeedSamples=len(errors),maxSlowSpeedError=round(max(errors),4))
        cases.append(case)
    return cases, coverage.decoded


def verify_slots(replay, registry, reader, cases):
    header=dict(version=410,file=str(replay),map="")
    report,tables=scan((header,registry.parents[1],reader,{THORN}))
    child, = [c for c in report["candidates"] if tuple(c["owner"])==CASTER]
    table=tables[child["table"]]
    slot=2
    original=int(table["slots"][slot]["fields"]["SlotId"])
    check(table["abilities"][original]["type"]==BURROW, "Owner baseline Burrow binding")
    for case in cases:
        updates=changes(replay,registry,reader,tuple(child["child"]),case["start"],case["end"])
        check(not updates["unparsedSnapshots"] and all("error" not in e for e in updates["events"]), "Owner replay coverage")
        swaps=[(e["tick"],table["abilities"][int(s["fields"]["SlotId"])]["type"])
               for e in updates["events"] for s in e["slots"] if s["index"]==slot and "SlotId" in s["fields"]]
        check(swaps==[(case["start"],ASCEND),(case["end"],BURROW)], "Owner Space binding at cast and emergence")
        check(any(abs(float(g["fields"]["CooldownEndTime"])-case["start"]/30-8)<.06 for e in updates["events"]
                  if e["tick"]==case["start"] for g in e["groups"] if "CooldownEndTime" in g["fields"]), "Owner cooldown")


def verify(run, readers, duration, dispels=None, owner_reader=None):
    registry = Path((run / "guest-source.txt").read_text()) / "Battlerite/NetworkStructure.bin"
    clients, owner, expected = [], False, None
    for folder in sorted(run.glob("client-*")):
        replay, = (folder / "Battlerite/ClientReplays").glob("*.clientreplay")
        cases, decoded = read_client(replay, registry, readers, duration, dispels)
        check(expected is None or expected == cases, "Clients disagree")
        expected = cases
        clients.append(dict(client=folder.name, recording=replay.name, decodedSnapshots=decoded))
        with (folder / "mixed-owner-slots.csv").open() as stream:
            rows = [r for r in csv.DictReader(stream) if r["viewer"] == r["hero"] == "200" and r["slot"] == "2"]
        if rows:
            owner = True
            verify_slots(replay,registry,owner_reader or run.parents[1]/"owner-tests/OwnerStudy.exe",cases)
            check(any(r["abilityType"]==str(ASCEND) for r in rows), "Visible recast slot")
    check(len(clients) == 4 and owner, "Missing native client or owner")
    attempts = list(map(int, re.findall(r"Input tick=(\d+) seat=0 pressed=Ability3", (run/"host.txt").read_text())))
    check(len(attempts) == (5 if dispels else 4) and expected[0]["end"] < attempts[1] < expected[0]["start"] + 240, "Cooldown rejection")
    return dict(run=run.name, hostSha256=(run/"host-sha256.txt").read_text().strip(), clients=clients, cases=expected)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("base", "lurker", "readers", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--dispel-reference", type=Path, help="Original Burrow encounters for the extended Lurker drill")
    parser.add_argument("--owner-reader", type=Path, help="OwnerStudy.exe from verify_owner_kits.ps1")
    args = parser.parse_args()
    dispels=None
    if args.dispel_reference:
        originals=json.loads(args.dispel_reference.read_bytes())
        cases=[d for r in originals for c in r["cases"] for d in c["dispelled"] if d["type"]==SLOW]
        check(len(cases)==2 and len({(d["level"],d["mode"]) for d in cases})==1,"Original dispel coverage")
        dispels=cases
    report = dict(base=verify(args.base,args.readers,1.75,owner_reader=args.owner_reader),
                  lurker=verify(args.lurker,args.readers,2.25,dispels,args.owner_reader))
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
