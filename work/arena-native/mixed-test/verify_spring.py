"""Verify Spring, its decaying haste and the enhanced Bash in four independent native replays."""
import argparse
import csv
import json
import math
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from freya_spring import FREYA, SPRING, TRAVEL, LANDING, PUSH, VAULT, VAULT_TRAVEL, VAULT_LANDING, SHIELD, STATIC, SLOW
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from trick_shot_impacts import actor_states
from verify_whiplash import check

FREYA_ID = (212, 1)
OPPONENT = (214, 1)
BASH = 1973670146


def encounter(replay, registry, readers, vault=False):
    skill, travel, buff, airborne, buff_ticks = ((VAULT, VAULT_TRAVEL, VAULT_LANDING, 15, 60) if vault else
                                                 (SPRING, TRAVEL, LANDING, 14, 45))
    objects, coverage = object_histories(replay, registry, readers / "EntangleReadObjects.exe",
                                         {travel, buff, TRAVEL, PUSH, SHIELD, STATIC, SLOW}, all_fields=True)
    def owned(kind):
        return [o for o in objects if o["type"] == kind and entity(o["samples"][0]["fields"]["Owner"]) == FREYA_ID]

    jump, = owned(travel)
    haste, = owned(buff)
    bash, = [o for o in owned(PUSH) if o["tick"] == haste["end"]]
    release, landing, impact = jump["tick"], jump["end"], bash["tick"]
    check(landing - release == airborne and haste["tick"] == landing, "Spring flight lifetime")
    check(landing < impact < landing + buff_ticks and not haste.get("removal"), "Consumed haste")
    bash_ability = 552896353 if vault else BASH
    for obj, target, ability, duration in ((jump, FREYA_ID, skill, .5 if vault else .45), (haste, FREYA_ID, skill, buff_ticks / 30),
                                           (bash, OPPONENT, bash_ability, .2)):
        f = obj["samples"][0]["fields"]
        check(entity(f["Target"]) == target and int(f["AbilityType"]) == stock_wire(registry, ability)
              and float(f["Duration"]) == duration, "Native object attribution/duration")
    check(bash["end"] == impact + 6, "Empowered Bash push lifetime")
    kinds = [FREYA, 1 if vault else 1463164578]
    actors = trace(replay, registry, readers / "GraspCastTrace.exe", [], kinds, full_history_types=kinds)
    flags = ("IsUnHitable", "IsTravelling")
    for row in actors["samples"]:
        for key in flags:
            if key in row["fields"]:
                row["fields"][key] = int(row["fields"][key] == "True")
    at = actor_states(actors, ("x", "y", "Health", "Shield", "Energy", "MovementSpeed", *flags))
    def position(target, tick):
        p = at(target, tick)
        return (p["x"], p["y"])
    base = at(FREYA_ID, release - 1)["MovementSpeed"]
    for t in range(release, impact + 1):
        p = at(FREYA_ID, t)
        check(all(bool(p[k]) == (t < landing) for k in flags), "Airborne flags")
        expected = base * (1 + .9 * (1 - (t - landing) / buff_ticks)) if landing <= t < impact else base
        check(abs(p["MovementSpeed"] - expected) < .015, "Landing haste decay or consumption")
    dest = vector(jump["samples"][0]["fields"]["TargetPosition"])
    check(math.dist(position(FREYA_ID, landing), dest) < .015, "Landing destination")
    check(math.dist(position(FREYA_ID, release), dest) > .2, "No visible travel")
    damage = at(OPPONENT, impact - 1)["Health"] - at(OPPONENT, impact)["Health"]
    check(damage == (26 if vault else 16), "Empowered Bash damage")
    extra = {}
    if vault:
        check(not owned(TRAVEL), "Base Spring succeeded during shared cooldown")
        check(at(FREYA_ID, release - 1)["Energy"] == 25 and at(FREYA_ID, release)["Energy"] == 0, "Shock Vault cost")
        effects = []
        for kind, target, duration in ((PUSH, OPPONENT, .2), (SLOW, OPPONENT, 2), (STATIC, OPPONENT, 3), (SHIELD, FREYA_ID, 3)):
            o, = [o for o in owned(kind) if o["tick"] == impact]
            f = o["samples"][0]["fields"]
            check(entity(f["Target"]) == target and int(f["AbilityType"]) == stock_wire(registry, bash_ability)
                  and float(f["Duration"]) == duration and o["end"] == impact + round(duration * 30)
                  and o["removal"] == {-1194366619: (1, 1)}, "Bash status attribution or expiry")
            effects.append(dict(type=kind, target=target[0], start=impact, end=o["end"]))
        for t in range(impact, impact + 91):
            check(at(FREYA_ID, t)["Shield"] == (12 if t < impact + 90 else 0), "Electric Conduction shield lifetime")
            check(abs(at(OPPONENT, t)["MovementSpeed"] - 3.75 * min(1, (t-impact)/60)) < .015, "Gradual slow recovery")
        extra = dict(energyCost=25, shield=12, statuses=effects,
                     targetSpeeds=[at(OPPONENT, t)["MovementSpeed"] for t in range(impact, impact+61)])
    return dict(release=release, landing=landing, destination=dest, hasteInitial=at(FREYA_ID, landing)["MovementSpeed"],
                bash=impact, damage=damage, pushEnd=bash["end"], **extra), coverage.decoded


