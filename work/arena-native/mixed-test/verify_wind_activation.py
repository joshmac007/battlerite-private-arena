"""Verify both EX bindings, payment, cancellation, the charge cap and native owner hotbar."""
import argparse
import csv
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from raigon_slicing_winds import measure as measure_waves
from raigon_wind_activation import ACTIVATE, PRIMARIES, RAIGON, measure
from cast_trace import object_histories


def verify(run, reader, actors, output):
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    clients = sorted(run.glob("client-*"))
    host = (run / "host.txt").read_text()
    inputs = [(int(tick), keys) for tick, keys in re.findall(r"Input tick=(\d+) seat=1 pressed=([^\r\n]+)",host)]
    unfunded = next(tick for tick, keys in inputs if keys == "Ability1, EX")
    first_primary = next(tick for tick, keys in inputs if keys == "Ability1" and tick > unfunded)
    observations = []
    for client in clients:
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        casts = measure(replay, registry, reader, actors)["casts"]
        assert len(casts) == 3, casts
        cancelled, first, second = casts
        assert cancelled["release"] is None and cancelled["clear"] < first["start"]
        assert cancelled["startingEnergy"] == first["startingEnergy"] >= 50
        for c in (first, second):
            assert c["release"] is not None and c["energyBefore"]-c["energyAfter"] == 25
            assert c["clear"]-c["release"] == 6
        assert second["energyBefore"] == first["energyAfter"]
        assert first["stance"] == 2019991535 and second["stance"] is None
        evidence = measure_waves(dict(version=410, map="private", file=str(replay)), registry, reader)
        swings = evidence["cases"]
        assert [c["ability"] for c in swings] == [PRIMARIES[0], PRIMARIES[1], PRIMARIES[0]]
        assert evidence["unmatchedProjectiles"] == 0 and evidence["projectiles"] == 3
        assert all(len(c["projectiles"]) == 1 and c["projectiles"][0]["tick"] == c["release"]+1 for c in swings)
        basics, _ = object_histories(replay, registry, reader, {149552258, 2102786788})
        assert not any(unfunded <= o["tick"] < first_primary for o in basics)
        normal_after = [o["tick"] for o in basics if o["tick"] > swings[-1]["release"]]
        assert len(normal_after) == 1
        observations.append(dict(
            casts=[{key:c[key] for key in ("start","release","clear","startingEnergy","energyBefore","energyAfter","stance")} for c in casts],
            swings=[dict(ability=c["ability"],release=c["release"],wave=c["projectiles"][0]["tick"]) for c in swings],
            nextOrdinarySwing=normal_after[0]))
    assert len(observations) == 4 and all(row == observations[0] for row in observations)
    assert "pressed=EXAbility1" in host and "pressed=Ability1, EX" in host and "pressed=Interrupt" in host
    with (clients[1] / "mixed-owner-slots.csv").open() as f:
        slots = [r for r in csv.DictReader(f) if r["hero"] == "210"]
    assert {int(r["abilityType"]) for r in slots if r["slot"] == "15"} == {ACTIVATE}
    assert set(PRIMARIES) <= {int(r["abilityType"]) for r in slots if r["slot"] == "0"}
    output.write_text(json.dumps(dict(gameplayVersion=410, champion=RAIGON, run=run.name,
        hostSha256=(run/"host-sha256.txt").read_text().strip(), clients=[c.name for c in clients],
        ownerEXSlot=15, unfundedModifierTick=unfunded, firstPaidCastTick=observations[0]["casts"][1]["release"],
        **observations[0]), indent=2)+"\n")
    print("Four clients agreed on cancellation, two 25-energy activations, three empowered swings and the return to ordinary M1.")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for arg in ("run", "reader", "actors", "output"):
        p.add_argument(arg, type=Path)
    verify(**vars(p.parse_args()))
