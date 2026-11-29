"""Compare Dead Roots from every recipient of the base and No Escape private drills."""
import argparse
import json
import re
import sys
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from thorn_dead_roots import (ABILITY, EVENT, IMPACTS, SNARE, THORN, TOXIC_BOLT, TRAIL,
                              TRAVEL, UNDERGROUND, actor_states, entity, object_histories, stock_wire, trace, vector)
from verify_root_network import require
from lucie_toxic import RITE_OF_BONES
from owner_changes import changes
from owner_hotbars import scan

OWNER = (200, 1)
FOES = {(210, 1), (214, 1)}


def inspect(path, registry, readers, lesser):
    kinds = {TRAIL, TRAVEL, EVENT, SNARE, UNDERGROUND, TOXIC_BOLT, RITE_OF_BONES}
    objects, coverage = object_histories(path, registry, readers / "EntangleReadObjects.exe", kinds, all_fields=True)
    require(not coverage.failures, "Incomplete public snapshot decode")
    wire = stock_wire(registry, ABILITY)
    def fields(obj):
        return obj["samples"][0]["fields"]
    def sourced(kind):
        return [o for o in objects if o["type"] == kind and int(fields(o).get("AbilityType", 0)) == wire
                and entity(fields(o)["Owner"]) == OWNER]
    travel, = sourced(TRAVEL)
    trail, = sourced(TRAIL)
    start, end = travel["tick"], travel["end"]
    require(end-start == 21 and float(fields(travel)["Duration"]) == .7 and trail["tick"] == start
            and 103 <= trail["end"]-start <= 105 and trail["removal"] == {-1711836732: (1, 1)}, "Travel or trail lifetime")
    tip = [vector(s["fields"]["Position"]) for s in trail["samples"] if "Position" in s["fields"]]
    require(len(set(map(tuple, tip))) > 12 and tip[-1] == vector(fields(travel)["TargetPosition"]), "Trail endpoint")
    dives = sourced(UNDERGROUND)
    require(len(dives) == int(lesser), "No Escape count")
    if dives:
        dive, = dives
        require(dive["tick"] == end and dive["end"]-end == 53 and fields(dive)["IsLesserBurrow"] == "True"
                and float(fields(dive)["DescentDuration"]) == .19 and float(fields(dive)["Duration"]) == 1.75, "Lesser Burrow")
    actors = [THORN, 467463015, 1606711539, 1]
    hist = trace(path, registry, readers / "GraspCastTrace.exe", [], actors, full_history_types=actors)
    state = actor_states(hist, ("Health", "Energy", "MovementSpeed"))
    require(state(OWNER, start-1)["Energy"] == 100 and state(OWNER, start)["Energy"] == 0, "Ultimate energy")
    hits = Counter()
    orb_impacts = []
    orbs = {tuple(o["entity"]) for o in objects if o["type"] == RITE_OF_BONES}
    damages = Counter()
    blocks = []
    for o in objects:
        f = fields(o)
        effect = IMPACTS.get(f.get("Effect"))
        if o["type"] != EVENT or not effect or entity(f.get("Owner")) != OWNER:
            continue
        if effect == "projectile":
            blocks.append(o["tick"])
            continue
        target = entity(f["Target"])
        if target in orbs:
            orb_impacts.append([o["tick"], effect])
            continue
        require(target in FOES, "Unexpected damaged target")
        hits[target, effect] += 1
        damages[target, o["tick"]] += 16 if effect == "travel" else 8
    for target in FOES:
        require(hits[target, "travel"] == 1 and hits[target, "pulse"] == 8, "Unexpected impact count")
    for (target, tick), damage in damages.items():
        require(abs(state(target, tick-1)["Health"]-state(target, tick)["Health"]-damage) < .02, "Impact health delta")
    snares = sourced(SNARE)
    require(len(snares) == 2 and {entity(fields(s)["Target"]) for s in snares} == FOES, "Snare recipients")
    for snare in snares:
        f = fields(snare)
        durations = {s["tick"]:float(s["fields"]["Duration"]) for s in snare["samples"] if "Duration" in s["fields"]}
        require(len(durations) == 8 and float(f["SlowFactor"]) == .4 and float(f["Duration"]) == .5
                and snare["end"] == max(durations)+15 and snare["removal"] == {-1194366619: (1, 1)}, "Snare lifetime or strength")
        target = entity(f["Target"])
        require(abs(state(target, snare["tick"])["MovementSpeed"]-({210:3.75, 214:4.1}[target[0]])*.6)<.02, "Unapplied slow")
    shot, = [o for o in objects if o["type"] == TOXIC_BOLT]
    require(shot["removal"] == {1826388739:(1, 1), 2083703273:(1, 1), -1242974177:(6, tuple(trail["entity"]))}
            and blocks == [shot["end"]], "Toxic Bolt destruction and source")
    return dict(start=start, travelEnd=end, trailEnd=trail["end"], lesserBurrowEnd=dives[0]["end"] if dives else None,
                ultimateCost=100, damagePerEnemy=80, ticksPerEnemy=8, snareFactor=.4, projectileDestroyed=shot["end"],
                orbImpacts=orb_impacts, hits=sorted([target[0], tick, damage] for (target, tick), damage in damages.items())), coverage.decoded


