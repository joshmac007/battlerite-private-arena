"""Index original cast objects as leads for testing every retail ability."""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ProcessPoolExecutor
import json
from pathlib import Path

from replay_world import Coverage, snapshots, stock_types
from cast_trace import trace


FIREBALL_REPORTS = ["Ashka Fireball - original training comparisons.json",
                    "Ashka Fireball - private 2v2.json","Ashka Fireball - private 3v3.json"]
SEARING_FIRE_REPORTS = ["Ashka Searing Fire - private room encounter.json","Ashka Searing Fire - native encounter.json"]
HAMMER_ENCOUNTER = "Ulric Hammer of Justice - v410 encounters.json"
HAMMER_REPORTS = [HAMMER_ENCOUNTER, "Ulric Hammer of Justice - native encounter.json"]
SWORD_REPORTS=["Raigon Sword Slash - private contacts.json","Raigon Sword Slash - native comparison.json"]
CRESCENT_REPORTS=["Sirius Crescent Strike - native encounter.json","Sirius Crescent Strike - private cast timing.json",
                  "Sirius - Saros and Debilitating Slash native encounter.json","Raigon Sword Slash - private contacts.json"]
THORN_ORB_REPORTS=["Thorn claws - private center orb.json","Thorn claws - native center orb.json"]
GRIP_COMPARISON="Thorn Root Grip - private champion pulls.json"
GRIP_LUCIE="Thorn Root Grip - native champion pull.json"
GRIP_FREYA="Thorn Root Grip - native Thunderclap.json"
GRIP_ORIGINAL="Thorn Root Grip - v410 champion pulls.json"
BLAZE_MOLTEN_NATIVE="Ashka Blaze Fireball - native overlap.json"
BLAZE_SEARING_NATIVE="Ashka Blaze Fireball - native Searing Flight.json"
BLAZE_REPORTS=["Ashka Blaze Fireball - private encounters.json",BLAZE_MOLTEN_NATIVE,BLAZE_SEARING_NATIVE]
PRIVATE_REPORTS={
    1136590280:["Alysia Flash Freeze - private comparisons.json","Alysia Flash Freeze - native encounter.json"],
    1086412191:["Alysia Glacial Prism - private comparisons.json","Alysia Glacial Prism - native encounter.json"],
    1497250588:["Alysia Ice Lance - private Chill comparisons.json","Alysia Ice Lance - private flight comparisons.json",
                "Alysia Ice Lance - private cast clocks.json","Alysia Ice Lance - native Chill combo.json","Alysia Ice Lance - native offset aim.json"],
    **{ability:["Alysia Frost Bolt - private encounters.json","Alysia Frost Bolt - native chain.json","Alysia Ice Lance - native Chill combo.json",
                "Alysia Ice Lance - native offset aim.json"] for ability in (1529787171,385747261)},
    **{ability:["Thorn Branch Out - private range comparisons.json","Thorn Branch Out - native grip comparisons.json"]
       for ability in (1939205838,615128300,423680046)},
    1086483653:["Thorn Dead Roots - private encounters.json","Thorn Dead Roots - native ultimate.json"],
    97621559:["Thorn Root Network - private encounters.json","Thorn Root Network - native ally transport.json"],
    1959850778:["Thorn Burrow - private encounters.json","Thorn Burrow - native eruptions.json"],
    2105064273:["Thorn Burrow - private encounters.json","Thorn Burrow - native eruptions.json"],
    833467633:["Freya Shock Vault - private encounters.json","Freya Shock Vault - native empowered Bash.json"],
    735405928:["Thorn Barbed Husk - private encounters.json","Thorn Barbed Husk - native shields and retaliation.json"],
    717638893:["Freya Spring - private encounters.json","Freya Spring - native landing and Bash.json","Thorn Whiplash - private encounters.json"],
    967473878:["Thorn Whiplash - private encounters.json","Thorn Whiplash - native recast.json"],
    1104790984:["Thorn Evil Clutch - private encounters.json","Thorn Evil Clutch - native double pull.json","Thorn Strangling Grasp - native control.json"],
    571225273:["Thorn Entangling Roots - private encounters.json","Thorn Entangling Roots - native control.json","Thorn Creeping Roots - native spread.json"],
    1390214444:["Lucie Clarity Potion - private encounters.json","Lucie Clarity Potion - native dispels.json"],
    457292249:BLAZE_REPORTS,
    **dict.fromkeys((924650616,2085496928),THORN_ORB_REPORTS),
    1861865761:THORN_ORB_REPORTS+[GRIP_COMPARISON,GRIP_LUCIE,GRIP_FREYA,BLAZE_MOLTEN_NATIVE],
    417414898:["Lucie Toxic Bolt - private encounters.json","Lucie Toxic Bolt - native team encounter.json",GRIP_LUCIE,"Thorn Burrow - private encounters.json"],
    1140590804:["Lucie Barrier - private applications.json","Lucie Barrier - native team encounter.json"],
    1672526758:["Lucie Healing Potion - private encounters.json","Lucie Healing Potion - overlapping effects.json","Lucie Healing Potion - native team encounter.json","Freya Thunderclap - private landings.json"],
    645715500:["Freya Thunderclap - private landings.json","Freya Thunderclap - native landings.json",GRIP_COMPARISON,GRIP_FREYA],
    578492749:["Freya Storm Mace - private impacts.json","Freya Bash and Storm Mace - private cast sequence.json",
               "Freya Storm Mace - native impacts.json","Freya Storm Mace - private Thunderbolt impacts.json","Freya Storm Mace - native Thunderbolt.json"],
    **{ability:["Freya Bash - private swings.json","Freya Bash - native combo.json"] for ability in (1973670146,164840349,552896353)},
    98085269:["Freya Electric Shield - v410 private comparisons.json","Freya Electric Shield - native encounter.json","Thorn Burrow - native eruptions.json"],
    1559815548:["Raigon Riposte - private pulses.json","Raigon Riposte - native encounter.json","Raigon Riposte - native late recast.json"],
    1445018825:["Raigon Riposte - private pulses.json"],
    690503554:["Raigon Parry - private encounters.json","Raigon Parry - native encounter.json","Raigon Parry and Other Side - native encounter.json","Raigon Riposte - native late recast.json"],
    565246006:["Raigon Retribution - private encounters.json","Raigon Retribution - native encounter.json"],
    1900368609:["Raigon Heavenly Strike - private landings.json","Raigon Heavenly Strike - native encounter.json"],
    1448095591:["Raigon Slicing Winds EX - private activations.json","Raigon Slicing Winds EX - native activation.json"],
    482665525:["Raigon Heavenly Strike - native encounter.json","Raigon Slicing Winds EX - native activation.json"],
    1810539208:["Raigon Slicing Winds EX - native activation.json"],
    450000284:["Zander Portal - private passages.json","Zander Portal - native encounter.json","Raigon Sword Slash - private contacts.json"],
    359156696:CRESCENT_REPORTS,1938392359:CRESCENT_REPORTS,1764869728:CRESCENT_REPORTS,
    718188854:SWORD_REPORTS,1183138650:SWORD_REPORTS,
    920831585:["Poloma Spirit Guide - private travel.json","Poloma Spirit Guide - native encounter.json","Poloma Spirit Guide - native orb encounter.json"],
    1237706436:["Poloma Spirit Guide - private travel.json","Poloma Spirit Guide - native encounter.json","Poloma Spirit Guide - native orb encounter.json"],
    887586317:["Poloma Other Side - private encounters.json","Poloma Other Side - native encounter.json","Raigon Parry - private encounters.json","Raigon Parry and Other Side - native encounter.json"],
    1294678396:["Poloma Pixie - private encounters.json","Poloma Pixie - native encounter.json"],
    540689967:["Poloma Soul Bolt - private encounters.json","Zander The Prestige - native image health.json",
               "Poloma - private mark transfers.json","Poloma - native mark transfers.json","Poloma Spirit Guide - native orb encounter.json"],
    1749310323:["Zander The Prestige - private placements.json","Zander The Prestige - native encounter.json",
                "Zander The Prestige - native image health.json","Zander Trick Shot - private orb comparison.json"],
    1501923214:["Zander Grand Conjuration - native encounter.json","Zander Grand Conjuration - v410 private comparison.json"],
    1987108759:["Zander Trick Shot - v410 volleys.json","Zander Trick Shot - native encounter.json",
                "Zander Trick Shot - native impacts.json","Zander The Prestige - native image health.json",
                "Zander Trick Shot - private orb comparison.json","Zander Trick Shot - native orb encounter.json"],
    646180756:["Zander Mirror Image - v410 encounters.json","Zander Mirror Image - native encounter.json",
               "Sirius Sunrise - second v410 flight comparison.json","Zander Trick Shot - private orb comparison.json"],
    812246817:["Sirius Sunrise - v410 flight comparison.json","Sirius Sunrise - second v410 flight comparison.json","Sirius Sunrise - native encounter.json",
               "Ulric Intervene - v410 encounters.json","Sirius - v409 owner HUD compared with private v410.json"],
    716090704:["Ulric Intervene - v410 encounters.json","Ulric Intervene - native encounter.json"],
    2014529482:HAMMER_REPORTS,314427992:HAMMER_REPORTS,850881741:HAMMER_REPORTS,
    64240820:["Ashka Molten Fist - original dummy comparison.json","Ashka Molten Fist - native encounter.json",
              "Ulric Radiant Shield - Molten Fist encounters.json",BLAZE_MOLTEN_NATIVE],
    1389576316:["Ulric Radiant Shield - Molten Fist encounters.json","Ulric - v410 private owner HUD comparison.json",
                "Ulric Radiant Shield - v410 wave comparison.json","Ulric Radiant Shield - native encounter.json"],
    776026463:["Ashka Flamestrike - native encounter.json"],
    7984539:SEARING_FIRE_REPORTS,1927513947:SEARING_FIRE_REPORTS,1652116917:SEARING_FIRE_REPORTS,
    47:["Ashka Searing Flight - v410 private trajectories.json","Ashka Searing Flight - native encounter.json",
        "Ashka Fire Ward - v410 landing comparisons.json","Ashka Fire Ward - native encounter.json",BLAZE_SEARING_NATIVE],
    2031258179:FIREBALL_REPORTS,436368160:FIREBALL_REPORTS,
    5:["Ashka Fire Storm - original cast reconstruction.json","Ashka Fire Storm - curved 2v2.json","Ashka Fire Storm - curved 3v3.json"],
    1359088453:["Ashka Wildfire - original cast reconstruction.json","Ashka Fire Storm - original channel endings.json",
                "Ashka Wildfire - elapsed flight 2v2.json","Ashka Wildfire - elapsed flight 3v3.json"],
    1755790702:["Ashka Heat - recovery movement 2v2.json","Ashka Heat - original schedule comparisons.json",
                "Ashka Heat - release-aligned movement comparison.json"],
    1373406035:["Ashka Heat - recovery movement 3v3.json","Ashka Heat - original schedule comparisons.json",
                "Ashka Heat - release-aligned movement comparison.json"],
    16920816:["Bakko Heroic Charge - 2v2 client evidence.json","Bakko Heroic Charge - 3v3 client evidence.json",
              "Bakko Heroic Charge - original pose comparisons.json"],
    1353508382:["Bakko leaps - 2v2 client evidence.json","Bakko leaps - 3v3 client evidence.json"],
    1383890402:["Bakko leaps - 2v2 client evidence.json","Bakko leaps - 3v3 client evidence.json"],
    503632860:["Thorn Dire Thorns - v410 channel comparison.json","Thorn Barbs - v410 original pulse evidence.json",
               "Thorn - base and EX fractional pulses 2v2.json","Thorn - base and EX fractional pulses 3v3.json"],
    491882699:["Thorn Barrage - 2v2 client evidence.json","Thorn Barrage - 3v3 client evidence.json",
               "Thorn Barrage - original releases.json","Thorn Barrage - Parasitic Stems original comparison.json",
               "Thorn - base and EX fractional pulses 2v2.json","Thorn - base and EX fractional pulses 3v3.json"],
    1860143224:["Bakko Raging Ram - 3v3 client evidence.json","Bakko Raging Ram - wall collision comparison.json"],
    1546404495:["Bakko Dizzying Dash - 2v2 client evidence.json","Bakko Dizzying Dash - 2v2 wall client evidence.json",
                "Bakko Dizzying Dash - original cast comparisons.json","Bakko Shield Dash - no battlerite wall test.json"]
}


