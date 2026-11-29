"""Verify both directions of Lucie's dispel from each native client's recording."""
import argparse
import csv
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from trick_shot_impacts import actor_states


def verify(replay, registry, reader, actor_reader):
    area, blaze, barbs, push = 815068150, 1749434834, 322727625, 39
    ordinary, empowered = 645237674, 408290768
    types = {area, blaze, barbs, push, ordinary, empowered}
    objects, coverage = object_histories(replay, registry, reader, types, all_fields=True)
    casts = [o for o in objects if o["type"] == area]
    if len(casts) != 2:
        raise ValueError("Expected both Clarity casts")
    champions = [1, 467463015, 1606711539]
    history = trace(replay, registry, actor_reader, [], champions, full_history_types=champions)
    at = actor_states(history, ("Health", "x", "y"))
    events = []
    for shot, status, mode, recipient in zip(casts, [blaze, barbs], [2, 1], [(210, 1), (212, 1)]):
        hit = shot["end"]
        owner = entity(shot["samples"][0]["fields"]["Owner"])
        payload = {1571808440: (1, 1), -391347891: (2, 4), 1117904551: (2, mode),
                   -1133438167: (6, tuple(shot["entity"]))}
        effect, = [o for o in objects if o["type"] == status and o["end"] == hit and o["removal"] == payload]
        target = entity(effect["samples"][0]["fields"]["Target"])
        delta = round(at(target, hit)["Health"] - at(target, hit-1)["Health"], 2)
        if owner != (200, 1) or target != recipient or delta != (-10 if mode == 2 else 10) or hit-shot["tick"] != 17:
            raise ValueError(f"Dispel mismatch at {hit}")
        pushes = [o for o in objects if o["type"] == push and o["tick"] == hit and
                  o["samples"][0]["fields"]["AbilityType"] == str(stock_wire(registry, 1390214444))]
        if mode == 2:
            pushed, = pushes
            if entity(pushed["samples"][0]["fields"]["Target"]) != target or pushed["end"]-hit != 11:
                raise ValueError("Enemy knockback")
        elif pushes:
            raise ValueError("Friendly knockback")
        event = dict(release=shot["tick"], impact=hit, target=target, type=status, dispelMode=mode,
                     serverCastSeconds=float(shot["samples"][0]["fields"]["ServerCreateTime"]), healthDelta=delta)
        if mode == 2:
            center = vector(shot["samples"][0]["fields"]["TargetPosition"])
            start = [at(target, hit)[k] for k in ("x", "y")]
            endpoint = vector(pushed["samples"][0]["fields"]["TargetPosition"])
            radial = math.dist(start, center)
            expected = [v + 3*(v-c)/radial + walk for v, c, walk in zip(start, center, (1, 0))]
            final = [at(target, pushed["end"])[k] for k in ("x", "y")]
            if math.dist(expected, endpoint) > .04 or math.dist(final, endpoint) > .02:
                raise ValueError("Moving Ashka knockback endpoint")
            event.update(landedAt=final, announcedEndpoint=endpoint)
        events.append(event)
    restored, = [o for o in objects if o["type"] == ordinary and events[0]["impact"] < o["tick"] < events[1]["release"]]
    if entity(restored["samples"][0]["fields"]["Owner"]) != (210, 1) or any(o["type"] == empowered for o in objects):
        raise ValueError("Ashka fired the wrong primary after the dispel")
    return dict(events=events, nextFireball=restored["tick"]), coverage.decoded


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "reader", "actor_reader", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    registry = Path((args.run / "guest-source.txt").read_text()) / "Battlerite/NetworkStructure.bin"
    clients, previous, owner_deadlines = [], None, []
    for folder in sorted(args.run.glob("client-*")):
        replay, = (folder / "Battlerite/ClientReplays").glob("*.clientreplay")
        result, decoded = verify(replay, registry, args.reader, args.actor_reader)
        if previous is not None and result != previous:
            raise ValueError(f"{folder.name} diverges")
        previous = result
        clients.append(dict(client=folder.name, recording=replay.name, decodedSnapshots=decoded))
        with (folder / "mixed-owner-slots.csv").open() as f:
            slots = [r for r in csv.DictReader(f) if r.get("viewer") == r.get("hero") == "200"
                     and r.get("abilityType") == "1390214444"]
        if slots:
            for event in result["events"]:
                sample = next(r for r in slots if int(r["tick"]) >= event["impact"])
                end = float(sample["end"])
                if sample["slot"] != "3" or float(sample["cooldown"]) != 8 or abs(end-event["serverCastSeconds"]-8) > .055:
                    raise ValueError("Lucie's owner Q slot or cooldown deadline")
                owner_deadlines.append(end)
    if len(clients) != 4 or len(owner_deadlines) != 2:
        raise ValueError("Four independent clients and Lucie's two owner cooldowns required")
    report = dict(run=args.run.name, hostSha256=(args.run / "host-sha256.txt").read_text().strip(),
                  roster=(args.run / "roster.txt").read_text(), clients=clients, ownerCooldownEnds=owner_deadlines, **previous)
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
