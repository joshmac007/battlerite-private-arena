"""Check native Q input, area, stun and damage as seen by every private client."""
import argparse
import csv
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories
from fireball_cast_timing import object_state_fields
from replay_world import stock_wire


def check(client, registry, reader):
    replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
    effects, coverage = object_histories(replay, registry, reader, {555071340, 34})
    area, = [e for e in effects if e["type"] == 555071340]
    stun, = [e for e in effects if e["type"] == 34]
    start, hit = area["tick"], area["end"]
    ability = str(stock_wire(registry, 776026463))
    owner = (212, 1)
    victim = (210, 1)
    launch = area["samples"][0]["fields"]
    debuff = stun["samples"][0]["fields"]
    assert entity(launch["Owner"]) == entity(debuff["Owner"]) == owner
    assert launch["AbilityType"] == debuff["AbilityType"] == ability
    assert float(launch["Duration"]) == 1 and hit == start + 30
    assert entity(debuff["Target"]) == victim and float(debuff["Duration"]) == .6
    assert stun["tick"] == hit and stun["end"] == hit + 18
    caster = object_state_fields(replay, {(t, *owner) for t in range(start-10, hit+1)}, registry, reader, 1, True)
    target = object_state_fields(replay, {(t, *victim) for t in (hit-1, hit)}, registry, reader, 1422481252, True)
    assert caster[start-10, *owner][1].get("CastingAbilityType") != ability
    assert caster[start-9, *owner][1]["CastingAbilityType"] == ability
    assert caster[start, *owner][1]["IsPostCasting"] == "True"
    assert caster[start+12, *owner][1]["IsPostCasting"] == "False"
    assert float(caster[hit, *owner][1]["Energy"]) - float(caster[hit-1, *owner][1]["Energy"]) == 5
    assert [float(target[t, *victim][1]["Health"]) for t in (hit-1, hit)] == [260, 240]
    with (client / "mixed-owner-slots.csv").open() as f:
        slots = [r for r in csv.DictReader(f) if r["viewer"] == r["hero"] == "212" and r["abilityType"] == "776026463"]
    cooldown = sorted({float(r["end"]) for r in slots if start <= int(r["tick"]) <= hit+18})
    clips = []
    if slots:
        assert any(abs(end - float(launch["ServerCreateTime"]) - 8) < .12 for end in cooldown), cooldown
        with (client / "ashka-native-model.csv").open() as f:
            clips = sorted({clip for row in csv.DictReader(f) if start-9 <= int(row["tick"]) <= hit
                            and int(row["renderers"]) > 0 and row["root"].startswith("Igniter_")
                            for clip in row["clips"].split("|") if "Volcano" in clip})
        assert "Igniter_Volcano_Exec" in clips, clips
    return {"client": client.name, "ownerHud": bool(slots), "ownerCooldownDeadlines": cooldown, "renderedClips": clips,
            "events": {"release": start, "firstObservedCast": start-9, "postCastClear": start+12,
                       "impact": hit, "stunRemoved": stun["end"], "stunDurationField": float(debuff["Duration"]), "damage": 20,
                       "energyGained": 5, "origin": launch["StartPosition"], "endpoint": launch["TargetPosition"]},
            "unparsedSnapshots": dict(coverage.failures)}


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "reader", "original", "output"):
        p.add_argument(name, type=Path)
    args = p.parse_args()
    registry = Path((args.run / "guest-source.txt").read_text()) / "Battlerite/NetworkStructure.bin"
    clients = [check(c, registry, args.reader) for c in sorted(args.run.glob("client-*"))]
    assert len(clients) == 4 and sum(c["ownerHud"] for c in clients) == 1
    assert all(c["events"] == clients[0]["events"] for c in clients)
    events = clients[0]["events"]
    original_cases = json.loads(args.original.read_bytes())["cases"]
    comparisons = []
    for case in original_cases:
        assert case["version"] == 410 and case["rites"] == []
        for source, dest in (("firstObservedCast", "firstObservedCast"), ("firstObservedPostCastClear", "postCastClear"), ("impactTick", "impact")):
            assert case[source] - case["release"] == events[dest] - events["release"]
        changes = {tuple(c["actor"]): c for c in case["sameTickHealthChanges"]}
        matched_damage = []
        for effect in case["attributedStuns"]:
            assert float(effect["durationField"]) == events["stunDurationField"]
            delta = changes.get(tuple(effect["target"]))
            if delta and delta["before"]:
                damage = float(delta["before"]["value"]) - float(delta["after"]["value"])
                assert damage == events["damage"]
                matched_damage.append(damage)
        comparisons.append({"recording": case["recording"], "originalRelease": case["release"],
                            "matchedClockFields": ["firstObservedCast", "postCastClear", "impact"],
                            "healthLossOnStunnedTargets": matched_damage})
    assert any(row["healthLossOnStunnedTargets"] for row in comparisons)
    report = {"gameplayVersion": 410, "run": args.run.name, "hostSha256": (args.run / "host-sha256.txt").read_text(),
              "scope": "One empty-loadout Q against Bakko with four independent local clients. Original comparisons cover cast clocks and the coincident health loss on an attributed stun target. Original stun termination, multi-target energy and battlerite variants remain unverified.",
              "originalComparisons": comparisons, "clients": clients}
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print(clients[0]["events"])