FIREBALL_ENCOUNTERS = [
    "Ashka Fireball - original v410 projectile encounters.json",
    "Ashka Fireball - original v410 windups.json",
    "Ashka Fireball - original owner combo changes.json",
    "Ashka Fireball - v409 encounters with Bulwark.json",
    "Battlerite - original projectile flight clocks.json",
]
FIRE_STORM_ENCOUNTERS = [
    "Ashka Fire Storm - original v410 channel encounters.json",
    "Ashka Fire Storm - original knockback tracks.json",
    "Ashka Fire Storm - v410 cast and channel clocks.json",
    "Battlerite - original projectile flight clocks.json",
]
HEAT_ENCOUNTERS = ["Ashka Heat - original v409 channel mobility.json","Ashka Heat - v409 channel encounters.json",
                   "Ashka Heat - v409 cast clocks.json"]
ORIGINAL_ENCOUNTERS = {
    1136590280:["Alysia Flash Freeze - v410 encounters.json"],
    1086412191:["Alysia Glacial Prism - v410 encounters.json"],
    1497250588:["Alysia Ice Lance - v410 Chill.json"],
    **{ability:["Alysia Frost Bolt - v410 encounters.json"] for ability in (1529787171,385747261)},
    1086483653:["Thorn Dead Roots - v410 encounters.json"],
    97621559:["Thorn Root Network - v410 encounters.json","Thorn Root Network - v409 encounters.json"],
    1959850778:["Thorn Burrow - v410 encounters.json"],
    2105064273:["Thorn Burrow - v410 encounters.json"],
    735405928:["Thorn Barbed Husk - v410 encounters.json"],
    571225273:["Thorn Entangling Roots - v410 encounters.json"],
    1390214444:["Lucie Clarity Potion - v410 encounters.json","Lucie Clarity Potion - v410 sourced dispels.json"],
    457292249:["Ashka Blaze Fireball - v410 encounters.json"],
    **dict.fromkeys((924650616,2085496928),["Thorn claws - v410 center orb.json"]),
    1861865761:["Thorn claws - v410 center orb.json",GRIP_ORIGINAL],
    417414898:["Lucie Toxic Bolt - v410 encounters.json"],
    1140590804:["Lucie Barrier - v410 applications.json"],
    1672526758:["Lucie Healing Potion - v410 encounters.json"],
    645715500:["Freya Thunderclap - v410 landings.json",GRIP_ORIGINAL],
    578492749:["Freya Storm Mace - v410 impacts.json","Freya Storm Mace - v409 Thunderbolt impacts.json"],
    **{ability:["Freya Bash - v410 original swings.json"] for ability in (1973670146,164840349,552896353)},
    1297476114:["Freya Electric Shield - v409 counter encounters.json"],
    98085269:["Freya Electric Shield - v410 counter encounters.json","Freya Electric Shield - v409 counter encounters.json","Raigon Riposte - original recasts.json","Thorn Burrow - v410 encounters.json"],
    1559815548:["Raigon Riposte - original recasts.json"],
    1445018825:["Raigon Riposte - original recasts.json","Ashka Fireball - v409 encounters with Bulwark.json"],
    690503554:["Raigon Parry - v410 encounters.json"],
    565246006:["Raigon Retribution - v410 encounters.json"],
    1900368609:["Raigon Heavenly Strike - v410 landings.json","Raigon Slicing Winds - v410 empowered releases.json"],
    482665525:["Raigon Slicing Winds - v410 empowered releases.json","Raigon Slicing Winds EX - original activations.json"],
    1448095591:["Raigon Slicing Winds EX - original activations.json"],
    1810539208:["Raigon Slicing Winds EX - original activations.json"],
    450000284:["Zander Portal - v410 passages.json"],
    359156696:["Sirius Crescent Strike - v410 releases.json","Sirius Solar Energy - original charge returns.json"],
    1938392359:["Sirius Crescent Strike - v410 releases.json"],
    1764869728:["Sirius Crescent Strike - v410 releases.json","Sirius Solar Energy - original charge returns.json"],
    718188854:["Raigon Sword Slash - v410 releases.json"],1183138650:["Raigon Sword Slash - v410 releases.json"],
    920831585:["Poloma Spirit Guide and Soul Transfer - v410 travel.json"],
    740507874:["Poloma Spirit Guide and Soul Transfer - v410 travel.json"],
    1237706436:["Poloma Spirit Guide and Soul Transfer - v410 travel.json"],
    1186741240:["Poloma Spirit Guide and Soul Transfer - v410 travel.json"],
    887586317:["Poloma Other Side - v410 applications.json"],
    1294678396:["Poloma Pixie - v410 encounters.json"],
    1749310323:["Zander The Prestige - v410 summons.json","Zander Trick Shot - v410 orb contacts.json"],
    1501923214:["Zander Grand Conjuration - v410 contacts.json"],
    1987108759:["Zander Trick Shot - v410 volleys.json","Zander Trick Shot - v410 impacts.json","Zander Trick Shot - v410 orb contacts.json"],
    646180756:["Zander Mirror Image - v410 encounters.json","Sirius Sunrise - second v410 flight comparison.json","Zander Trick Shot - v410 orb contacts.json"],
    812246817:["Sirius Sunrise - v410 flight comparison.json","Sirius Sunrise - second v410 flight comparison.json","Ulric Intervene - v410 encounters.json"],
    716090704:["Ulric Intervene - v410 encounters.json"],
    2014529482:[HAMMER_ENCOUNTER],314427992:[HAMMER_ENCOUNTER],850881741:[HAMMER_ENCOUNTER],
    776026463: ["Ashka Flamestrike - original v410 detonations.json"],
    1104790984: ["Thorn Evil Clutch - original v410 travel.json","Thorn Evil Clutch - v410 encounters.json"],
    967473878: ["Thorn Evil Clutch - original v410 travel.json","Thorn Evil Clutch - v410 encounters.json"],
    717638893: ["Freya Spring - v410 encounters.json"],
    833467633: ["Freya Shock Vault - v410 encounters.json"],
    2031258179: FIREBALL_ENCOUNTERS,
    436368160: FIREBALL_ENCOUNTERS,
    540689967: ["Poloma Soul Bolt - v410 contacts.json","Poloma Soul Bolt - original v410 target encounters.json","Poloma Soul Bolt - v410 linked recipients.json",
                "Poloma - v410 marked health changes.json",
                "Battlerite - original projectile flight clocks.json"],
    5: FIRE_STORM_ENCOUNTERS,
    1359088453: FIRE_STORM_ENCOUNTERS,
    1755790702: HEAT_ENCOUNTERS,
    1373406035: HEAT_ENCOUNTERS,
    47: ["Ashka - original v410 movement abilities.json","Ashka Fire Ward - v410 landing comparisons.json"],
    7984539: ["Ashka Searing Fire - original v409 transformations.json"],
    1927513947: ["Ashka Searing Fire - original v409 transformations.json"],
    64240820: ["Ashka - original v410 movement abilities.json","Ashka Molten Fist - v410 impact and rebound.json"],
    1389576316: ["Ashka Molten Fist - v410 impact and rebound.json","Ulric Radiant Shield - Molten Fist encounters.json"],
}


