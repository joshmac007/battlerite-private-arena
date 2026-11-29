"""Reconstruct Thorn's Entangling Roots casts and the events that ended each root."""
import argparse
import json
import math
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from lucie_toxic import BOLT, RITE_OF_BONES, TOXIC, orb_track
from replay_world import stock_wire, snapshots
from trick_shot_impacts import actor_states


def encounters(header, registry, reader, actors):
    recording = Path(header["file"])
    projectile, root, clarity = 78542358, 1936423581, 815068150
    objects, coverage = object_histories(recording, registry, reader, {projectile, root, clarity, RITE_OF_BONES, BOLT, TOXIC},
                                         all_fields=True, precise_vectors=True)
    orbs = orb_track(objects)
    champions = header["championIds"]
    hist = trace(recording, registry, actors, [], champions, full_history_types=champions)
    bounds, loadouts = {}, {}
    for s in hist["samples"]:
        key = s["actor"], s["generation"]
        bounds.setdefault(key, [s["type"], s["tick"], s["tick"]])[2] = s["tick"]
        rites = s["equippedBattlerites"]
        if rites is not None:
            changes = loadouts.setdefault(key, [])
            if not changes or changes[-1][1] != rites:
                changes.append((s["tick"], rites))
        if "IsUnHitable" in s["fields"]:
            s["fields"]["unhittable"] = int(s["fields"]["IsUnHitable"] == "True")
        for name in ("Velocity", "InputDirection"):
            if name in s["fields"]:
                s["fields"][name+"Length"] = math.hypot(*vector(s["fields"][name]))
    at = actor_states(hist, ("x", "y", "CastingAbilityType", "CastingAbilityCastTime", "Health",
                             "Shield", "Energy", "Team", "unhittable", "MaxRecoveryHealth"))
    movement = actor_states(hist, ("MovementSpeed","InputDirectionLength","VelocityLength"))
    times = {t: ms for _, t, ms, _, _ in snapshots(recording.read_bytes(), registry=registry)}
    wire = stock_wire(registry, 571225273)
    cases = []
    for shot in (o for o in objects if o["type"] == projectile):
        start, hit = shot["tick"], shot["end"]
        fields = shot["samples"][0]["fields"]
        owner = entity(fields["Owner"])
        onset = start
        while (at(owner, onset-1) or {}).get("CastingAbilityType") == wire:
            onset -= 1
        buffs = [o for o in objects if o["type"] == root and o["tick"] == hit
                 and entity(o["samples"][0]["fields"]["Owner"]) == owner]
        buff = None
        if buffs:
            status, = buffs
            end, reason = status["end"], status["removal"]
            target = entity(status["samples"][0]["fields"]["Target"])
            pot = next((o for o in objects if o["type"] == clarity and o["end"] == end
                        and reason.get(-1133438167) == (6, tuple(o["entity"]))), None)
            potion_fields = pot["samples"][0]["fields"] if pot else {}
            buff = dict(target=target, end=end, reason=reason, clarityRelease=pot["tick"] if pot else None,
                        clarityCenter=vector(potion_fields["TargetPosition"]) if pot else None,
                        clarityOrigin=vector(potion_fields["StartPosition"]) if pot else None,
                        targetVitals=[at(target, t) for t in range(hit-1, end+1)],
                        casterVitals=[at(owner, t) for t in range(hit-1, end+1)])
        enemies = [dict(actor=k, champion=champ, track=[at(k, t) for t in range(start-1, hit+1)])
                   for k, (champ, first, last) in bounds.items()
                   if first < start <= last and at(k, start)["Team"] != at(owner, start)["Team"]]
        last = buff["end"] if buff else hit
        walk = []
        for t in range(onset, start+12):
            movement_state = movement(owner, t) or {}
            if movement_state.get("InputDirectionLength", 0)>.9 and movement_state.get("MovementSpeed", 0)>0:
                walk.append(dict(tick=t, fraction=movement_state["VelocityLength"]/movement_state["MovementSpeed"]))
        toxic_cast = None
        for toxin in (o for o in objects if o["type"] == TOXIC and onset <= o["tick"] <= hit):
            if entity(toxin["samples"][0]["fields"]["Target"]) != owner:
                continue
            for bolt in (o for o in objects if o["type"] == BOLT and o["end"] == toxin["tick"]):
                f = bolt["samples"][0]["fields"]
                lucie = entity(f["Owner"])
                if lucie != entity(toxin["samples"][0]["fields"]["Owner"]):
                    continue
                toxic_start = bolt["tick"]
                while (at(lucie, toxic_start-1) or {}).get("CastingAbilityType") == stock_wire(registry, 417414898):
                    toxic_start -= 1
                if toxic_start >= onset:
                    toxic_cast = dict(onset=toxic_start, release=bolt["tick"], hit=toxin["tick"], direction=vector(f["Direction"]),
                                      owner=lucie, caster=at(lucie, bolt["tick"]))
        cases.append(dict(onset=onset, release=start, hit=hit, origin=vector(fields["StartPosition"]),
                          direction=vector(fields["Direction"]), owner=owner, caster=at(owner, start),
                          rites=next((r for t,r in reversed(loadouts.get(owner, [])) if t<=start), None),
                          shotRemoval=shot["removal"], enemies=enemies, root=buff,toxic=toxic_cast,
                          casterTrack=[at(owner,t) for t in range(start-1,hit+1)], movement=walk,
                          orb=[orbs.get(t) for t in range(start-1,hit+1)],
                          clock=[times[t] for t in range(onset-1, max(last+2,start+12))]))
    return dict(version=header["version"], map=header["map"], recording=recording.name,
                decodedSnapshots=coverage.decoded, cases=cases)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("headers", "registry", "reader", "actors", "output"):
        p.add_argument(name, type=Path)
    a = p.parse_args()
    rows = [encounters(h, a.registry, a.reader, a.actors)
            for h in map(json.loads, a.headers.read_text("utf-8-sig").splitlines())
            if h.get("version")==410 and 1463164578 in h["championIds"]]
    a.output.write_text(json.dumps(rows, indent=2)+"\n", encoding="utf8")
