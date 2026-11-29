"""Compare the four native Sword Slash recordings with observed v410 releases."""
import argparse
import csv
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from raigon_sword_slash import RAIGON, read

ILLAOI = 1937802518
RETAIL_OPPONENTS = {1496688063, 259914044}


def outcome(c):
    hit = bool(c["targetTypes"])
    damage = None
    if hit:
        target, = c["targets"]
        damage = round(target["before"]["Health"] - target["after"]["Health"], 1)
    before, after = c["ownerBefore"], c["ownerAfter"]
    return dict(ability=c["ability"], hit=hit, damage=damage, windup=c["windupTicks"],
                lifetime=c["expiration"]-c["release"], energy=after["Energy"]-before["Energy"] if "Energy" in before and "Energy" in after else None,
                rageBefore=before.get("Rage"), rageAfter=after.get("Rage"))


def main(args):
    originals = json.loads(args.original.read_bytes())["recordings"]
    comparisons = []
    for recording in originals:
        for c in recording["cases"]:
            if not c["targetTypes"] or set(c["targetTypes"]) <= RETAIL_OPPONENTS:
                comparisons.append((recording["recording"], c["release"], outcome(c)))
    reg = Path((args.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients = sorted(args.run.glob("client-*"))
    results = []
    for client in clients:
        replay, = (client/"Battlerite/ClientReplays").glob("*.clientreplay")
        cases = read(replay, reg, args.reader, args.actors, [RAIGON, ILLAOI])["cases"]
        assert [c["targetTypes"] for c in cases] == [[ILLAOI], [ILLAOI], [ILLAOI], []]
        assert [c["object"] for c in cases] == [149552258, 2102786788]*2
        assert [c["ownerAfter"].get("Rage") for c in cases] == [1, 2, 3, 3]
        assert [c["ownerAfter"]["Energy"] for c in cases] == [6, 12, 18, 18]
        assert [c["targets"][0]["after"]["Health"] for c in cases[:3]] == [180, 170, 160]
        results.append([(c["release"], outcome(c)) for c in cases])
    assert len(results) == 4 and all(rows == results[0] for rows in results)
    encounters = []
    for tick, actual in results[0]:
        keys = ("ability", "hit", "damage", "windup", "lifetime", "energy")
        candidates = [(name, t, r) for name, t, r in comparisons
                      if all(r[k] == actual[k] for k in keys if k != "windup")]
        assert candidates, (tick, actual)
        assert any(r["ability"] == actual["ability"] and r["windup"] == actual["windup"]
                   for _, _, r in comparisons)
        candidates.sort(key=lambda item: abs(item[2]["windup"]-actual["windup"]))
        encounters.append(dict(privateTick=tick, **actual,
            allFieldsInOneRetailCast=candidates[0][2]["windup"]==actual["windup"],
            retailExamples=[dict(recording=name, tick=t, **r) for name, t, r in candidates[:3]]))
    with (clients[1]/"mixed-owner-slots.csv").open() as f:
        slot = {int(r["abilityType"]) for r in csv.DictReader(f) if r["hero"]=="210" and r["slot"]=="0"}
    assert slot=={718188854,1183138650}
    report=dict(gameplayVersion=410,run=args.run.name,clients=[c.name for c in clients],encounters=encounters,
                hostSha256=(args.run/"host-sha256.txt").read_text().strip(),ownerPrimaryAbilities=sorted(slot),
                scope="Scripted private match with Illaoi. Retail comparisons use the same slash against Zander or Sirius, or an empty swing. Original target positions, recovery ceilings, loadouts and other abilities are outside this comparison.")
    args.output.write_text(json.dumps(report,indent=2)+"\n")
    print("Four native recordings agreed on three hits and one miss. Each swing has a v410 comparison.")


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","original","output"):
        parser.add_argument(name,type=Path)
    main(parser.parse_args())
