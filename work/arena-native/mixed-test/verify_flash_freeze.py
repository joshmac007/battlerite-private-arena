"""Verify both Flash Freeze impacts and the breakable Frozen shell in each native replay."""
import argparse
import json
from pathlib import Path

from verify_frost_bolt import check
from alysia_flash_freeze import ABILITY, ALYSIA, AREA, CHILL, FROZEN, PRISM, THROW, actor_states, entity, object_histories, trace, vector
from alysia_ice_lance import BOLT, SHOT
from replay_world import stock_types

OWNER, ENEMY, ALLY = (200, 1), (210, 1), (212, 1)


def encounter(replay, registry, readers):
    types = stock_types(registry)
    objects, coverage = object_histories(replay, registry, readers / "EntangleReadObjects.exe",
        {THROW, AREA, CHILL, FROZEN, PRISM, BOLT, SHOT}, all_fields=True, precise_vectors=True)
    check(not coverage.failures, "Undecoded snapshots")
    kinds = (ALYSIA, 1422481252)
    history = trace(replay, registry, readers / "GraspCastTrace.exe", [], kinds, full_history_types=kinds)
    at = actor_states(history, ("Health", "Shield", "Energy"))
    def fields(o):
        return o["samples"][0]["fields"]
    def by(kind):
        return [o for o in objects if o["type"] == kind]
    throws, zones, prisms = [by(kind) for kind in (THROW, AREA, PRISM)]
    check(len(throws) == len(zones) == len(prisms) == 2, "Expected two complete E casts")
    impacts = []
    for shot, zone, prism in zip(throws, zones, prisms):
        for o in (shot, zone, prism):
            check(entity(fields(o)["Owner"]) == OWNER and types[int(fields(o)["AbilityType"])] == ABILITY, "Wrong source")
        tick = zone["tick"]
        check(tick == shot["end"] == prism["tick"] == shot["tick"]+24, "Wrong impact time")
        check(vector(fields(shot)["TargetPosition"]) == vector(fields(zone)["Position"]) and
              float(fields(zone)["Radius"]) == float(fields(zone)["InnerRadius"]) == 2.09, "Wrong area")
        check(zone["removal"] == {-1711836732:(1,1)} and zone["end"] == tick+74, "Wrong Snowstorm ending")
        check(entity(fields(prism)["Target"]) == ALLY and at(ALLY,tick)["Shield"] == 30, "Wrong allied shield")
        check(at(ENEMY,tick-1)["Health"]-at(ENEMY,tick)["Health"] == 18 and
              at(OWNER,tick)["Energy"]-at(OWNER,tick-1)["Energy"] == 5, "Wrong impact damage or energy")
        impacts.append(tick)
    first, second = impacts
    check(any(c["tick"] == first and entity(fields(c)["Target"]) == ENEMY and
              float(fields(c)["FrostFactor"]) == .625 for c in by(CHILL)), "Missing clean-hit Chill")
    lance, = by(SHOT)
    check(any(c["tick"] == lance["end"] and c["end"] == second+1 for c in by(CHILL)), "Missing pre-existing Chill")
    frozen, = by(FROZEN)
    check(frozen["tick"] == second and entity(fields(frozen)["Target"]) == ENEMY and
          at(ENEMY,second)["Shield"] == 20, "Wrong Frozen application")
    pulse = second+14
    check(at(ENEMY,pulse-1)["Health"]-at(ENEMY,pulse)["Health"] == 2 and at(ENEMY,pulse)["Shield"] == 20,
          "Snowstorm failed to damage through Frozen")
    hits = [bolt["end"] for bolt in by(BOLT)]
    check(len(hits) == 2 and at(ENEMY,hits[0])["Shield"] == 5 and at(ENEMY,hits[1])["Shield"] == 0 and
          at(ENEMY,hits[1]-1)["Health"]-at(ENEMY,hits[1])["Health"] == 10 and
          frozen["end"] == hits[1] and frozen["removal"] == {-194620140:(1,1)}, "Incorrect Frozen shell break")
    return dict(impactTicks=impacts,damagePerImpact=18,alliedShield=30,cleanHitChill=.625,
                frozenShield=20,pulseThroughFrozen=pulse,boltHits=hits,damageOverflow=10), coverage.decoded


def verify(run, readers):
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    clients = []
    common = None
    for client in sorted(run.glob("client-*")):
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        result, decoded = encounter(replay, registry, readers)
        check(common is None or common == result, "Client encounter results diverge")
        common = result
        clients.append(dict(client=client.name, decoded=decoded, replay=replay.name))
    check(len(clients) == 4, "Missing clients")
    return dict(run=run.name, hostSha256=(run / "host-sha256.txt").read_text().strip(), clients=clients, encounter=common)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("run", "readers", "output"):
        parser.add_argument(key, type=Path)
    args = parser.parse_args()
    args.output.write_text(json.dumps(verify(args.run,args.readers), indent=2)+"\n",encoding="utf8")
