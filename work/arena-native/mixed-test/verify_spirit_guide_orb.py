"""Read the center-orb drill back from each native client's flushed recording."""
import argparse
import csv
import json
import math
from pathlib import Path

from verify_spirit_guide import ABILITY, ANCHOR, POL, RECAST, SHOT, TRAVEL, entity, object_histories, trace, actor_states, vector
from owner_changes import changes
from replay_world import stock_wire

ORB, SPAWNER, SOUL_BOLT, PUSH = 1626604741, 1033884664, 574221259, 39


def inspect(replay, registry, reader, actor_reader, with_zander=False, check_rewards=False):
    kinds = {ORB, SPAWNER, SHOT, ANCHOR, TRAVEL, SOUL_BOLT, PUSH}
    if with_zander:kinds.update((100153,524050210))
    objects, _ = object_histories(replay, registry, reader, kinds, all_fields=True, precise_vectors=True)
    def of(kind):
        return [o for o in objects if o["type"] == kind]
    spawners = of(SPAWNER)
    shot, = of(SHOT)
    anchor, = of(ANCHOR)
    travel, = of(TRAVEL)
    hit = shot["end"]
    orb, = [o for o in of(ORB) if o["tick"] < hit and (o["end"] or hit+1) > hit]
    first = next(o for o in spawners if o["end"] == orb["tick"])
    assert first["samples"][0]["fields"]["MapObjectId"] == "65"
    assert orb["tick"]-first["tick"] == 600
    assert anchor["tick"] == hit and shot["removal"][-613507725] == (1, 1)
    assert entity(anchor["samples"][0]["fields"]["RecastTarget"]) == tuple(orb["entity"])
    snapshots = {}
    state = {}
    for row in orb["samples"]:
        state.update(row["fields"])
        snapshots[row["tick"]] = dict(state)
    start = snapshots[orb["tick"]]
    assert float(start["Health"]) == 60 and vector(start["Position"]) == [0, 0]
    assert float(snapshots[hit]["Health"]) == 40 and snapshots[hit]["IsTravelling"] == "True"
    assert snapshots[hit+9]["IsTravelling"] == "False"
    pushed = vector(snapshots[hit+9]["Position"])
    assert abs(math.hypot(*pushed)-3.6) < .04
    knockback, = [o for o in of(PUSH) if o["tick"] == hit]
    k = knockback["samples"][0]["fields"]
    assert entity(k["Target"]) == tuple(orb["entity"]) and entity(k["Owner"]) == POL
    assert int(k["AbilityType"]) == stock_wire(registry, ABILITY)
    assert knockback["end"] == hit+9 and math.dist(vector(k["TargetPosition"]), pushed) < .04
    depart, land = travel["tick"], travel["end"]
    actors = trace(replay, registry, actor_reader, [hit, depart, land], [1134478706], full_history_types=[1134478706])
    assert not actors["unparsedWorldSnapshots"] and not actors["unparsedActorEntries"]
    at = actor_states(actors, ("Energy", "x", "y"))
    assert at(POL, hit)["Energy"] == at(POL, hit-1)["Energy"]
    endpoint = vector(next(s["fields"]["TargetPosition"] for s in travel["samples"] if s["tick"] == depart+1))
    landing = [at(POL, land)[k] for k in ("x", "y")]
    assert math.dist(endpoint, landing) < .04 and abs(math.dist(pushed, landing)-.5) < .04
    assert orb["end"] > land
    assert orb["removal"] == {2111706596:(1,1), -1645283755:(6,POL)}
    soul_hits = [b["end"] for b in of(SOUL_BOLT) if b.get("removal") and
                 any(value == (6,tuple(orb["entity"])) for value in b["removal"].values())]
    assert len(soul_hits)>=2 and max(soul_hits)+1==orb["end"]
    assert float(snapshots[max(soul_hits)]["Health"])<=0
    next_spawner = next(o for o in spawners if o["tick"] == orb["end"])
    fresh = next(o for o in of(ORB) if o["tick"] == next_spawner["end"])
    assert fresh["tick"]-next_spawner["tick"] == 600 and fresh["entity"] != orb["entity"]
    assert float(fresh["samples"][0]["fields"]["Health"]) == 60
    result=dict(spawn=orb["tick"], impact=hit, pushedPosition=pushed, depart=depart, land=land,
                polomaLanding=landing, soulBoltHits=soul_hits, destroy=orb["end"], respawn=fresh["tick"])
    if check_rewards:
        end = orb["end"]
        kinds = [1937802518, 1134478706, 1496688063, 1422481252]
        hist = trace(replay,registry,actor_reader,[end],kinds,full_history_types=kinds)
        at = actor_states(hist,("Health","MaxRecoveryHealth","Energy","Team"))
        peers = sorted({(s["actor"],s["generation"]) for s in hist["samples"]})
        states = [(p,at(p,end-1),at(p,end)) for p in peers if at(p,end-1)]
        assert len(states)==4
        winner_team = at(POL,end)["Team"]
        result["teamRewards"] = []
        for peer,before,after in states:
            paid = before["Team"]==winner_team
            assert after["Energy"]==min(100,before["Energy"]+(25 if paid else 0))
            if not paid:
                assert after["Health"]==before["Health"] and after["MaxRecoveryHealth"]==before["MaxRecoveryHealth"]
            result["teamRewards"].append(dict(actor=peer,winningTeam=paid,energyBefore=before["Energy"],
                energyAfter=after["Energy"],healthBefore=before["Health"],healthAfter=after["Health"]))
        assert sum(p["winningTeam"] for p in result["teamRewards"])==2
    if with_zander:
        cards=of(100153)+of(524050210)
        assert len(cards)==2 and all(entity(c["samples"][0]["fields"]["Owner"])==(212,1) for c in cards)
        hits=[c for c in cards if (c["removal"] or {}).get(-2094430326)==(6,tuple(orb["entity"]))]
        assert hits and all(hit+9 < c["end"] < depart for c in hits)
        zander=1496688063
        states=actor_states(trace(replay,registry,actor_reader,[hit,depart],[zander],full_history_types=[zander]))
        first=min(c["end"] for c in hits)
        last=max(c["end"] for c in hits)
        before,after=states((212,1),first-1),states((212,1),last)
        assert after["Health"]-before["Health"]==2*len(hits) and after["Energy"]==before["Energy"]
        assert float(snapshots[last]["Health"])==40-6*len(hits)
        result["trickShot"]=dict(cards=[c["type"] for c in hits],firstHit=first,lastHit=last,orbHealth=float(snapshots[last]["Health"]),
            selfHealing=after["Health"]-before["Health"],energyChange=after["Energy"]-before["Energy"])
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("run", "reader", "actors", "owner_reader", "output"):
        parser.add_argument(field, type=Path)
    parser.add_argument("--team-rewards", action="store_true")
    args = parser.parse_args()
    registry = Path((args.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients = sorted(args.run.glob("client-*"))
    assert len(clients) == 4
    with_zander="Zander" in (args.run/"roster.txt").read_text()
    outcomes = [inspect(next((c/"Battlerite/ClientReplays").glob("*.clientreplay")), registry, args.reader, args.actors, with_zander, args.team_rewards) for c in clients]
    assert all(o == outcomes[0] for o in outcomes)
    result = outcomes[0]
    with (clients[1]/"mixed-owner-slots.csv").open() as file:
        hotbar = [r for r in csv.DictReader(file) if r["hero"]=="210" and r["slot"]=="2"]
    owner_replay=next((clients[1]/"Battlerite/ClientReplays").glob("*.clientreplay"))
    deltas=changes(owner_replay, registry, args.owner_reader, (303,1), result["impact"], result["land"])
    assert not deltas["unparsedSnapshots"]
    switches=[(row["tick"], int(slot["fields"]["SlotId"])) for row in deltas["events"]
              for slot in row["slots"] if slot["index"]==2 and "SlotId" in slot["fields"]]
    with (clients[1]/"mixed-owner-casts.csv").open() as file:
        recast, = [int(r["index"]) for r in csv.DictReader(file) if int(r["type"])==RECAST]
    assert switches==[(result["impact"], recast), (result["depart"], 2)]
    assert any(r["abilityType"]==str(ABILITY) and int(r["tick"])>=result["land"] for r in hotbar)
    report=dict(gameplayVersion=410, run=args.run.name, clients=[c.name for c in clients],
                hostSha256=(args.run/"host-sha256.txt").read_text().strip(), **result)
    args.output.write_text(json.dumps(report, indent=2)+"\n")
    print("Four native replays matched on orb spawn, contact, push, recast, destruction and respawn.")
