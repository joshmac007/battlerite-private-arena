"""Collect original Clarity throws, landing recipients, and source-attributed dispels."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import snapshots, stock_types
from trick_shot_impacts import actor_states


def measure(header, registry, reader, actors):
    file = Path(header["file"])
    champions = header["championIds"]
    potion, push, ability = 815068150, 39, 1390214444
    observed = {26, 37, 322727625, 1749434834, 1936423581}
    objects, coverage = object_histories(file, registry, reader, observed | {potion, push},
                                         all_fields=True, precise_vectors=True)
    history = trace(file, registry, actors, [], champions, full_history_types=champions)
    bounds, rites = {}, {}
    for sample in history["samples"]:
        actor = sample["actor"], sample["generation"]
        tick = sample["tick"]
        bounds.setdefault(actor, [sample["type"], tick, tick])[2] = tick
        loadout = sample["equippedBattlerites"]
        if loadout is not None:
            changes = rites.setdefault(actor, [])
            if not changes or changes[-1][1] != loadout:
                changes.append((tick, loadout))
        fields = sample["fields"]
        if "IsUnHitable" in fields:
            fields["unhittable"] = int(fields["IsUnHitable"] == "True")
        if "InputDirection" in fields:
            fields["moveX"], fields["moveY"] = vector(fields["InputDirection"])
    state = actor_states(history, ("x", "y", "Team", "Health", "unhittable", "CastingAbilityType", "moveX", "moveY"))
    types = stock_types(registry)
    wire = types.index(ability)
    clocks = {t: ms for _, t, ms, _, _ in snapshots(file.read_bytes(), registry=registry)}
    cases = []
    for shot in (o for o in objects if o["type"] == potion):
        fields = shot["samples"][0]["fields"]
        owner = entity(fields["Owner"])
        start, end = shot["tick"], shot["end"]
        onset = start
        while (state(owner, onset-1) or {}).get("CastingAbilityType") == wire:
            onset -= 1
        targets = [dict(entity=k, champion=champ, before=state(k, end-1), after=state(k, end))
                   for k, (champ, first, last) in bounds.items() if first <= end <= last]
        effects, pushes = [], []
        for o in objects:
            f = o["samples"][0]["fields"]
            source = (o.get("removal") or {}).get(-1133438167)
            if source == (6, tuple(shot["entity"])) and o["end"] == end:
                effects.append(dict(type=o["type"], sourceAbility=types[int(f["AbilityType"])], applied=o["tick"],
                                    target=entity(f["Target"]), owner=entity(f["Owner"]),
                                    mode=o["removal"][1117904551][1], level=o["removal"][-391347891][1]))
            if o["type"] == push and o["tick"] == end and f.get("AbilityType") == str(wire) and entity(f["Owner"]) == owner:
                pushes.append(dict(target=entity(f["Target"]), end=o["end"], endpoint=vector(f["TargetPosition"])))
        loadouts = [v for t, v in rites.get(owner, []) if t <= start]
        cases.append(dict(owner=owner, onset=onset, release=start, impact=end, origin=vector(fields["StartPosition"]),
                          center=vector(fields["TargetPosition"]), rites=loadouts[-1] if loadouts else None,
                          actors=targets, dispels=effects, pushes=pushes,
                          clock=[clocks[t] for t in range(onset-1, end+2)]))
    return dict(version=header["version"], map=header["map"], recording=file.name,
                decodedSnapshots=coverage.decoded, cases=cases)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("headers", "registry", "reader", "actors", "output"):
        parser.add_argument(key, type=Path)
    parser.add_argument("--recording", default="261124-055058.clientreplay")
    args = parser.parse_args()
    headers = map(json.loads, args.headers.read_text("utf-8-sig").splitlines())
    header, = [h for h in headers if h.get("version") == 410 and 467463015 in h["championIds"]
               and Path(h["file"]).name == args.recording]
    report = measure(header, args.registry, args.reader, args.actors)
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
