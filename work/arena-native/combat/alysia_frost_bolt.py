"""Index attributed Frost Bolt releases, impacts and pre-existing Chill in a retail recording."""
import argparse
from bisect import bisect_right
from collections import defaultdict
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from lucie_toxic import RITE_OF_BONES
from replay_world import Coverage, snapshots, stock_types
from trick_shot_impacts import actor_states

ALYSIA, BOLT, CHILL = 613085868, 205791846, 366582494
PRIMARY = (1529787171, 385747261)

def release_aim(history):
    ticks, poses = defaultdict(list), defaultdict(list)
    for sample in history["samples"]:
        key = sample["actor"], sample["generation"]
        fields = sample["fields"]
        if "AimDirectionOffset" not in fields and "AimDirection" not in fields:continue
        pose = poses[key][-1].copy() if poses[key] else {}
        for name in ("AimDirection", "AimDirectionOffset"):
            if name in fields:pose[name] = vector(fields[name])
        if "AimDirectionOffset" in fields:pose["lastOffsetTick"] = sample["tick"]
        poses[key].append(pose)
        ticks[key].append(sample["tick"])
    def lookup(owner, tick):
        index = bisect_right(ticks[owner], tick)-1
        if index<0:raise ValueError("Missing caster aim")
        return poses[owner][index]
    return lookup


def measure(replay, registry, readers, index):
    rec, = [r for r in index["recordings"] if r["recording"] == replay.name]
    releases = {tuple(e["entity"]): e for e in rec["releases"] if e["champion"] == ALYSIA and e["ability"] in PRIMARY}
    champions = {e["champion"] for e in rec["releases"]}
    objs, cov = object_histories(replay, registry, readers/"EntangleReadObjects.exe",
                                 {BOLT, CHILL, RITE_OF_BONES}, all_fields=True, precise_vectors=True)
    if cov.failures:
        raise ValueError("Incomplete object coverage")
    hist = trace(replay, registry, readers/"GraspCastTrace.exe", [], champions, full_history_types=champions)
    aim_at = release_aim(hist)
    state = actor_states(hist, ("x", "y", "Health", "Energy", "Shield", "CastingAbilityType", "CastingAbilityCastTime"))
    clocks = Coverage()
    times = {t:ms for _,t,ms,_,_ in snapshots(replay.read_bytes(),clocks,registry)}
    if clocks.failures:
        raise ValueError("Incomplete world clock")
    kinds = {(s["actor"], s["generation"]):s["type"] for s in hist["samples"]}
    orbs = {tuple(o["entity"]) for o in objs if o["type"] == RITE_OF_BONES}
    types = stock_types(registry)
    shots = []
    for o in objs:
        if o["type"] != BOLT:
            continue
        start, end = o["tick"], o["end"]
        source = releases.pop(tuple(o["entity"]))
        f = o["samples"][0]["fields"]
        owner = entity(f["OriginalOwner"])
        wire = int(f["AbilityType"])
        if (tuple(source["owner"]), source["tick"], source["ability"]) != (owner, start, types[wire]):
            raise ValueError("Release attribution disagrees")
        onset = start
        while (state(owner, onset-1) or {}).get("CastingAbilityType") == wire:
            if onset<start and (state(owner,onset-1) or {}).get("CastingAbilityCastTime",0)>state(owner,onset).get("CastingAbilityCastTime",0)+.01:
                break
            onset -= 1
        removal = o.get("removal") or {}
        target = removal.get(-2094430326, (0, None))[1]
        chilled = [z for z in objs if z["type"] == CHILL and z["tick"] < end <= (z["end"] or end)
                   and entity(z["samples"][0]["fields"]["Target"]) == target]
        pre = state(target, end-1) or {}
        post = state(target, end) or {}
        track = []
        if target in kinds:
            for t in range(start-1,end+1):
                pose = state(target,t)
                track.append([pose["x"], pose["y"]])
        shots.append(dict(onset=onset, release=start, end=end, ability=types[wire], owner=owner, target=target,
                          targetKind="champion" if target in kinds else "orb" if target in orbs else "other" if target else None,
                          equippedRites=source["equippedBattlerites"], direction=vector(f["Direction"]),
                          range=float(f["Range"]), origin=vector(f["StartPosition"]), casterAim=aim_at(owner,start), casterBefore=state(owner, start-1),
                          cooldownPrelude=times.get(onset-1), castClocks=[times[t] for t in range(onset,start+1)],
                          flightClocks=[times[t] for t in range(start,end+1)],targetPoses=track,targetChampion=kinds.get(target),
                          impactEnergyBefore=state(owner,end-1).get("Energy"), impactEnergyAfter=state(owner,end).get("Energy"),
                          targetBefore=pre or None, targetAfter=post or None, chilled=bool(chilled), removal=removal))
    if releases:
        raise ValueError("Missing indexed Frost Bolt releases")
    return dict(recording=replay.name, version=rec["gameplayVersion"], map=rec["map"], decoded=cov.decoded, shots=shots)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("replay", "registry", "readers", "index", "output"):
        parser.add_argument(arg, type=Path)
    a = parser.parse_args()
    a.output.write_text(json.dumps(measure(a.replay, a.registry, a.readers, json.loads(a.index.read_bytes())),
                                   separators=(",", ":"))+"\n", encoding="utf8")