def attach_release_indexes(result,directory):
    by_ability=defaultdict(list)
    recording_modes={}
    husk_path=directory/"Thorn Barbed Husk - v410 encounters.json"
    husk_records=json.loads(husk_path.read_bytes()) if husk_path.is_file() else []
    shared=directory/"Battlerite - v410 shared knockback encounters.json"
    knockbacks={row["id"]:row["statusSpawns"] for row in json.loads(shared.read_bytes())["byAbility"]} if shared.is_file() else {}
    for path in sorted(directory.glob("Battlerite - v* attributed original releases.json")):
        grouped=defaultdict(Counter)
        for rec in json.loads(path.read_bytes())["recordings"]:
            recording_modes[rec["gameplayVersion"],rec["recording"]]=rec["matchType"]
            for e in rec["releases"]:
                grouped[e["champion"],e["ability"],rec["gameplayVersion"]][rec["matchType"] or "unknown"]+=1
        for (champion,ability,version),counts in grouped.items():
            by_ability[champion,ability].append({"gameplayVersion":version,"index":path.name,"releasesByMatchType":dict(counts)})
    controls=defaultdict(list)
    for path in sorted(directory.glob("Battlerite - v* original owner hotbars.json")):
        audit=json.loads(path.read_bytes())
        referenced={(e["champion"],e["table"]) for r in audit["recordings"] for e in r["candidates"] if "table" in e}
        for champion,table_id in sorted(referenced):
            table=audit["tables"][table_id]
            for i,row in enumerate(table["abilities"]):
                fields=row["fields"]
                controls[champion,row["type"]].append({
                    "gameplayVersion":audit["gameplayVersion"],"index":path.name,"table":table_id,"abilityIndex":i,
                    "boundSlots":[s for s,b in enumerate(table["boundTypes"]) if b==row["type"]],
                    "observedGroupIndex":fields.get("AbilityGroupIndex")})
    for c in result["champions"]:
        for a in c["abilities"]:
            if a["id"] in knockbacks:
                a["originalKnockbacks"]={"index":shared.name,"gameplayVersion":410,"spawns":knockbacks[a["id"]]}
            encounter = ORIGINAL_ENCOUNTERS.get(a["id"])
            if encounter and all((directory / path).is_file() for path in encounter):
                a["originalEncounterEvidence"] = encounter
            observed_controls=controls.get((c["id"],a["id"]))
            if observed_controls:
                a["originalOwnerControls"]=observed_controls
            references=by_ability[c["id"],a["id"]]
            if references:
                a["attributedOriginalReleases"]=references
            modes_by_version=defaultdict(set)
            if a["id"]==735405928:
                # The instant SingleTarget cast has no persistent release object.
                # The applied shield carries the original ability and champion owner.
                sourced=[{"recording":r["recording"],"gameplayVersion":r["version"],"matchType":r.get("matchType"),
                          "index":husk_path.name,"tick":s["start"],"owner":s["owner"],"target":s["target"],
                          "equippedBattlerites":s["equippedRites"]} for r in husk_records for s in r["cases"]]
                if sourced:
                    a["originalSourcedApplications"]=sourced
                for application in sourced:
                    if application["matchType"]:
                        modes_by_version[application["gameplayVersion"]].add(application["matchType"].upper())
            for ref in references:
                modes_by_version[ref["gameplayVersion"]].update(mode.upper() for mode in ref["releasesByMatchType"] if mode)
            for flag in a["originalCastFlags"]:
                mode=recording_modes.get((flag["gameplayVersion"],flag["recording"]),flag.get("matchType"))
                if mode:
                    flag["matchType"]=mode
                    modes_by_version[flag["gameplayVersion"]].add(mode.upper())
            a["originalMatchVersions"]=sorted(v for v,modes in modes_by_version.items() if modes-{"TRAINING","UNKNOWN"})
            a["originalTrainingVersions"]=sorted(v for v,modes in modes_by_version.items() if "TRAINING" in modes)
            a["observedInOriginalMatch"]=bool(a["originalMatchVersions"])
            a["observedInOriginalTraining"]=bool(a["originalTrainingVersions"])
            reports=PRIVATE_REPORTS.get(a["id"])
            if reports and all((directory/name).is_file() for name in reports):
                a["privateEvidence"]=reports
                a["reproducedPrivately"]="partial"
    return result


