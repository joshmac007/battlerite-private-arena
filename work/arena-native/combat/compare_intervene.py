"""Compare Ulric's Intervene trajectory and contact effects with the original v410 match."""
import argparse
from collections import defaultdict
import json
import math
from pathlib import Path
import subprocess
import tempfile

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector


DASH, FAVOR, PENITENCE, PUSH = 1883293537, 1558748051, 2134445770, 39
SUNRISE_TRANCE, SUNRISE_FLY = 614983830,1381280837
ULRIC, ALYSIA, ASHKA, SIRIUS = 1455985392, 613085868, 1, 259914044


def pose(row):
    return [float(row["x"]),float(row["y"])]


def case(dash, objects, tracks, map_id):
    start = dash["tick"]
    fields = dash["samples"][0]["fields"]
    owner = entity(fields["Owner"])
    window = [s for s in tracks[owner] if start-17 <= s["tick"] <= start+16]
    at_release = next(s for s in window if s["tick"] == start)
    before = {k:v for s in window if s["tick"] <= start for k,v in s["fields"].items()}
    dots = {s["tick"]-start:pose(s["fields"]) for s in window if s["tick"] >= start and "x" in s["fields"]}
    keys = {owner: 0}
    others = []
    for kind in (ALYSIA, ASHKA, SIRIUS):
        candidates = [(key, rows) for key,rows in tracks.items() if rows[0]["type"] == kind and
                      any(start-12 <= s["tick"] <= start and "x" in s["fields"] for s in rows)]
        if not candidates:
            others.append(None)
            continue
        (key, rows), = candidates
        keys[key] = len(others)+1
        poses = {s["tick"]:pose(s["fields"]) for s in rows if start-12 <= s["tick"] <= start+16 and "x" in s["fields"]}
        others.append([poses[max(t for t in poses if t <= start+age)] for age in range(17)])
    effects = []
    for obj in objects:
        if obj["type"] not in (FAVOR,PENITENCE,PUSH) or not start <= obj["tick"] <= min(start+16,dash["end"]):continue
        f = obj["samples"][0]["fields"]
        if entity(f.get("Owner")) == owner and f.get("AbilityType") == fields["AbilityType"]:
            effects.append({"age":obj["tick"]-start, "target":keys.get(entity(f["Target"])), "type":obj["type"], "seconds":float(f["Duration"])})
    fixture = {"Map":map_id,"Origin":pose(before),"Endpoint":vector(fields["TargetPosition"]), "Others":others,
               "PreviousAllyFavorTicks":max((o["end"]-start for o in objects if o["type"]==FAVOR and
                   o["tick"]<start and o["end"] is not None and start<o["end"] and
                   keys.get(entity(o["samples"][0]["fields"]["Target"]))==1),default=0),
               "Penitence":906875908 in (at_release["equippedBattlerites"] or ())}
    stances=[o for o in objects if o["type"]==SUNRISE_TRANCE and o["end"] is not None and o["end"]>=start and
             o["tick"]<=dash["end"] and keys.get(entity(o["samples"][0]["fields"].get("Owner")))==3]
    if stances:
        stance,=stances
        fixture["CounterStart"]=stance["tick"]-start
        flight=next((o for o in objects if o["type"]==SUNRISE_FLY and o["tick"]==stance["end"] and
                     keys.get(entity(o["samples"][0]["fields"].get("Owner")))==3),None)
        fixture["CounterDestination"]=vector(flight["samples"][0]["fields"]["TargetPosition"]) if flight else fixture["Origin"]
    return fixture, {"release":start,"statusRemoved":dash["end"],"duration":float(fields["Duration"]),
                     "originalSiriusCounter":any(o["type"]==SUNRISE_FLY and o["tick"]==dash["end"] and
                         keys.get(entity(o["samples"][0]["fields"].get("Owner")))==3 for o in objects),
                     "rites":at_release["equippedBattlerites"],"originalPoses":dots,"originalEffects":effects}


