"""Verify one native Ulric Q against Ashka E, including the outgoing wave and blind recovery."""
import argparse
import csv
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_radiant_waves import ASHKA, BLIND, MARK, PUSH, RAY, SHIELD, ULRIC
from replay_world import stock_wire


def check(client, registry, object_reader, actor_reader):
    replay, = (client/"Battlerite/ClientReplays").glob("*.clientreplay")
    dash, rebound, impact = 1979824997, 1627967686, 84456417
    rows, coverage = object_histories(replay, registry, object_reader, {SHIELD, RAY, MARK, BLIND, PUSH, dash, rebound, impact}, all_fields=True)
    by_type = lambda kind: [r for r in rows if r["type"] == kind]
    shield, = by_type(SHIELD)
    fist, = by_type(dash)
    ray, = by_type(RAY)
    blind, = by_type(BLIND)
    marker, = by_type(MARK)
    push, = by_type(PUSH)
    first = lambda r: r["samples"][0]["fields"]
    charge = next(s["tick"] for s in shield["samples"] if s["fields"].get("ShieldStacks") == "1")
    assert not coverage.failures and not by_type(rebound) and fist["end"] == charge
    assert any(r["tick"] == charge and first(r).get("Effect") == "5da690ffc13ae9f44b232547a3c0e235" for r in by_type(impact))
    assert shield["tick"] < charge < ray["tick"] == shield["end"] == shield["tick"]+45
    hit, restore = blind["tick"], blind["end"]
    assert marker["tick"] == push["tick"] == hit and ray["tick"] < hit <= ray["end"]
    assert restore == hit+60 and marker["end"] == hit+15 and push["end"] == hit+3
    ability = str(stock_wire(registry, 1389576316))
    for obj in (shield, ray, blind, marker, push):
        assert first(obj)["AbilityType"] == ability and entity(first(obj)["Owner"]) == (210, 1)
    assert all(entity(first(obj)["Target"]) == (212, 1) for obj in (blind, marker, push))
    actors = trace(replay, registry, actor_reader, [charge, hit, restore], [ULRIC, ASHKA], window_only=True)
    assert not actors["unparsedActorEntries"] and not actors["unparsedWorldSnapshots"]
    states = {(s["actor"], s["tick"]): s["fields"] for s in actors["samples"]}
    assert states[212, charge]["IsTravelling"] == "False"
    for tick in (hit-1, hit, restore-1, restore):
        wounded = tick >= hit
        assert float(states[212, tick]["Health"]) == (198 if wounded else 210)
        assert float(states[210, tick]["Energy"]) == (4 if wounded else 0)
        assert float(states[212, tick]["VisionRange"]) == (.8 if hit <= tick < restore else 16)
    with (client/"mixed-owner-slots.csv").open() as stream:
        owner_rows = [r for r in csv.DictReader(stream) if r["viewer"] == r["hero"] == "210" and
                      r["abilityType"] == "1389576316" and shield["tick"] <= int(r["tick"]) <= hit+25]
    if owner_rows:
        assert any(r["slot"] == "3" and r["slots"] == "17" and r["abilities"] == "56" and
                   abs(float(r["end"])-float(first(shield)["ServerCreateTime"])-8) < .15 for r in owner_rows)
    return {"client": client.name, "ulricOwnerHud": bool(owner_rows), "shieldRaised": shield["tick"], "blockedDash": charge,
            "waveFired": ray["tick"], "hit": hit, "knockbackEnded": push["end"], "sightRecovered": restore,
            "damage": 12, "energyGained": 4, "blindVisionRange": .8, "recoveredVisionRange": 16}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("run", "object_reader", "actor_reader", "output"):
        parser.add_argument(key, type=Path)
    args = parser.parse_args()
    registry = Path((args.run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    clients = [check(c, registry, args.object_reader, args.actor_reader) for c in sorted(args.run.glob("client-*"))]
    assert len(clients) == 4 and sum(c["ulricOwnerHud"] for c in clients) == 1
    assert all(all(c[k] == clients[0][k] for k in clients[0] if k not in ("client", "ulricOwnerHud")) for c in clients)
    report = {"gameplayVersion": 410, "scope": "Four local native clients in private Arena. Ulric and Ashka used the normal Q and E inputs.",
              "run": args.run.name, "hostSha256": (args.run/"host-sha256.txt").read_text(), "clients": clients}
    args.output.write_text(json.dumps(report, indent=2)+"\n", encoding="utf8")
    print(clients[0])