def scan(job):
    header, registry, wanted, kits, reader, max_examples = job
    path = Path(header["file"])
    types = stock_types(registry)
    wire_types = {i:t for i,t in enumerate(types) if t in wanted}
    counts = Counter()
    examples = defaultdict(list)
    seen = set()
    coverage = Coverage()
    for _,tick,_,removed,changes in snapshots(path.read_bytes(),coverage,registry):
        for ent,gen,_ in removed:
            seen.discard((ent,gen))
        for ent,gen,wire,_ in changes:
            kind = wire_types.get(wire)
            if kind is None or (ent,gen) in seen:
                continue
            seen.add((ent,gen))
            counts[kind] += 1
            if len(examples[kind]) < max_examples and (not examples[kind] or examples[kind][-1]!=tick):
                examples[kind].append(tick)
    confirmed = {}
    actor_errors = {}
    if examples:
        # Sample around the first release of each candidate cast object. Only
        # accept a native IsCasting flag with the actual owner's ability ID.
        releases=sorted({tick for ticks in examples.values() for tick in ticks})
        sample = trace(path, registry, reader, releases, list(kits))
        actor_errors = sample["unparsedActorEntries"]
        for r in sample["samples"]:
            f = r["fields"]
            if f.get("IsCasting") != "True" or "CastingAbilityType" not in f:
                continue
            wire = int(f["CastingAbilityType"])
            if 0 < wire < len(types) and types[wire] in kits[r["type"]]:
                key = (r["type"], types[wire])
                confirmed.setdefault(key, {"tick":r["tick"], "owner":[r["actor"],r["generation"]],
                                           "equippedBattlerites":r["equippedBattlerites"]})
    return {"recording":path.name,"version":header["version"],"map":header["map"],
            "snapshots":coverage.snapshots,"unparsedSnapshots":dict(coverage.failures),
            "confirmed":confirmed,"unparsedSampledActorEntries":actor_errors,
            "objects":{k:{"count":v,"firstTick":examples[k][0]} for k,v in counts.items()}}