def compare(args):
    header, = [h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines())
               if h.get("version") == 410 and Path(h["file"]).name == "261124-060238.clientreplay"]
    path = Path(header["file"]); registry = args.game/"Battlerite/NetworkStructure.bin"
    objects,_ = object_histories(path,registry,args.object_reader,{DASH,FAVOR,PENITENCE,PUSH,SUNRISE_TRANCE,SUNRISE_FLY},all_fields=True)
    dashes = [o for o in objects if o["type"] == DASH]
    obs = trace(path,registry,args.actor_reader,[o["tick"] for o in dashes],header["championIds"],window_only=True)
    if obs["unparsedWorldSnapshots"] or obs["unparsedActorEntries"]:raise ValueError("Incomplete Intervene trace")
    tracks = defaultdict(list)
    for s in obs["samples"]:tracks[s["actor"],s["generation"]].append(s)
    fixtures,cases = zip(*(case(o,objects,tracks,header["map"]) for o in dashes))
    with tempfile.TemporaryDirectory() as dest:
        p = Path(dest)/"cases.json";p.write_text(json.dumps(fixtures))
        lines = subprocess.check_output([args.room,args.game,"--original-intervene",p]).splitlines()
    key = lambda e:(e["age"],e["type"],-1 if e["target"] is None else e["target"],e["seconds"])
    for row,fixture,line in zip(cases,fixtures,lines,strict=True):
        private = json.loads(line)
        row.update(fixture=fixture,private=private)
        if row["originalSiriusCounter"]:
            age=row["statusRemoved"]-row["release"]
            row["counterTickMatches"]=private["counterAge"]==private["stoppedAge"]==age
        row["effectsMatch"] = sorted(map(key,row["originalEffects"])) == sorted(map(key,private["effects"]))
        # Stop at the last movement tick before the original post-dash wait expires.
        end = min(16,row["statusRemoved"]-row["release"]-5)
        errors = [math.dist(private["poses"][t],p) for t,p in row["originalPoses"].items() if 0 < t <= end]
        row["maxPositionErrorDuringDash"] = max(errors,default=None)
    return {"gameplayVersion":410,"recording":path.name,"cases":cases,
            "scope":"Ulric uses the original dash endpoint as aim input. Alysia uses a stand-in with her retail spell radius and any recorded prior Favor. Sirius casts Q through normal input at the observed stance timing. Original body paths are supplied until the private counter triggers. Other champions' skills, map objects and prior immunity are omitted. Counter timing is scored separately from Ulric's hit effects."}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("room","game","headers","actor_reader","object_reader","output"):parser.add_argument(arg,type=Path)
    args=parser.parse_args();report=compare(args)
    args.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    rows=report["cases"]
    print(len(rows),"dashes;",sum(r["effectsMatch"] for r in rows),"matched effect lists;",
          sum(r["maxPositionErrorDuringDash"] is not None and r["maxPositionErrorDuringDash"]<.25 for r in rows),"within 0.25 units")
    different={r["release"] for r in rows if not r["effectsMatch"]}
    known={3242,3631,7906,11210,18388}
    counters={r["release"] for r in rows if r["originalSiriusCounter"]}
    if len(rows)!=37 or different-known or counters!={11688,20647,22232,23231}:
        raise SystemExit(f"Intervene contact regression or original coverage changed: {sorted(different-known)}, counters {sorted(counters)}")
    if any(r["maxPositionErrorDuringDash"] is None or r["maxPositionErrorDuringDash"]>=.25 for r in rows if not r["originalSiriusCounter"]):
        raise SystemExit("Intervene trajectory regression")
    for row in (r for r in rows if r["originalSiriusCounter"]):
        p=row["private"];delay=p["counterAge"]-(row["statusRemoved"]-row["release"]) if p["counterAge"] is not None else None
        if (delay not in (0,1) or delay and row["release"] not in (20647,23231) or p["stoppedAge"]!=p["counterAge"]
                or p["counterEnergy"]!=5 or p["damageToSirius"]!=0):
            raise SystemExit(f"Sunrise counter regression at original Intervene {row['release']}")
