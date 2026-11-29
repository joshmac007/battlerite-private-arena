"""Verify a native Alysia combo from each client's local replay."""
import argparse
import json
import math
from pathlib import Path

from verify_frost_bolt import OWNER, TARGET, check
from alysia_ice_lance import ALYSIA, BOLT, CHILL, LANCE, PRIMARY, SHOT, actor_states, entity, object_histories, trace
from owner_changes import changes
from owner_hotbars import scan
from replay_world import stock_types


def encounter(replay, registry, readers, check_cast_clock=False):
    types = stock_types(registry)
    objects, coverage = object_histories(replay, registry, readers/"EntangleReadObjects.exe",
                                         {BOLT, CHILL, SHOT}, all_fields=True)
    check(not coverage.failures, "Incomplete object stream")
    kinds = (ALYSIA, 467463015)
    hist = trace(replay, registry, readers/"GraspCastTrace.exe", [], kinds, full_history_types=kinds)
    at = actor_states(hist, ("Health", "Energy", "MovementSpeed", "CastingAbilityType",
                            "CastingAbilityCastTime", "CastingAbilityPostCastTime"))
    status, = [o for o in objects if o["type"] == CHILL]
    start, end = status["tick"], status["end"]
    first = status["samples"][0]["fields"]
    check(entity(first["Owner"]) == OWNER and entity(first["Target"]) == TARGET
          and types[int(first["AbilityType"])] == LANCE and float(first["Duration"]) == 1
          and not status.get("removal"), "Wrong Chill source, target or expiry")
    shots = []
    for obj in (o for o in objects if o["type"] != CHILL):
        tick = obj["end"]
        f = obj["samples"][0]["fields"]
        ability = types[int(f["AbilityType"])]
        lance = obj["type"] == SHOT
        boosted = start < tick < end
        damage = at(TARGET, tick-1)["Health"] - at(TARGET, tick)["Health"]
        energy = at(OWNER, tick)["Energy"] - at(OWNER, tick-1)["Energy"]
        check(entity(f["Owner"]) == entity(f["OriginalOwner"]) == OWNER
              and (ability == LANCE if lance else ability in PRIMARY)
              and float(f["Range"]) == (9.5 if lance else 7.4), "Wrong projectile")
        if lance:
            check(f["Targets"] == f["TargetsChilled"] == "", "Nonempty initial Ice Lance targets")
        removal = obj["removal"]
        check(set(removal) == {-2094430326, -845891075} and removal[-2094430326] == (6,TARGET)
              and removal[-845891075][1] > 0, "Missing direct Lucie contact")
        check(damage == ((28 if boosted else 22) if lance else (17 if boosted else 15))
              and energy == (8 if lance else 7), "Incorrect damage or energy")
        shots.append(dict(ability=ability, release=obj["tick"], hit=tick, damage=damage, energy=energy))
    damages = [s["damage"] for s in shots]
    check(damages in ([22,17,17,17,28,15], [22,17,17,17,17,28,15])
          and shots[0]["hit"] == start and shots[-1]["hit"] > end, "Unexpected cast sequence")
    additions = {s["hit"]: .375 if s["ability"] == LANCE else .2 for s in shots}
    factor = 0
    last_hit = start
    max_error = 0
    samples = status["samples"]
    check([s["tick"] for s in samples] == list(range(start, end)), "Missing Chill snapshots")
    for s in samples:
        tick = s["tick"]
        factor = min(1, factor)
        if tick-1-last_hit >= 15:
            factor -= .25/30
        if tick in additions:
            factor += additions[tick]
            last_hit = tick
        max_error = max(max_error, abs(factor-float(s["fields"]["FrostFactor"])))
        check(factor > 0 and abs(float(s["fields"]["ServerCreateTime"])-tick/30) < .021, "Invalid Chill clock")
    speed = [at(TARGET,t)["MovementSpeed"] for t in range(start,end+1)]
    check(max_error < .001 and factor <= .25/30+.000001 and speed[0] == 3.59
          and min(speed) < 3.55 and speed[-1] == 3.75, "Incorrect buildup, slow or recovery")
    cast_bars = []
    for shot in (s for s in shots if check_cast_clock and s["ability"] == LANCE):
        release = shot["release"]
        onset = release
        while types[int(at(OWNER,onset-1)["CastingAbilityType"])] == LANCE:
            onset -= 1
        windup = [at(OWNER,t)["CastingAbilityCastTime"] for t in range(onset,release)]
        expected = [math.floor(i/30*1.086*100+1e-6)/100 for i in range(1,20)]
        check(windup == expected, "Native client received a different Ice Lance windup")
        post = [at(OWNER,t)["CastingAbilityPostCastTime"] for t in range(release,release+3)]
        check(post == [0,.03,.06] and all(types[int(at(OWNER,t)["CastingAbilityType"])] == LANCE
              for t in range(release,release+3)) and at(OWNER,release+3)["CastingAbilityType"] == 0,
              "Native client received a different recovery")
        cast_bars.append(dict(onset=onset, release=release, windup=windup, recovery=post))
    result = dict(shots=shots, start=start, end=end, samples=len(samples), maxFactorError=max_error,
                  initialSpeed=speed[0], minimumSpeed=min(speed), recoveredSpeed=speed[-1])
    if check_cast_clock:result["castBars"] = cast_bars
    return result, coverage.decoded


def verify(run, readers, check_cast_clock=False):
    registry = Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients = []
    common = None
    for client in sorted(run.glob("client-*")):
        replay, = (client/"Battlerite/ClientReplays").glob("*.clientreplay")
        result, decoded = encounter(replay, registry, readers, check_cast_clock)
        check(common is None or common == result, "Client replay disagreement")
        clients.append(dict(client=client.name, replay=replay.name, decoded=decoded))
        common = result
    check(len(clients) == 4, "Missing native client")
    replay, = (run/"client-1/Battlerite/ClientReplays").glob("*.clientreplay")
    reader = run.parents[1]/"owner-tests/OwnerStudy.exe"
    meta, tables = scan((dict(file=str(replay), version=410, map=""), registry.parents[1], reader, {ALYSIA}))
    candidate, = [c for c in meta["candidates"] if tuple(c["owner"]) == OWNER]
    check(tables[candidate["table"]]["boundTypes"][:2] == [PRIMARY[0], LANCE], "Incorrect native HUD bindings")
    shots = common["shots"]
    hud = changes(replay, registry, reader, tuple(candidate["child"]), shots[0]["release"]-20, shots[-1]["hit"])
    check(not hud["unparsedSnapshots"] and all("error" not in e for e in hud["events"]), "Incomplete owner data")
    cooldowns = [(e["tick"],float(a["fields"]["CooldownEndTime"])) for e in hud["events"]
                 for a in e["abilities"] if a["type"] == LANCE and "CooldownEndTime" in a["fields"]]
    check([t for t,_ in cooldowns] == [s["release"] for s in shots if s["ability"] == LANCE]
          and all(abs(v-t/30-4.1)<.11 for t,v in cooldowns), "Wrong Ice Lance cooldown")
    return dict(run=run.name, hostSha256=(run/"host-sha256.txt").read_text().strip(), clients=clients,
                encounter=common, ownerCooldowns=cooldowns)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "readers", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--cast-clock", action="store_true", help="Verify the updated native windup and recovery fields")
    args = parser.parse_args()
    args.output.write_text(json.dumps(verify(args.run, args.readers, args.cast_clock), indent=2)+"\n", encoding="utf8")
