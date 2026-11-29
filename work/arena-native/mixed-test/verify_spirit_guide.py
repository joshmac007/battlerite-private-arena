"""Compare the projectile, recast status, owner hotbar and landing in four client replays."""
import argparse
import csv
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from trick_shot_impacts import actor_states

ABILITY, SHOT, ANCHOR, RECAST, TRAVEL = 920831585, 618024029, 54921853, 1237706436, 602658307
POL, ILLAOI = (210, 1), (200, 1)


def inspect(replay, registry, reader, actor_reader):
    effects, _ = object_histories(replay, registry, reader, {SHOT, ANCHOR, TRAVEL}, all_fields=True)
    shot, anchor, trip = [next(o for o in effects if o["type"] == kind) for kind in (SHOT, ANCHOR, TRAVEL)]
    assert len(effects) == 3
    hit, depart, land = anchor["tick"], trip["tick"], trip["end"]
    assert shot["end"] == hit < depart == anchor["end"] < land
    assert shot["removal"][-613507725] == (1, 1)
    for o, ability in ((shot, ABILITY), (anchor, ABILITY), (trip, RECAST)):
        f = o["samples"][0]["fields"]
        assert entity(f["Owner"]) == POL and int(f["AbilityType"]) == stock_wire(registry, ability)
    status = anchor["samples"][0]["fields"]
    assert entity(status["Target"]) == POL and entity(status["RecastTarget"]) == ILLAOI
    assert int(status["RecastAbility"]) == stock_wire(registry, RECAST) and int(status["RecastSlotId"]) == 2
    assert float(status["Duration"]) == 3
    kinds = [1134478706, 1937802518]
    actors = trace(replay, registry, actor_reader, [hit, depart, land], kinds, full_history_types=kinds)
    state = actor_states(actors, ("Health", "Energy", "x", "y"))
    def pos(who, t):
        row = state(who, t)
        return row["x"], row["y"]
    assert state(ILLAOI, hit)["Health"] == state(ILLAOI, hit-1)["Health"] - 20
    assert state(POL, hit)["Energy"] == state(POL, hit-1)["Energy"] + 7
    flags = {}
    seen = set()
    for row in actors["samples"]:
        if (row["actor"],row["generation"]) != POL:
            continue
        flags.update(row["fields"])
        t = row["tick"]
        if depart-1 <= t <= land:
            seen.add(t)
            assert all(flags[k] == str(depart <= t < land) for k in ("IsUnHitable","IsImmaterial","IsTravelling"))
    assert seen == set(range(depart-1, land+1))
    target_pos = pos(ILLAOI, depart+1)
    assert math.dist(target_pos,pos(ILLAOI,depart))>.06
    target_at_landing = pos(ILLAOI, land)
    assert math.dist(target_pos, target_at_landing) > .3
    end = pos(POL, land)
    assert abs(math.dist(target_pos, end)-.5) <= .07
    distance = math.dist(pos(POL, depart), end)
    origin = pos(POL, depart)
    radius = math.hypot(*origin)
    initial_length = min(9, radius)
    initial_target = tuple(n*(1-initial_length/radius) for n in origin) if radius else (0,0)
    initial = trip["samples"][0]["fields"]
    assert math.dist(vector(initial.get("TargetPosition","{X:0 Y:0}")),initial_target) <= .07
    assert abs(float(initial["Duration"])-initial_length/15) <= .011
    corrected = next(s["fields"] for s in trip["samples"] if s["tick"]==depart+1)
    assert math.dist(vector(corrected["TargetPosition"]), end) <= .07
    assert abs(float(corrected["Duration"])-distance/15) <= .011
    elapsed = next(s["millis"] for s in trip["samples"] if s["tick"]==depart+1)-trip["millis"]
    first_distance = math.dist(origin,pos(POL,depart+1))
    fraction = min(1,elapsed/1000*15/initial_length) if initial_length else 1
    assert abs(first_distance-distance*fraction) <= .09
    assert abs(land-depart-distance/15*30) <= 1.1
    return dict(launch=shot["tick"], impact=hit, depart=depart, land=land, damage=20, energy=7,
                targetAtDeparture=pos(ILLAOI,depart), targetAtLock=target_pos, targetAtLanding=target_at_landing,
                landing=end, travelDistance=distance, firstStepDistance=first_distance,
                initialDuration=float(initial["Duration"]),correctedDuration=float(corrected["Duration"]))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","output"):
        parser.add_argument(name,type=Path)
    args = parser.parse_args()
    clients = sorted(args.run.glob("client-*"))
    assert len(clients) == 4
    registry = Path((args.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    results = [inspect(next((c/"Battlerite/ClientReplays").glob("*.clientreplay")), registry, args.reader, args.actors)
               for c in clients]
    assert all(r == results[0] for r in results)
    with (clients[1]/"mixed-owner-slots.csv").open() as f:
        hud = [r for r in csv.DictReader(f) if r["hero"] == "210" and r["slot"] == "2"]
    check = results[0]
    assert any(r["abilityType"] == str(RECAST) and check["impact"] <= int(r["tick"]) < check["depart"] for r in hud)
    assert any(r["abilityType"] == str(ABILITY) and int(r["tick"]) >= check["land"] and float(r["cooldown"]) == 8
               and float(r["end"]) > 0 for r in hud)
    result = dict(gameplayVersion=410,run=args.run.name,clients=[c.name for c in clients],
                  hostSha256=(args.run/"host-sha256.txt").read_text().strip(),ownerSlot=2,**check)
    args.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
    print("Four native clients agreed on the hit, recast slot, travel flags and landing.")