def compare_vault_hit(result, original):
    records = json.loads(original.read_bytes())
    cases = [(r, c, b) for r in records if r["version"] == 410 for c in r["cases"] for b in c["buffs"]
             if any(f["type"] == SLOW and f["ability"] == 552896353 and f["champion"] == 1 for f in b["effectsAtRemoval"])]
    record, cast, buff = cases[0]
    check(len(cases) == 1, "Expected a single original empowered third Bash on Ashka")
    original_effects = {f["type"]: f for f in buff["effectsAtRemoval"]}
    slow = original_effects[SLOW]
    check(abs(slow["targetBefore"]["Health"] - slow["targetAfter"]["Health"] - result["damage"]) < .01, "Retail damage difference")
    shield = original_effects[SHIELD]
    check(shield["targetAfter"]["Shield"] - shield["targetBefore"]["Shield"] == result["shield"], "Retail shield difference")
    lifetimes = []
    for e in result["statuses"]:
        original_effect = original_effects[e["type"]]
        check(original_effect["ability"] == 552896353 and original_effect["removal"] == {"-1194366619": [1, 1]},
              "Different original status cause")
        milliseconds = round(1000 * (e["end"] - e["start"]) / 30)
        lifetimes.append(dict(type=e["type"], retailMillis=original_effect["lifetimeMillis"], privateMillis=milliseconds))
    check(all(abs(v["retailMillis"]-v["privateMillis"]) < 35 for v in lifetimes), "Status lifetime differs by over one retail step")
    errors = []
    for sample in slow["speeds"]:
        if sample["speed"] is None:
            continue
        index = min(60, sample["offsetMillis"] * .03)
        whole = int(index)
        speeds = result["targetSpeeds"]
        speed = speeds[whole] + (speeds[min(60, whole+1)] - speeds[whole]) * (index-whole)
        errors.append(abs(speed-sample["speed"]))
    check(len(errors) == 60 and max(errors) < .02, "Ashka's movement speed differs from original")
    return dict(recording=record["recording"], version=410, originalMap=record["map"], originalRelease=cast["release"],
                originalImpact=buff["end"], originalRites=cast["rites"], comparedSpeedSamples=len(errors),
                maximumSpeedError=max(errors), statusLifetimes=lifetimes,
                scope="Freya against Ashka, aligned on empowered third Bash impact. Slow samples compared in elapsed milliseconds. Encounter setups and opponent starting health differ.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("run", "readers", "output"):
        parser.add_argument(key, type=Path)
    parser.add_argument("--vault", action="store_true")
    parser.add_argument("--original", type=Path, help="Compare the empowered third Bash against a retail Shock Vault recording.")
    args = parser.parse_args()
    registry = Path((args.run / "guest-source.txt").read_text()) / "Battlerite/NetworkStructure.bin"
    clients, reference = [], None
    for folder in sorted(args.run.glob("client-*")):
        replay, = (folder / "Battlerite/ClientReplays").glob("*.clientreplay")
        result, decoded = encounter(replay, registry, args.readers, args.vault)
        check(reference is None or result == reference, "Clients disagree on Spring")
        reference = result
        clients.append(dict(client=folder.name, replay=replay.name, decodedSnapshots=decoded))
    check(len(clients) == 4, "Expected four clients")
    with (args.run / "client-3/mixed-owner-slots.csv").open() as f:
        owner = [r for r in csv.DictReader(f) if r["viewer"] == r["hero"] == str(FREYA_ID[0])]
    for slot, ability in [(2, SPRING)] + ([(15, VAULT)] if args.vault else []):
        slots = [r for r in owner if int(r["slot"]) == slot and int(r["abilityType"]) == ability]
        check(any(float(r["end"]) == 0 and float(r["cooldown"]) == 8 for r in slots)
              and any(abs(float(r["end"]) - reference["release"] / 30 - 8) < .11 for r in slots), "Owner slot cooldown")
    if args.vault:
        log = (args.run / "host.txt").read_text()
        ex = list(map(int, re.findall(r"Input tick=(\d+) seat=2 pressed=EXAbility1\b", log)))
        base = list(map(int, re.findall(r"Input tick=(\d+) seat=2 pressed=Ability3\b", log)))
        check(len(ex) == 2 and ex[0] < ex[1] - 30 and 0 < reference["release"] - ex[1] <= 4, "EX control attempts")
        check(any(reference["release"] < t < reference["release"] + 240 for t in base), "Shared cooldown attempt")
        reference.update(exInputTicks=ex, baseInputTicks=base, exSlot=15)
    if args.original:
        check(args.vault, "A retail Shock Vault comparison requires --vault")
        reference["retailComparison"] = compare_vault_hit(reference, args.original)
    args.output.write_text(json.dumps(dict(run=args.run.name, hostSha256=(args.run / "host-sha256.txt").read_text().strip(),
        clients=clients, ownerSlot=2, cooldown=8, **reference), indent=2) + "\n", encoding="utf8")