def ledger(headers, inventory, game, reader, workers=4, additional=False):
    champions = inventory["champions"]
    if additional:
        champions=[dict(c,abilities=c["additionalAbilityDefinitions"]) for c in champions]
    cast_types = {c["id"]:{a["castObject"] for a in c["abilities"] if a["castObject"]} for c in champions}
    ability_ids = {c["id"]:{a["id"] for a in c["abilities"]} for c in champions}
    versions = {409:game/"Old/409/NetworkStructure.bin",410:game/"Battlerite/NetworkStructure.bin"}
    jobs = []
    for h in headers:
        if h.get("version") in versions and h.get("championIds"):
            wanted = set().union(*(cast_types.get(i,set()) for i in h["championIds"]))
            if wanted:
                kits={c:ability_ids[c] for c in set(h["championIds"]) if c in ability_ids}
                jobs.append((h,versions[h["version"]],wanted,kits,reader,1))
    with ProcessPoolExecutor(max_workers=workers) as pool:
        scans = list(pool.map(scan,jobs))
        witnessed = {key for result in scans for key in result["confirmed"]}
        unresolved = {c["id"]:{a["id"]:a["castObject"] for a in c["abilities"]
                                if (c["id"],a["id"]) not in witnessed} for c in champions}
        retries = []
        for i,(header,registry,_,kits,_,_) in enumerate(jobs):
            missing={c:set(unresolved[c]) for c in kits if unresolved[c]}
            objects={kind for c in missing for kind in unresolved[c].values() if kind in scans[i]["objects"]}
            if objects:
                retries.append((i,(header,registry,objects,missing,reader,8)))
        for (i,_),result in zip(retries,pool.map(scan,[job for _,job in retries])):
            scans[i]["confirmed"].update(result["confirmed"])
            scans[i]["followUpActorErrors"]=result["unparsedSampledActorEntries"]
    by_champ = defaultdict(lambda:defaultdict(list))
    casts = defaultdict(list)
    for (header,_,_,_,_,_), result in zip(jobs,scans):
        for key, event in result["confirmed"].items():
            casts[key].append({"recording":result["recording"],"gameplayVersion":result["version"],
                               "map":result["map"],"matchType":header.get("matchType"),**event})
        for champion in set(header["championIds"]):
            for kind, count in result["objects"].items():
                if kind in cast_types.get(champion,set()):
                    by_champ[champion][kind].append({"recording":result["recording"],"gameplayVersion":result["version"],
                                                      "map":result["map"], **count})
    # This list identifies host routes exercised by the existing room/client checks.
    private = {713928362,1029450594,375275413,1445018825,1546404495,414600496,1283963825,
               924650616,2085496928,1861865761,503632860,*PRIVATE_REPORTS}
    rows = []
    for c in champions:
        abilities = []
        for a in c["abilities"]:
            observed = by_champ[c["id"]][a["castObject"]]
            abilities.append({"ability":a["name"],"id":a["id"],"castObject":a["castObject"],
                **({"object":a["object"],"riteReferences":a["riteReferences"]} if additional else {}),
                "definedInRetail":True,"originalCastObjectSeen":bool(observed),"originalReferences":observed,
                "observedInOriginalMatch":bool(casts[c["id"],a["id"]]),
                "originalCastFlags":casts[c["id"],a["id"]],
                "reproducedPrivately":"partial" if a["id"] in private else "unverified",
                **({"privateEvidence":PRIVATE_REPORTS[a["id"]]} if a["id"] in PRIVATE_REPORTS else {}),
                "matchedAgainstRetail":False})
        rows.append({"champion":c["name"],"id":c["id"],"wholeKitVerified":False,"abilities":abilities})
    return {"definitionSha256":inventory["gameplaySha256"],
            "scope":("Additional v410 ability definitions associated with each champion or a listed rite. Ordinary Arena use is unknown until observed. " if additional else "Base, explicit chain and EX records in the v410 inventory. ")+
                    "A cast-object sighting with the hero in the header is a search lead. Other abilities and actors can spawn the same object. Conditional variants, battlerites, controls and presentation need separate behavior tests.",
            "headers":len(headers), "scannedRecordings":len(scans),
            "coverage":[{k:v for k,v in r.items() if k not in ("objects","confirmed")} for r in scans],"champions":rows}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("headers","inventory","game","reader","output"):
        parser.add_argument(arg,type=Path)
    parser.add_argument("--workers",type=int,default=4)
    parser.add_argument("--additional",action="store_true",help="Index conditional, mode-specific and other additional ability definitions.")
    args=parser.parse_args()
    result=ledger([json.loads(line) for line in args.headers.read_text("utf-8-sig").splitlines() if line],
                  json.loads(args.inventory.read_bytes()),args.game,args.reader,args.workers,args.additional)
    attach_release_indexes(result,args.output.parent)
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
