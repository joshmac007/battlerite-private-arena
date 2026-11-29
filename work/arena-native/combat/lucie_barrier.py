"""Index original Barrier casts, recipients, shield changes and removal causes."""
import argparse
import json
from collections import defaultdict
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from lucie_potions import LUCIE
from replay_world import Coverage, snapshots, stock_wire
from trick_shot_impacts import actor_states

BARRIER, BUFF = 1140590804, 658871020
FIRE_STORM, FIREBALL = 29, 645237674


def measure(header, registry, reader, actors):
    replay = Path(header["file"])
    champs = header["championIds"]
    objects, _ = object_histories(replay, registry, reader, {BUFF,FIRE_STORM,FIREBALL}, all_fields=True)
    hist = trace(replay, registry, actors, [], champs, full_history_types=champs)
    state = actor_states(hist, ("Team", "Shield", "Health", "x", "y", "CastingAbilityType"))
    tracks = defaultdict(dict)
    for row in hist["samples"]:
        tracks[row["actor"], row["generation"]][row["tick"]] = row
    wire = stock_wire(registry, BARRIER)
    coverage = Coverage()
    clocks = {t:ms for _,t,ms,_,_ in snapshots(replay.read_bytes(),coverage,registry)}
    if coverage.failures:
        raise ValueError("Incomplete Barrier encounter clocks")
    applications = []
    for obj in objects:
        if obj["type"] != BUFF:
            continue
        fields = obj["samples"][0]["fields"]
        if int(fields["AbilityType"]) != wire:
            continue
        owner, target = entity(fields["Owner"]), entity(fields["Target"])
        start, end = obj["tick"], obj["end"]
        onset = start
        while (state(owner, onset-1) or {}).get("CastingAbilityType") == wire:
            onset -= 1
        target_states = []
        last = None
        for tick in range(start-1, (end or start)+1):
            s = state(target, tick) or {}
            vitals = s.get("Shield"), s.get("Health")
            if vitals != last:
                target_states.append(dict(tick=tick, shield=vitals[0], health=vitals[1]))
            last = vitals
        owner_track = tracks[owner]
        latest = max((tick for tick in owner_track if tick <= start), default=None)
        contacts = []
        for shot in objects:
            hit = shot["end"]
            if shot["type"] == BUFF or hit is None or end is None or not start < hit < end:
                continue
            if (shot.get("removal") or {}).get(-2094430326) != (6,target):
                continue
            contacts.append(dict(tick=hit, projectile=shot["type"], source=entity(shot["samples"][0]["fields"]["Owner"]),
                                 before=state(target,hit-1), after=state(target,hit)))
        applications.append(dict(observedWindup=onset<start, onset=onset if onset<start else None, release=start, end=end, owner=owner, target=target,
            before=state(owner, onset-1), targetAtCast=state(target, onset), rites=owner_track[latest]["equippedBattlerites"] if latest is not None else None,
            duration=float(fields["Duration"]), releaseMillis=obj["millis"], endMillis=obj.get("endMillis"),
            millis=[clocks[t] for t in range(start,end+2)] if end is not None else [],
            removal=obj.get("removal"), shieldAndHealth=target_states, projectileContacts=contacts))
    return dict(recording=replay.name, map=header["map"], applications=applications)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ("headers", "registry", "reader", "actors", "output"):
        cli.add_argument(name, type=Path)
    a = cli.parse_args()
    headers = map(json.loads, a.headers.read_text("utf-8-sig").splitlines())
    records = [measure(h, a.registry, a.reader, a.actors) for h in headers
               if h.get("version") == 410 and LUCIE in h.get("championIds", [])]
    count = sum(len(r["applications"]) for r in records)
    if not count:
        raise ValueError("No observed Barrier applications")
    a.output.write_text(json.dumps(dict(version=410, applications=count, recordings=records), indent=2)+"\n")
    print(f"{count} original Barrier applications")
