"""Check the private Riposte encounter from each client and the Raigon owner's Q slot."""
import argparse
import csv
import json
import re
import sys
from itertools import groupby
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from raigon_riposte import PARRY_ABILITY, RAIGON, RECAST, measure
from raigon_sword_slash import WEAKEN
from attributed_casts import entity
from cast_trace import object_histories
from replay_world import stock_wire


def verify(run, reader, actors, output):
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    rows = []
    owners = []
    for client in sorted(run.glob("client-*")):
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        header = dict(file=str(replay), championIds=[1134478706, 259914044, 1749055646, 1496688063], version=410, map="private")
        guard, empty = measure(header, registry, reader, actors)["cases"]
        spin = guard["spin"]
        assert spin and guard["end"] <= spin["start"] and len(guard["windows"]) == 3
        assert all(w["start"] <= spin["start"] <= w["end"] for w in guard["windows"])
        assert all(w["slot"] == 3 for w in guard["windows"])
        assert empty["spin"] is None and not empty["windows"]
        hits = [dict(tick=h["tick"], target=h["target"], damage=round(h["before"]["Health"]-h["after"]["Health"], 2),
                     stun=h["duration"]) for h in spin["hits"]]
        debuffs,_ = object_histories(replay,registry,reader,{WEAKEN},all_fields=True)
        weakened = [(o["tick"],o["end"]) for o in debuffs if entity(o["samples"][0]["fields"]["Target"]) == guard["owner"]]
        for offset in (1, 8):
            pulse = [h for h in hits if h["tick"] == spin["start"] + offset]
            assert {h["target"] for h in pulse} == {(210, 1), (214, 1)}
            expected = 2.5 if any(a <= pulse[0]["tick"] < b for a,b in weakened) else 5
            assert all(h["damage"] == expected and abs(h["stun"] - .3) < .001 for h in pulse)
        assert len(hits) == 4 and spin["end"] - spin["start"] == 8
        rows.append(dict(guard=[guard["start"],guard["end"]], windows=guard["windows"], spin=[spin["start"],spin["end"]],
                         hits=hits, weaken=weakened, emptyGuard=[empty["start"],empty["end"]]))
        with (client / "mixed-owner-slots.csv").open() as f:
            slots = [r for r in csv.DictReader(f) if r["viewer"] == r["hero"] == "212" and r["slot"] == "3"]
        if slots:
            assert [ability for ability,_ in groupby(int(r["abilityType"]) for r in slots)] == [PARRY_ABILITY,RECAST,PARRY_ABILITY]
            base = [r for r in slots if int(r["abilityType"]) == PARRY_ABILITY and guard["start"] <= int(r["tick"]) < empty["start"]]
            assert any(int(r["tick"]) < spin["start"] for r in base) and any(int(r["tick"]) >= spin["end"] for r in base)
            deadline, = {float(r["end"]) for r in base}
            assert deadline > 0 and all(float(r["cooldown"]) == 8 for r in base)
            characters,_ = object_histories(replay,registry,reader,{RAIGON},all_fields=True)
            recast_wire = str(stock_wire(registry,RECAST))
            slot_index, = {int(r["abilityIndex"]) for r in slots if int(r["abilityType"]) == RECAST}
            cast_ticks = [s["tick"] for c in characters if tuple(c["entity"]) == guard["owner"] for s in c["samples"]
                          if s["fields"].get("CastingAbilityType") == recast_wire and int(s["fields"]["CastingAbilityIndex"]) == slot_index]
            assert cast_ticks and guard["windows"][0]["start"] <= min(cast_ticks) <= max(cast_ticks) < spin["start"]
            owners.append(dict(client=client.name,castTicks=cast_ticks,slotIndex=slot_index,parryCooldownDeadline=deadline))
    assert len(rows) == 4 and all(r == rows[0] for r in rows) and len(owners) == 1
    presses = [int(t) for t in re.findall(r"Input tick=(\d+) seat=2 pressed=Ability4\b", (run/"host.txt").read_text())]
    assert len(presses) == 4 and rows[0]["emptyGuard"][0] < presses[-1] < rows[0]["emptyGuard"][1]
    if rows[0]["guard"][1] < rows[0]["spin"][0]:
        assert rows[0]["guard"][1] < presses[1]
    output.write_text(json.dumps(dict(version=410, run=run.name, clients=len(rows), hostSha256=(run/"host-sha256.txt").read_text().strip(),
                                      qPresses=presses, owner=owners[0], encounter=rows[0]), indent=2)+"\n")
    print("Four clients agreed on two targets per pulse and the empty guard. The owner retained the initial Parry cooldown.")


if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","reader","actors","output"):
        parser.add_argument(arg,type=Path)
    verify(**vars(parser.parse_args()))
