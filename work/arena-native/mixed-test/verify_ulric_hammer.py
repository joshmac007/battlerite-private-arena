"""Check the private native-client hammer sequence, damage, energy, recharge and owner slot."""
import argparse
import csv
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_ulric_hammers import ASHKA, STUN, SWINGS, ULRIC
from owner_changes import changes
from replay_world import stock_wire


def check(client, registry, object_reader, actor_reader, owner_reader):
    replay, = (client/"Battlerite/ClientReplays").glob("*.clientreplay")
    rows, _ = object_histories(replay, registry, object_reader, set(SWINGS) | {STUN}, all_fields=True)
    swings = [r for r in rows if r["type"] in SWINGS]
    assert [r["type"] for r in swings] == [7318554, 1712573697, 290039574, 7318554]
    ticks = [r["tick"] for r in swings]
    assert all(20 <= b-a <= 22 for a, b in zip(ticks[:2], ticks[1:3]))
    recharge = ticks[0]+240
    assert ticks[2] < recharge < ticks[3]
    stuns = [r for r in rows if r["type"] == STUN]
    assert [r["tick"] for r in stuns] == [ticks[0], ticks[3]]
    for r in swings + stuns:
        f = r["samples"][0]["fields"]
        assert entity(f["Owner"]) == (210, 1)
        assert f["AbilityType"] == str(stock_wire(registry, SWINGS.get(r["type"], 850881741)))
        if r["type"] == STUN:
            assert float(f["Duration"]) == .5 and r["end"] == r["tick"]+15 and entity(f["Target"]) == (212, 1)
        else:
            assert entity(f["TargetsHit"]) == (212, 1) and r["end"] == r["tick"]+9
    actors = trace(replay, registry, actor_reader, ticks+[recharge], [ULRIC, ASHKA], window_only=True)
    assert not actors["unparsedActorEntries"] and not actors["unparsedWorldSnapshots"]
    states = {(s["actor"], s["tick"]): s["fields"] for s in actors["samples"]}
    for tick, damage, gain in zip(ticks, [20, 10, 10, 20], [5, 6, 6, 5], strict=True):
        assert float(states[212, tick-1]["Health"])-float(states[212, tick]["Health"]) == damage
        assert float(states[210, tick]["Energy"])-float(states[210, tick-1]["Energy"]) == gain
    assert [states[210, t]["Rage"] for t in (ticks[0]-1, ticks[0], recharge-1, recharge, ticks[3])] == ["1","0","0","1","0"]
    with (client/"mixed-owner-slots.csv").open() as stream:
        slots = {int(r["abilityType"]) for r in csv.DictReader(stream) if r["viewer"] == r["hero"] == "210" and r["slot"] == "0"}
    bindings = []
    if slots:
        assert {850881741, 2014529482} <= slots <= set(SWINGS.values())
        with (client/"mixed-children.csv").open() as stream:
            child, = {(int(r["child"]), int(r["generation"])) for r in csv.DictReader(stream)
                      if r["owner"] == r["actor"] == "210" and r["field"] == "AbilityStateSystem"}
        delta = changes(replay, registry, owner_reader, child, ticks[0]-1, ticks[-1]+5)
        assert not delta["unparsedSnapshots"] and all("error" not in e for e in delta["events"])
        bindings = [[e["tick"], int(row["fields"]["SlotId"])] for e in delta["events"]
                    for row in e["slots"] if row["index"] == 0 and "SlotId" in row["fields"]]
        assert bindings == [[ticks[0],0], [ticks[1],1], [ticks[2],0], [recharge,55], [ticks[3],0]]
    return {"client": client.name, "ownerSlotChecked": bool(slots), "ownerBindingChanges": bindings, "releases": ticks, "recharge": recharge,
            "damage": [20,10,10,20], "energyGained": [5,6,6,5], "stunTicks": [15,0,0,15]}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("run", "object_reader", "actor_reader", "owner_reader", "output"):
        parser.add_argument(key, type=Path)
    args = parser.parse_args()
    registry = Path((args.run/"guest-source.txt").read_text())/"Battlerite/NetworkStructure.bin"
    clients = [check(c, registry, args.object_reader, args.actor_reader, args.owner_reader) for c in sorted(args.run.glob("client-*"))]
    assert len(clients) == 4 and sum(c["ownerSlotChecked"] for c in clients) == 1
    assert all(c["releases"] == clients[0]["releases"] and c["recharge"] == clients[0]["recharge"] for c in clients)
    report = {"gameplayVersion": 410, "run": args.run.name, "hostSha256": (args.run/"host-sha256.txt").read_text().strip(),
              "scope": "Four local private native clients. Ulric held M1 for three swings and pressed again after the natural recharge. Ordinary unbuffed hits on Ashka and the owner's M1 bindings were checked.", "clients": clients}
    args.output.write_text(json.dumps(report, indent=2)+"\n", encoding="utf8")
    print(clients[0])
