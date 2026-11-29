"""Track Zander M2 projectiles, target lists and ownership transitions in an original match."""
import argparse
from bisect import bisect_right
import json
import math
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from trick_shot_impacts import actor_states


ABILITY, MAIN, IMAGE = 1501923214, 1782236708, 465423928
SPACE_IMAGE, PRESTIGE = 1542592337, 1790910122


def targets(value):
    result = [entity(ref) for ref in value.split(",")] if value else []
    if None in result:
        raise ValueError("Unrecognized Grand Conjuration target list: " + value)
    return result


def opponent_tracks(samples):
    states = {}
    by_kind = {}
    for row in samples:
        who = row["actor"], row["generation"]
        state = states.setdefault(who, {})
        state.update(row["fields"])
        if "Team" not in state or "x" not in state:
            continue
        hitable = state.get("IsDead") != "True" and state.get("IsUnHitable") != "True"
        ticks, poses = by_kind.setdefault(row["type"], ([], []))
        ticks.append(row["tick"])
        poses.append((who, int(state["Team"]), [float(state["x"]),float(state["y"])] if hitable else None))
    return by_kind


def flight_inputs(tracks, clock, start, end, team):
    # Prior snapshot positions are independent inputs. Never use the hit list to place an opponent.
    opponents = []
    for kind, (ticks, poses) in tracks.items():
        i = bisect_right(ticks, start-1)-1
        if i < 0 or poses[i][1] == team:
            continue
        who = poses[i][0]
        path = []
        for tick in range(start, end+1):
            pose = poses[bisect_right(ticks, tick-1)-1]
            path.append(pose[2] if pose[0] == who else None)
        opponents.append({"champion":kind, "entity":who, "positions":path})
    return {"millis":[clock[t] - clock[start] for t in range(start, end+1)], "opponents":opponents}


def measure(game, header, object_reader, actor_reader):
    registry = game / "Battlerite/NetworkStructure.bin"
    replay = Path(header["file"])
    objects, _ = object_histories(replay, registry, object_reader, {MAIN, IMAGE, SPACE_IMAGE, PRESTIGE}, all_fields=True, precise_vectors=True)
    shots = [o for o in objects if o["type"] in (MAIN, IMAGE)]
    actor = trace(replay, registry, actor_reader, [t for s in shots for t in (s["tick"],s["end"])], header["championIds"],
                  full_history_types=header["championIds"], include_world_clock=True)
    tracks = opponent_tracks(actor["samples"])
    state = actor_states(actor, ("Health", "Team", "Energy", "x", "y"))
    rites = {(s["actor"], s["generation"], s["tick"]): s["equippedBattlerites"] for s in actor["samples"]}
    wire = stock_wire(registry, ABILITY)
    cases = []
    for shot in shots:
        first = shot["samples"][0]["fields"]
        original = entity(first["OriginalOwner"])
        if int(first["AbilityType"]) != wire or not original or original != entity(first["Owner"]):
            raise ValueError("Unexpected Grand Conjuration launch attribution")
        owner = original
        seen = []
        turns = []
        hits = []
        last_redirect = None
        for sample in shot["samples"]:
            fields, tick = sample["fields"], sample["tick"]
            if "ReflectTime" in fields:
                redirect = float(fields["ReflectTime"]), fields["Direction"], fields["StartPosition"]
                if redirect != last_redirect:
                    updated = entity(fields["Owner"]) if "Owner" in fields else owner
                    turns.append({"tick": tick, "previousOwner": owner, "owner": updated,
                                  "elapsed": redirect[0], "direction": vector(redirect[1]),
                                  "origin": vector(redirect[2])})
                    owner, last_redirect = updated, redirect
            if "Targets" in fields:
                current = targets(fields["Targets"])
                for target in current:
                    if target not in seen:
                        changes = []
                        for at in range(max(shot["tick"],tick-3),tick+1):
                            before, after = state(target, at-1), state(target, at)
                            if before and after and before.get("Health") != after.get("Health"):
                                changes.append({"tick":at, "before":before.get("Health"), "after":after.get("Health")})
                        hits.append({"tick": tick, "target": target, "owner": owner,
                                     "nearbyObservedHealthChanges":changes,
                                     "targetBefore": state(target,tick-1), "targetAfter": state(target,tick),
                                     "ownerBefore": state(owner,tick-1), "ownerAfter": state(owner,tick)})
                seen = current
        cases.append({"release": shot["tick"], "end": shot["end"], "entity": shot["entity"],
                      "type": shot["type"], "originalOwner": original, "caster": state(original,shot["tick"]),
                      "battlerites": rites.get((*original, shot["tick"])), "range": float(first["Range"]),
                      "origin": vector(first["StartPosition"]), "direction": vector(first["Direction"]),
                      "redirects": turns, "hits": hits, "removal": shot.get("removal")})
        cases[-1]["flightInputs"] = flight_inputs(tracks, actor["clockMillis"], shot["tick"], shot["end"]+3, int(first["Team"]))
        if shot["type"] == IMAGE:
            candidates = []
            for summon in objects:
                if summon["type"] not in (SPACE_IMAGE, PRESTIGE) or summon["tick"] > shot["tick"]:
                    continue
                if summon["end"] is not None and summon["end"] <= shot["tick"]:
                    continue
                if entity(summon["samples"][0]["fields"].get("Owner","")) != original:
                    continue
                pose = next((s["fields"]["Position"] for s in reversed(summon["samples"])
                             if s["tick"] <= shot["tick"] and "Position" in s["fields"]), None)
                if pose:
                    candidates.append({"entity":summon["entity"], "type":summon["type"],
                                       "distance":math.dist(vector(pose), cases[-1]["origin"])})
            cases[-1]["activeSummonsByLaunchDistance"] = sorted(candidates, key=lambda s: s["distance"])
    return {"gameplayVersion":header["version"], "recording":replay.name, "map":header["map"],
            "scope":"Redirects retain the observed owner unless an explicit ownership update appears. Target and owner health and energy are net changes that tick. Non-champion vitals and unobserved loadouts remain unknown.",
            "cases":cases}


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for arg in ("game","headers","object_reader","actor_reader","output"):
        p.add_argument(arg,type=Path)
    p.add_argument("--recording",default="261124-053721.clientreplay")
    a = p.parse_args()
    header, = [h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())
               if Path(h["file"]).name == a.recording]
    result = measure(a.game, header, a.object_reader, a.actor_reader)
    a.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
    print(len(result["cases"]), "projectiles with original release and ownership evidence")
