"""Compare the native Bash sequence across four clients and index retail damage observations."""
import argparse
import csv
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from raigon_sword_slash import BASHES, FREYA, read


def verify(run, reader, actors, original, output):
    registry = Path((run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    hero_types = [FREYA, 1496688063, 1134478706, 1422481252]
    positive_charge = 1259138549
    retail = json.loads(original.read_bytes())["recordings"]
    views = []
    owner_slots = []
    for client in sorted(run.glob("client-*")):
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        cases = read(replay, registry, reader, actors, hero_types, BASHES)["cases"]
        swings = []
        for case in cases:
            assert positive_charge in case["rites"] and case["owner"] == (200, 1)
            hits = []
            for who, target in zip(case["targetEntities"], case["targets"], strict=True):
                damage = round(target["before"]["Health"] - target["after"]["Health"], 1)
                hits.append(dict(target=who, damage=damage, marked=bool(target["staticBefore"]), pushes=target["pushes"]))
            swings.append(dict(tick=case["release"], ability=case["ability"], hits=hits, shielded=bool(case["electricShields"])))
        assert [s["ability"] for s in swings[:3]] == list(BASHES.values())
        for swing, base in zip(swings[:3], [10, 10, 14], strict=True):
            hit, = swing["hits"]
            expected_damage=round((base+(2 if hit["marked"] else 0))*1.15,1)
            assert swing["shielded"] and hit["target"] == (214, 1) and hit["damage"] == expected_damage
        assert all(s["hits"][0]["marked"] for s in swings[:2])
        assert [len(s["hits"][0]["pushes"]) for s in swings[:3]] == [0, 0, 1]
        assert swings[2]["hits"][0]["pushes"][0]["duration"] == .15
        views.append(swings)
        with (client / "mixed-owner-slots.csv").open() as f:
            slots = [dict(tick=int(r["tick"]), ability=int(r["abilityType"])) for r in csv.DictReader(f)
                     if r["slot"] == "0" and r["hero"] == r["viewer"] == "200"]
        if slots:
            assert BASHES[930103120] in {s["ability"] for s in slots}
            owner_slots.append(dict(client=client.name, samples=slots))
    assert len(views) == 4 and all(v == views[0] for v in views) and len(owner_slots) == 1
    comparisons = []
    for swing in views[0][:3]:
        events = []
        for recording in retail:
            for c in recording["cases"]:
                if c["ability"] != swing["ability"] or positive_charge not in (c["rites"] or []) or not c["electricShields"]:
                    continue
                for t in c["targets"]:
                    if bool(t["staticBefore"]) == swing["hits"][0]["marked"] and "Health" in t["before"] and "Health" in t["after"]:
                        events.append(dict(recording=recording["recording"], tick=c["release"],
                                           healthLoss=round(t["before"]["Health"]-t["after"]["Health"], 1)))
        assert any(e["healthLoss"] == swing["hits"][0]["damage"] for e in events)
        comparisons.append(dict(ability=swing["ability"], marked=swing["hits"][0]["marked"], retailHealthObservations=events))
    output.write_text(json.dumps(dict(version=410, run=run.name, clients=len(views), hostSha256=(run/"host-sha256.txt").read_text().strip(),
        swings=views[0], comparisons=comparisons, owner=owner_slots[0],
        scope="Retail health deltas can include other simultaneous damage and shields. HUD slot samples are periodic."), indent=2)+"\n")
    print("Four clients agreed on Bash variants, targets, health, Static and knockback. Each combo hit has a matching v410 health observation.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","original","output"):
        parser.add_argument(name,type=Path)
    verify(**vars(parser.parse_args()))
