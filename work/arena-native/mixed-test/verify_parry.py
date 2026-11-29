"""Verify Raigon's guard, cursor-directed reflections and empowered follow-up on all seats."""
import argparse
import csv
import json
import math
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from raigon_parry import ABILITY, OTHER_SIDE, measure
from raigon_slicing_winds import measure as winds


def read_client(client, registry, reader, actors, poloma):
    replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
    header = dict(file=str(replay), championIds=[1134478706 if poloma else 1937802518,259914044,1749055646,1496688063], version=410, map="private")
    normal, interrupted = measure(header, registry, reader, actors)["cases"]
    assert normal["end"] - normal["release"] == 45
    assert 0 < interrupted["end"] - interrupted["release"] < 45
    assert normal["endWeakened"] and normal["afterEnd"]["Health"] - normal["beforeEnd"]["Health"] == 4
    assert not interrupted["counters"] and not interrupted["redirects"]
    counter, = normal["counters"]
    assert [attack["owner"] for attack in counter["incoming"]] == [(210,1)]
    assert counter["targets"] == [(214, 1)] and counter["stuns"] == [dict(target=(214,1), duration=.5)]
    target, = [enemy for enemy in counter["enemies"] if enemy["id"] == (214,1)]
    assert target["before"]["Health"] - target["after"]["Health"] == 7
    cards = normal["redirects"]
    assert len(cards) == 2 and len({card["type"] for card in cards}) == 2
    for card in cards:
        assert card["beforeOwner"] == card["originalOwner"] == (214,1) and card["owner"] == (212,1)
        caster = card["caster"]
        assert card["heading"] == [caster["cursorX"], caster["cursorY"]] == [0,-1]
        assert math.dist(card["start"], [caster["x"], caster["y"]]) < .025
    strike, = winds(header, registry, reader)["cases"]
    assert strike["owner"] == (212,1) and normal["end"] < strike["release"] < interrupted["release"]
    assert len(strike["projectiles"]) == 1 and any(charge["sourceAbility"] == ABILITY for charge in strike["charges"])
    phase=None
    if poloma:
        assert interrupted["otherSideCaster"] == (200,1)
        hp=interrupted["beforeEnd"]["Health"]
        assert hp < interrupted["beforeEnd"]["MaxRecoveryHealth"] and interrupted["afterEnd"]["Health"] == hp
        realm=interrupted["otherSide"]
        assert realm["start"]==interrupted["end"]+1 and realm["end"]-realm["start"]==54
        assert realm["beforeExit"]["Health"]==hp and realm["afterExit"]["Health"]>hp
        phase=dict(caster=200, target=212, start=realm["start"], end=realm["end"], healthOnEntry=hp, healthOnExit=realm["afterExit"]["Health"])
    return dict(guard=[normal["release"],normal["end"]], endedEarly=[interrupted["release"],interrupted["end"]], otherSide=phase,
                counterTick=counter["tick"], attackingSeatActor=210, target=214, stunSeconds=.5, damage=7, endHeal=4,
                reflections=[dict(tick=c["tick"], type=c["type"], direction=c["heading"], owner=212, originalOwner=214) for c in cards],
                empoweredPrimaryTick=strike["release"])


def verify(run, reader, actors, output):
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    clients = sorted(run.glob("client-*"))
    poloma=(run / "roster.txt").read_text().split(",")[0].split("+")[0]=="Poloma"
    rows = [read_client(client, registry, reader, actors, poloma) for client in clients]
    assert len(rows) == 4 and all(row == rows[0] for row in rows)
    log = (run / "host.txt").read_text()
    presses = [int(t) for t in re.findall(r"Input tick=(\d+) seat=2 pressed=Ability4\b", log)]
    pattern=r"Input tick=(\d+) seat=0 pressed=Ability2\b" if poloma else r"Input tick=(\d+) seat=2 pressed=Interrupt\b"
    cancel, = [int(t) for t in re.findall(pattern, log)]
    assert len(presses) == 2 and 0 <= rows[0]["endedEarly"][1] - cancel <= (5 if poloma else 2)
    if poloma:
        assert "seat=2 pressed=Interrupt" not in log
    deadlines=set()
    phase_deadlines=set()
    for client in clients:
        with (client / "mixed-owner-slots.csv").open() as f:
            for r in csv.DictReader(f):
                if r["viewer"]!=r["hero"]:
                    continue
                if r["hero"]=="212" and int(r["abilityType"])==ABILITY and float(r["cooldown"])==8:
                    deadlines.add(float(r["end"]))
                if poloma and r["hero"]=="200" and int(r["abilityType"])==OTHER_SIDE and r["slot"]=="1" and float(r["cooldown"])==12:
                    phase_deadlines.add(float(r["end"]))
    deadlines=sorted(deadlines)
    assert len(deadlines) == 3 and deadlines[0] == 0
    if poloma:
        assert "Client 0 controls { Id: 200 Gen: 1} (type 1134478706, team 1)" in log
        assert len(phase_deadlines)==2 and 0 in phase_deadlines and max(phase_deadlines)>0
    output.write_text(json.dumps(dict(version=410, run=run.name, clients=[c.name for c in clients],
        hostSha256=(run/"host-sha256.txt").read_text().strip(), qPresses=presses, interruptInput=dict(tick=cancel,source="Other Side" if poloma else "Raigon"),
        cooldownDeadlines=deadlines, firstSeat=run.joinpath("roster.txt").read_text().split(",")[0],
        otherSideOwnerDeadlines=sorted(phase_deadlines), encounter=rows[0]), indent=2) + "\n")
    print("Four clients agreed on the counter, both redirected cards, end heal, empowered primary and interrupted guard.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("run", "reader", "actors", "output"):
        parser.add_argument(arg, type=Path)
    verify(**vars(parser.parse_args()))
