"""Collect team vitals on center-orb removal from original v410 team matches."""
import argparse
import json
import sqlite3
from pathlib import Path

from cast_trace import object_histories, trace
from trick_shot_impacts import actor_states

ORB, KILLER = 1626604741, -1645283755


def capacity(database, kind):
    row = json.loads(database.execute("select definition_json from objects where id=?", (kind,)).fetchone()[0])
    for field in row["States"]:
        if field["Name"] == "MaxHealth":
            return float(field["Value"])
    for parent in row["BaseTypes"]:
        value = capacity(database, int(parent))
        if value is not None:
            return value


def encounters(header, registry, objects, actors, database):
    replay = Path(header["file"])
    orbs, _ = object_histories(replay, registry, objects, {ORB}, all_fields=True)
    heroes = header["championIds"]
    history = trace(replay, registry, actors, [], heroes, full_history_types=heroes)
    state = actor_states(history, ("Team", "Health", "MaxRecoveryHealth", "Energy"))
    limits = {}
    for row in history["samples"]:
        key = row["actor"], row["generation"]
        limits.setdefault(key, [row["tick"], None, row["type"]])[1] = row["tick"]
    results = []
    for orb in orbs:
        winner = (orb.get("removal") or {}).get(KILLER)
        if winner is None:
            continue
        tick = orb["end"]
        killer = winner[1]
        team = state(killer, tick)["Team"]
        players = []
        for actor, (start, end, champion) in limits.items():
            if start <= tick-1 and tick <= end and state(actor, tick)["Team"] == team:
                players.append(dict(actor=actor, champion=champion, capacity=capacity(database, champion),
                                    before=state(actor, tick-1), after=state(actor, tick)))
        results.append(dict(recording=replay.name, map=header["map"], tick=tick, killer=killer,
                            teamSize=header["teamSize"], players=players))
    return results


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    for arg in ("headers", "registry", "objects", "actors", "database", "output"):
        cli.add_argument(arg, type=Path)
    a = cli.parse_args()
    cases = []
    with sqlite3.connect(a.database) as db:
        for h in map(json.loads, a.headers.read_text("utf-8-sig").splitlines()):
            if h.get("version") == 410 and h.get("teamSize") in (2, 3):
                cases.extend(encounters(h, a.registry, a.objects, a.actors, db))
    if not cases:
        raise ValueError("No attributed original orb breaks")
    a.output.write_text(json.dumps(dict(version=410, cases=cases), indent=2)+"\n", encoding="utf-8")
    print(f"{len(cases)} attributed center orb breaks")
