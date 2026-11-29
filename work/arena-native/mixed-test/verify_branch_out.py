"""Check Branch Out and the ordinary claw chain at the same distance in four native clients."""
import argparse
import json
import math
from pathlib import Path

from verify_thorn_grip import CLAWS, CONTROL, PULL, THORN, LUCIE, actor_states, entity, object_histories, trace, vector
from owner_changes import changes
from owner_hotbars import scan
from replay_world import stock_wire

BASE = (924650616, 2085496928, 1861865761)
EXTENDED = (1939205838, 615128300, 423680046)
EXTENDED_CLAWS = (1525394220, 447911521, 1347852319)
EXTENDED_CONTROL = 458408128
CASTER, TARGET = (210, 1), (200, 1)


def check(ok, message):
    if not ok:
        raise ValueError(message)


def public(replay, registry, readers, extended, edge):
    abilities = EXTENDED if extended else BASE
    objects, coverage = object_histories(replay, registry, readers/"EntangleReadObjects.exe",
        {*CLAWS, *EXTENDED_CLAWS, PULL, CONTROL, EXTENDED_CONTROL}, all_fields=True, precise_vectors=True)
    check(not coverage.failures, "Incomplete public replay")
    swings = [o for o in objects if o["type"] in (*CLAWS, *EXTENDED_CLAWS)]
    check(tuple(o["type"] for o in swings) == (EXTENDED_CLAWS if extended else CLAWS), "Unexpected attack objects")
    def fields(obj):
        return obj["samples"][0]["fields"]
    for ability, swing in zip(abilities, swings):
        check(entity(fields(swing)["Owner"]) == CASTER and
              int(fields(swing)["AbilityType"]) == stock_wire(registry, ability), "Wrong attacker or ability")
    check(all("TargetsHit" not in fields(s) for s in swings[:2]), "Opening attacks should miss")
    ticks = [s["tick"] for s in swings]
    final = ticks[-1]
    hist = trace(replay, registry, readers/"GraspCastTrace.exe", [], [THORN, LUCIE], full_history_types=[THORN, LUCIE])
    rites = [s["equippedBattlerites"] for s in hist["samples"] if (s["actor"], s["generation"]) == CASTER
             and s["tick"] <= final and s.get("equippedBattlerites") is not None]
    check((1775607993 in (rites[-1] if rites else [])) == extended, "Wrong equipped battlerite")
    state = actor_states(hist, ("x", "y", "Health", "Energy"))
    def xy(actor, tick):
        s = state(actor, tick)
        return s["x"], s["y"]
    gap = math.dist(xy(CASTER, final-1), xy(TARGET, final-1))
    check(4.5 < gap < 5.2 if edge else gap < 4.5, "Unexpected native starting distance")
    damage = state(TARGET, final-1)["Health"]-state(TARGET, final)["Health"]
    check(damage == (20 if extended else 0), "Unexpected final damage")
    pulls = [o for o in objects if o["type"] == PULL]
    controls = [o for o in objects if o["type"] in (CONTROL, EXTENDED_CONTROL)]
    check(len(pulls) == len(controls) == int(extended), "Unexpected pull count")
    moved = 0
    if extended:
        pull, = pulls
        control, = controls
        check(control["type"] == EXTENDED_CONTROL and final == pull["tick"] == control["tick"], "Incorrect grip controller")
        check(entity(fields(swings[-1])["GrippedTarget"]) == entity(fields(pull)["Target"]) == entity(fields(control)["ObjectHit"]) == TARGET
              and all(entity(fields(o)["Owner"]) == CASTER and int(fields(o)["AbilityType"]) == stock_wire(registry, abilities[-1])
                      for o in (control, pull)), "Wrong grip ownership or victim")
        check(pull["removal"] == {-1194366619: (1, 1)}, "Pull did not end naturally")
        moved = math.dist(xy(TARGET, final), xy(TARGET, pull["end"]))
        check(moved > 1 and math.dist(xy(TARGET, pull["end"]), vector(fields(pull)["TargetPosition"])) < .025,
              "Victim missed pull endpoint")
    else:
        check("GrippedTarget" not in fields(swings[-1]) and "TargetsHit" not in fields(swings[-1]), "Base grip connected")
    return dict(releases=ticks, gap=round(gap, 3), damage=damage, displacement=round(moved, 3)), coverage.decoded


def verify(run, readers, extended, edge):
    registry = Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    common = None
    clients = []
    for folder in sorted(run.glob("client-*")):
        replay, = (folder/"Battlerite/ClientReplays").glob("*.clientreplay")
        result, decoded = public(replay, registry, readers, extended, edge)
        check(common is None or result == common, "Clients disagree on grip")
        common = result
        clients.append(dict(client=folder.name, replay=replay.name, decoded=decoded))
    check(len(clients) == 4, "Missing private client")
    owner, = (run/"client-2/Battlerite/ClientReplays").glob("*.clientreplay")
    reader = run.parents[1]/"owner-tests/OwnerStudy.exe"
    report, tables = scan((dict(file=str(owner), map="", version=410), registry.parents[1], reader, {THORN}))
    child, = [c for c in report["candidates"] if tuple(c["owner"]) == CASTER]
    table = tables[child["table"]]
    abilities = EXTENDED if extended else BASE
    check(table["boundTypes"][0] == abilities[0], "Incorrect initial primary slot")
    ticks = common["releases"]
    hud = changes(owner, registry, reader, tuple(child["child"]), ticks[0]-1, ticks[-1]+1)
    check(not hud["unparsedSnapshots"] and all("error" not in e for e in hud["events"]), "Incomplete owner deltas")
    bindings = [(e["tick"], table["abilities"][int(s["fields"]["SlotId"])]["type"])
                for e in hud["events"] for s in e["slots"] if s["index"] == 0]
    check(bindings == list(zip(ticks, abilities[1:]+abilities[:1])), "HUD chain did not advance on release")
    return dict(run=run.name, hostSha256=(run/"host-sha256.txt").read_text().strip(), clients=clients,
                encounter=common, ownerBindings=bindings)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for arg in ("close", "extended", "base", "readers", "output"):
        p.add_argument(arg, type=Path)
    a = p.parse_args()
    results = dict(closeExtended=verify(a.close, a.readers, True, False),
                   edgeExtended=verify(a.extended, a.readers, True, True), edgeBase=verify(a.base, a.readers, False, True))
    check(len({r["hostSha256"] for r in results.values()}) == 1, "Drills used different hosts")
    check(abs(results["edgeExtended"]["encounter"]["gap"]-results["edgeBase"]["encounter"]["gap"]) < .2,
          "Edge distances too far apart for comparison")
    a.output.write_text(json.dumps(results, indent=2)+"\n", encoding="utf8")
