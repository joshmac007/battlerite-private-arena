"""Verify phase, projectile contacts, healing and haste in each native client recording."""
import argparse
import csv
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from other_side_evidence import ABILITY, BUFF
from replay_world import stock_wire
from trick_shot_impacts import actor_states

BOLT = 574221259
ILLAOI, WALKER, POLOMA = (200, 1), (210, 1), (212, 1)


def inspect(replay, registry, reader, actors):
    objects, _ = object_histories(replay, registry, reader, {BUFF, BOLT}, all_fields=True)
    buffs = [o for o in objects if o["type"] == BUFF]
    shots = [o for o in objects if o["type"] == BOLT]
    types = [1937802518, 1134478706, 1455985392]
    history = trace(replay, registry, actors, [b["tick"] for b in buffs], types, full_history_types=types)
    assert not history["unparsedWorldSnapshots"] and not history["unparsedActorEntries"]
    vitals = actor_states(history, ("Health", "MaxRecoveryHealth", "MovementSpeed"))
    flags = {}
    for row in history["samples"]:
        key = row["tick"], (row["actor"], row["generation"])
        flags.setdefault(key, {}).update(row["fields"])
    phases = []
    assert len(buffs) == 2
    for b, (owner, target, duration, multiplier) in zip(buffs, [(POLOMA, ILLAOI, 54, 1.4), (WALKER, WALKER, 69, 1.6)]):
        start, end = b["tick"], b["end"]
        f = b["samples"][0]["fields"]
        assert entity(f["Owner"]) == owner and entity(f["Target"]) == target
        assert int(f["AbilityType"]) == stock_wire(registry, ABILITY)
        assert end - start == duration and math.isclose(float(f["Duration"]), duration/30)
        assert b["removal"][-1194366619] == (1, 1)
        normal = vitals(target, start - 1)["MovementSpeed"]
        for t in range(start - 1, end + 1):
            active = start <= t < end
            for peer in (ILLAOI, WALKER, POLOMA):
                for field in ("IsUnHitable", "IsImmaterial"):
                    assert flags[t, peer][field] == str(active and peer == target), (t, peer, field)
            assert math.isclose(vitals(target, t)["MovementSpeed"], normal * (multiplier if active else 1))
        phases.append(dict(owner=owner, target=target, start=start, end=end, ticks=duration,
                           ordinarySpeed=normal, phasedSpeed=vitals(target, start)["MovementSpeed"]))
    first, second = buffs
    assert all(entity(s["samples"][0]["fields"]["Owner"]) == WALKER for s in shots)
    def hit(s):
        return s["removal"][-2094430326][1]
    approach = [s for s in shots if s["end"] < first["tick"]]
    prior = [s for s in approach if hit(s) == ILLAOI]
    assert len(prior) >= 5
    ceilings = []
    for s in prior:
        t = s["end"]
        before, after = vitals(ILLAOI, t-1), vitals(ILLAOI, t)
        assert after["Health"] == before["Health"] - 10
        assert after["MaxRecoveryHealth"] == min(before["MaxRecoveryHealth"], after["Health"] + 40)
        ceilings.append(after["MaxRecoveryHealth"])
    assert ceilings[-1] < ceilings[0]
    through, = [s for s in shots if first["tick"] <= s["tick"] < first["end"]]
    t = through["end"]
    assert t < first["end"] and hit(through) == POLOMA
    assert vitals(POLOMA, t)["Health"] == vitals(POLOMA, t-1)["Health"] - 10
    assert vitals(ILLAOI, t)["Health"] == vitals(ILLAOI, t-1)["Health"]
    next_shot = next(s for s in shots if s["tick"] >= first["end"])
    assert hit(next_shot) == ILLAOI
    assert not any(second["tick"] <= s["tick"] < second["end"] for s in shots)
    heals = []
    for peer in (ILLAOI, POLOMA):
        end = first["end"]
        before, after = vitals(peer, end-1), vitals(peer, end)
        assert after["MaxRecoveryHealth"] == before["MaxRecoveryHealth"]
        assert before["Health"] < after["Health"] == min(before["Health"] + 12, before["MaxRecoveryHealth"])
        heals.append(dict(target=peer, before=before["Health"], after=after["Health"], ceiling=after["MaxRecoveryHealth"]))
    return dict(phases=phases, passingProjectile=dict(launch=through["tick"], impact=t, hit=hit(through)),
                approachHits=[hit(s) for s in approach], exitHeals=heals,
                recoveryCeilingsAfterHits=ceilings, firstSubsequentHit=hit(next_shot))


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for arg in ("run", "reader", "actors", "output"):
        p.add_argument(arg, type=Path)
    args = p.parse_args()
    registry = Path((args.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients = sorted(args.run.glob("client-*"))
    assert len(clients) == 4
    results = [inspect(next((c/"Battlerite/ClientReplays").glob("*.clientreplay")), registry,
                       args.reader, args.actors) for c in clients]
    assert all(r == results[0] for r in results)
    for c, peer in zip(clients[1:3], (WALKER, POLOMA)):
        with (c/"mixed-owner-slots.csv").open() as stream:
            hud = [r for r in csv.DictReader(stream) if int(r["hero"]) == peer[0] and
                   int(r["abilityType"]) == ABILITY and float(r["end"]) > 0]
        assert hud and all(int(r["slot"]) == 1 and float(r["cooldown"]) == 12 for r in hud)
    report = dict(gameplayVersion=410, clients=[c.name for c in clients], run=args.run.name,
                  hostSha256=(args.run/"host-sha256.txt").read_text().strip(), hudSlot=1, cooldown=12, **results[0])
    args.output.write_text(json.dumps(report, indent=2)+"\n", encoding="utf8")
    print("Four native client replays agreed on both phases, speed, passing bolt, healing and recovery ceilings.")
