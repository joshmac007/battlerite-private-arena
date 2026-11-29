"""Verify a short Searing Fire encounter from each client's own replay and Ashka's owner HUD."""
import argparse
import csv
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories
from fireball_cast_timing import object_state_fields
from owner_changes import changes
from replay_world import stock_types
from searing_fire_evidence import EX, TRAVEL, PURE, PUSH, BOLT


def check(client, registry, reader, owner_reader):
    replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
    types = stock_types(registry)
    objects, coverage = object_histories(replay, registry, reader, {TRAVEL, PURE, PUSH, BOLT})
    assert not coverage.failures
    for obj in objects:
        fields = obj["samples"][0]["fields"]
        assert entity(fields["Owner"]) == (212, 1)
        obj["ability"] = types[int(fields["AbilityType"])]
    travel, = [o for o in objects if o["type"] == TRAVEL]
    buff, = [o for o in objects if o["type"] == PURE]
    push, = [o for o in objects if o["type"] == PUSH]
    shots = [o for o in objects if o["type"] == BOLT]
    release, land, expires = travel["tick"], travel["end"], buff["end"]
    assert travel["ability"] == buff["ability"] == push["ability"] == EX
    assert buff["tick"] == push["tick"] == land and expires == land + 120
    assert entity(buff["samples"][0]["fields"]["Target"]) == (212, 1)
    assert entity(push["samples"][0]["fields"]["Target"]) == (210, 1) and push["end"] == land + 9
    assert [s["ability"] for s in shots] == [1927513947, 1652116917]
    assert all(land < s["tick"] <= s["end"] < expires for s in shots)
    at = [release, land, *(s["end"] for s in shots)]

    def deltas(actor, kind, field):
        wanted = {(tick, actor, 1) for t in at for tick in (t - 1, t)}
        values = object_state_fields(replay, wanted, registry, reader, kind, window_only=True)
        return [float(values[t, actor, 1][1][field]) - float(values[t-1, actor, 1][1][field]) for t in at]

    damage = deltas(210, 1422481252, "Health")
    energy = deltas(212, 1, "Energy")
    assert damage == [0, -10, -15, -15] and energy == [-50, 0, 0, 0], (damage, energy)
    with (client / "mixed-owner-slots.csv").open() as f:
        slots = [r for r in csv.DictReader(f) if r["viewer"] == r["hero"] == "212" and r["slot"] == "0"]
    hud = None
    if slots:
        while_pure = sorted({int(r["abilityType"]) for r in slots if land < int(r["tick"]) < expires})
        afterwards = sorted({int(r["abilityType"]) for r in slots if int(r["tick"]) > expires + 3})
        assert while_pure and set(while_pure) <= {1652116917, 1927513947} and afterwards == [2031258179]
        with (client / "mixed-children.csv").open() as f:
            child, = {(int(r["child"]), int(r["generation"])) for r in csv.DictReader(f)
                      if r["owner"] == r["parent"] == "212" and r["field"] == "AbilityStateSystem"}
        data = changes(replay, registry, owner_reader, child, land, expires + 1)
        assert not data["unparsedSnapshots"] and all("error" not in e for e in data["events"])
        rotations = [(e["tick"], int(s["fields"]["SlotId"])) for e in data["events"]
                     for s in e.get("slots", []) if s["index"] == 0]
        assert rotations == [(land, 7), (shots[0]["tick"], 8), (shots[1]["tick"], 7), (expires, 0)], rotations
        hud = {"sampledTransformedPrimary": while_pure, "restoredPrimary": afterwards, "ownerSlotChanges": rotations}
    return {"client": client.name, "replay": replay.name, "ownerHud": hud,
            "observed": {"release": release, "land": land, "buffExpires": expires, "pushEnds": push["end"],
                         "shotReleases": [s["tick"] for s in shots], "impactTicks": at[2:],
                         "targetHealthChanges": damage, "casterEnergyChanges": energy}}


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "reader", "owner_reader", "output"):
        p.add_argument(name, type=Path)
    a = p.parse_args()
    registry = Path((a.run / "guest-source.txt").read_text()) / "Battlerite/NetworkStructure.bin"
    clients = [check(c, registry, a.reader, a.owner_reader) for c in sorted(a.run.glob("client-*"))]
    assert len(clients) == 4 and all(c["observed"] == clients[0]["observed"] for c in clients)
    assert sum(c["ownerHud"] is not None for c in clients) == 1
    a.output.write_text(json.dumps({"gameplayVersion": 410, "run": a.run.name,
        "scope": "Private native-client encounter on one PC, empty Ashka loadout.",
        "hostSha256": (a.run / "host-sha256.txt").read_text().strip(), "clients": clients}, indent=2) + "\n", encoding="utf8")
    print(clients[0]["observed"])