def verify(run, readers, lesser):
    registry = Path((run/"guest-source.txt").read_text()) / "Battlerite/NetworkStructure.bin"
    attempts = re.findall(r"Input tick=(\d+) seat=0 pressed=Ability7", (run/"host.txt").read_text())
    clients = []
    common = None
    for folder in sorted(run.glob("client-*")):
        replay, = (folder/"Battlerite/ClientReplays").glob("*.clientreplay")
        case, count = inspect(replay, registry, readers, lesser)
        require(common is None or case == common, "Clients disagree")
        common = case
        clients.append(dict(client=folder.name, replay=replay.name, decoded=count))
    require(len(clients) == 4 and len(attempts) == 2 and int(attempts[0])+200 < int(attempts[1]) < common["start"], "Drill inputs")
    path, = (run/"client-1/Battlerite/ClientReplays").glob("*.clientreplay")
    reader = run.parents[1]/"owner-tests/OwnerStudy.exe"
    report, tables = scan((dict(version=410, file=str(path), map=""), registry.parents[1], reader, {THORN}))
    child, = [c for c in report["candidates"] if tuple(c["owner"]) == OWNER]
    require(tables[child["table"]]["boundTypes"][6] == ABILITY, "Missing owner ultimate slot")
    start = common["start"]
    hud = changes(path, registry, reader, tuple(child["child"]), start-1, start+1)
    require(not hud["unparsedSnapshots"] and all("error" not in e for e in hud["events"]), "Incomplete owner HUD")
    times = [float(a["fields"]["CooldownEndTime"]) for e in hud["events"] if e["tick"] == start
             for a in e["abilities"] if a["type"] == ABILITY and "CooldownEndTime" in a["fields"]]
    require(len(times) == 1 and abs(times[0]-start/30-1)<.06, "Owner ultimate cooldown on release")
    return dict(run=run.name, hostSha256=(run/"host-sha256.txt").read_text().strip(), clients=clients, encounter=common,
                ownerUltimateSlot=7, ownerCooldownEnd=times[0])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("base", "noescape", "readers", "output"):
        parser.add_argument(key, type=Path)
    args = parser.parse_args()
    cases = [verify(args.base, args.readers, False), verify(args.noescape, args.readers, True)]
    require(cases[0]["hostSha256"] == cases[1]["hostSha256"], "Different host binaries")
    args.output.write_text(json.dumps(dict(base=cases[0], noEscapeLurker=cases[1]), indent=2)+"\n", encoding="utf8")
