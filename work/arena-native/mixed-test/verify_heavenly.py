"""Check the landing, empowered primary, projectile and recovery in all four client replays."""
import argparse
import csv
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from raigon_heavenly import measure
from raigon_slicing_winds import measure as wind


def verify(run, reader, actors, output):
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    clients = sorted(run.glob("client-*"))
    observations = []
    for client in clients:
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        header = dict(file=str(replay), championIds=[1937802518, 1749055646, 259914044, 1496688063],
                      version=410, map="private")
        casts = measure(header, registry, reader, actors)["cases"]
        flights = []
        for c in casts:
            losses = {str(e["kind"]): round(e["before"]["Health"]-e["after"]["Health"], 2) for e in c["enemies"]}
            flights.append(dict(release=c["release"], landing=c["land"]-c["release"],
                                recovery=c["end"]-c["release"], charge=c["charges"], snares=c["snares"], losses=losses))
        assert [(c["landing"], c["recovery"], c["charge"]) for c in flights] == [(17, 23, 1), (17, 23, 0)], flights
        targets = [(tuple(e["id"]), flights[0]["losses"][str(e["kind"])]) for e in casts[0]["enemies"]]
        assert sorted(amount for _, amount in targets) == [0, 28]
        assert flights[0]["snares"] == [who for who, amount in targets if amount == 28]
        assert not any(flights[1]["losses"].values()) and not flights[1]["snares"]
        swings = wind(header, registry, reader)
        swing, = swings["cases"]
        projectile, = swing["projectiles"]
        assert swing["ability"] == 482665525 and projectile["tick"] == swing["release"]+1
        observations.append(dict(flights=flights, empoweredRelease=swing["release"], wave=projectile["tick"],
                                 empoweredTarget=swing["meleeTargets"]))
    assert len(observations) == 4 and all(row == observations[0] for row in observations)
    with (clients[1] / "mixed-owner-slots.csv").open() as f:
        slots = [row for row in csv.DictReader(f) if row["hero"] == "210"]
    assert any(row["slot"] == "0" and row["abilityType"] == "482665525" for row in slots)
    assert any(row["slot"] == "2" and row["abilityType"] == "1900368609" and float(row["end"]) > 0 for row in slots)
    report = dict(run=run.name, hostSha256=(run / "host-sha256.txt").read_text().strip(),
                  clients=[c.name for c in clients], ownerEmpoweredHotbar=True, heavenlyCooldownPublished=True,
                  retailLandingOffset=17, retailStatusRemovalOffset=23, **observations[0])
    output.write_text(json.dumps(report, indent=2)+"\n")
    print("Four native replays agreed on both landings, the empowered primary and its projectile.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("run", "reader", "actors", "output"):
        parser.add_argument(arg, type=Path)
    verify(**vars(parser.parse_args()))
