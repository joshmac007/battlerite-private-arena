"""Per-champion readiness report for the data-driven private Battlerite server.

Combines the template coverage map (every kit object per champion, with tier and bespoke residue), the six
component gate reports, the dataserver spec exception tables, the two roster ledgers and the v410 attributed
release index. Nothing here is measured again: every number is read from those files or derived from them with
the rules written in METHOD below.

Run (read-only inputs, writes two files next to them):
  work/team-arena/editor/.venv/Scripts/python.exe -I work/arena-native/templates/readiness.py [repo root]

Outputs: outputs/Battlerite - roster readiness.json and .md
"""
import collections
import json
import re
import sys
from pathlib import Path

ROOT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parents[3]
OUT = ROOT / "outputs"
SPECS = ROOT / "work" / "arena-native" / "dataserver" / "specs"

STATUS = ("generic, gated", "generic, no replay evidence", "exception (named)", "bespoke (needs script)", "unknown family")
FAMILIES = ("Projectile", "Strikes", "Movement", "Effects", "Cast", "Rites", "(none)")

# Component names that decide the family. First family with a hit wins, in this order.
FAMILY_COMPONENTS = [
    ("Projectile", {"Projectile", "CurveProjectile", "CurveProjectile2", "BouncingProjectile", "AOEProjectile"}),
    ("Strikes", {"Melee", "Throw", "AreaObject", "PBAoE", "Beam"}),
    ("Movement", {"Dash", "TravelBuff", "Knockback"}),
    ("Effects", {"Buff"}),
    ("Cast", {"Ability", "ChargedAbility"}),
    ("Rites", {"Upgrade"}),
]

SCORE_NOTE = {
    "generic, gated": "gate pass rate / 100 (an object that passes 80% of its checks counts 0.80)",
    "generic, no replay evidence": "0.5 (should work from data, nothing has checked it)",
    "exception (named)": "0.5 when the gate registry marks the exception modeled, else 0",
    "bespoke (needs script)": "0",
    "unknown family": "0",
}

METHOD = [
    "Family: the first match over the object's component list (Projectile, then Strikes, then Movement, then Effects, then Cast, then Rites). "
    "Objects with none of those components (BaseObject, SingleTarget, Destructible, PickUp, CooldownBooster, aim previews) are 'unknown family'.",
    "Gate observation: the object's name is looked up in the family gate's per-type table. Projectile uses the 'data' mode (values from game data, "
    "not replay seed). Strikes sums every check of the type. Movement uses allPass/objects. Cast uses perAbility passPct over n casts. Effects sums the "
    "'pass...' and 'fail...' buckets of speed, ccFlags, expiry, ticks, durationSource and reapply for the buff type (other buckets are not scored). "
    "Rites have no per-rite pass rate: a rite counts as observed when its id is in an equippedBattlerites list of the v410 release index.",
    "Exception: a name in a gate exceptionRegistry, in a spec 'Per-object exceptions' table (projectile.md s10, melee-throw-area.md s4, movement.md s7), "
    "or in the cast/effects spec prose lists below. Exception wins over tier. 'modeled' comes from the gate registry; names found only in a spec are treated as not modeled.",
    "Status for non-exception objects: coverage-map tier 'bespoke' -> 'bespoke (needs script)'; tier template or vocabulary -> generic, gated if the "
    "family gate observed it, else generic, no replay evidence. For Upgrade objects the rites gate rule classification replaces the tier: a rite is "
    "bespoke when the gate lists a Hook/Bespoke effect or an unresolved modifier stem for it, otherwise generic.",
    "Object score: see SCORE_NOTE. Readiness % = mean object score over all kit objects of the champion, equal weights. "
    "Base-kit readiness is the same mean without Upgrade (battlerite) objects, which are a loadout layer.",
    "Bespoke objects that pass their gate are not credited; they are listed as promotion candidates instead.",
    "Mechanism clusters: each bespoke constant name and own synced state of a blocked object is put in the first matching cluster of MECHANISMS "
    "(regex on the name). Names no rule matches fall in 'other (one-off)'. Presentation-only names are reported but cost nothing.",
    "Blocked object: status bespoke, unknown family, or exception not modeled. Top-5 blockers per champion rank base-kit blocked objects by the "
    "count of bespoke constants plus own states (work size). Rite blockers are summarised on one line.",
    "Order: greedy. Repeatedly pick the champion with the lowest incremental cost, where cost = shared mechanism clusters not built yet + blocked base-kit "
    "objects whose residue includes a one-off name or whose family is unknown. Ties break on higher base-kit readiness. This is a heuristic on counts, not an effort estimate.",
]


def load(name):
    return json.loads((OUT / name).read_text(encoding="utf-8"))


def gate(name):
    return load(f"Data host - {name} gate.json")


# ---------------------------------------------------------------- mechanisms
PRES = r"(Show(CC|In)|CCBar|VoiceOver|Effect(Scale|State|Id|Delay)|EffectState|Played|ArcEffect|CircleEffect|LoopEffect|SolarEnergyEffect|ModelModification|HudModification|ModelInvisible|LookAt|InitPlayed|ScaleFactor|CanBeDispelled)"
MECHANISMS = [
    ("presentation only", PRES, "client-side effects, buff-bar and CC-bar flags"),
    ("hit-list bookkeeping", r"^(Targets\d*|HitList(Current)?|HitPlayer|ObjectHit|FoundTarget|TargetHit|TargetsHit|TargetList|Hits|HasHit|IsHit|HasStruck|ProjectileTargets|DamageTaken|DPSTaken)$", "per-object lists of targets already hit"),
    ("stat-modification handles", r"Modification|ResistanceMod", "ids of stat modifications the object applied and must remove"),
    ("recast / ability swap", r"Recast|Second|Third|Slot|Ability\dChange|NextAbility|Reactivate|ParentSpell|SpellType\d|ResetDuration|ResetMax|PrimaryAttack", "second press, ability replacement, chained abilities"),
    ("stacks / charges / counters", r"Stack|Charge|Ammo|Counter|MaxAttacks|Iteration|Pearls|Frost|Chill|Decay|MaxFrost|Count$", "numeric stacks, charges, ammo, accumulating debuffs"),
    ("bounce / reflect / redirect", r"Bounce|Reflect|Redirect", "projectile bounce, reflection or redirect"),
    ("pets / summons / clones", r"Pet|Summon|Clone|Companion|Guardian|Totem|Statue|Duplicate|Image|Pixie|Minion|Spawned|Guide|Egg|Turret|Spirit", "objects that live beside the owner and act on their own"),
    ("marks / links / bonds", r"Mark|Link|Tether|Bind|Possess|Infest|Sap|Soul", "a target marked or linked to the caster or to another target"),
    ("knockback / pull / slam variants", r"Knock|Knocb|Pull|Grip|Push|Slam|WallType|WallCollision", "knockback and pull parameters beyond the shared KnockbackType/Duration/Range"),
    ("shields / resistances / blocks", r"Shield|Barrier|Block|Absorb|Resist|Fortify|Protect|Immun|Invulner", "damage absorption, resistance and spell blocks"),
    ("speed ramps / haste / slow", r"Haste|Slow|Speed|Gradual|Deacc|Acc[A-Z]|Curve", "speed modifiers that ramp or decay"),
    ("modes / empower / transform", r"Empower|Alternate|Mode|Transform|Ultimate|Lesser|Variant", "alternate or empowered form of an ability"),
    ("status effects / CC variants", r"Stealth|Invis|Panic|Stun|Incapacitate|Control|Silence|Root|Freeze|Petrify|Blind|Weaken|DebuffType|BuffType|Debuff|IsBuff|Buff", "stealth, stun, panic and other status variants beyond shared BuffType"),
    ("geometry / placement", r"Radius|Range|Length|Width|Angle|Cone|Offset|Distance|Height|Position|Direction|Placement|Forward|Stop|Despawn|Leap|Launch|Dash|Travel|Trail|Teleport|Size|Spread", "radii, offsets, placement and path parameters"),
    ("healing / damage / energy / cooldown", r"Heal|Rage|Lifesteal|Damage|Energy|Cooldown|Recharge|Consume|Health|Return|Reduction|Cost", "resource and damage rules beyond shared Damage/EnergyGain"),
    ("timing / channel / ticks", r"Channel|Trance|Tick|Interval|Pulse|Beam|Delay|Timer|Time|Duration|Wait|Lifetime|Destroy|Expire|Age|Next", "channel, tick and delay parameters"),
]
OTHER = "other (one-off)"
_MECH_RE = [(n, re.compile(rx), d) for n, rx, d in MECHANISMS]


def cluster(name):
    for n, rx, _ in _MECH_RE:
        if rx.search(name):
            return n
    return OTHER


# ---------------------------------------------------------------- exceptions
def spec_exception_names(md, kit_names):
    """Names in the first column of the '## N. Per-object exceptions' table of a spec."""
    text = (SPECS / md).read_text(encoding="utf-8")
    m = re.search(r"^## \d+\. Per-object exceptions.*?(?=^## )", text, re.S | re.M)
    out = {}
    if not m:
        return out
    for line in m.group(0).splitlines():
        cells = [c.strip() for c in line.strip().strip("|").split("|")]
        if not line.startswith("|") or len(cells) < 2 or cells[0].startswith(("Object", "---")):
            continue
        note = re.sub(r"\s+", " ", cells[1])[:160]
        for tok in re.findall(r"`([^`]+)`", cells[0]):
            tok = re.sub(r"\s*\(.*?\)", "", tok).strip()
            if "<-" in tok or " " in tok:
                continue
            parts = tok.split("/")
            names = [parts[0]]
            for p in parts[1:]:
                if p in kit_names:
                    names.append(p)
                    continue
                base = parts[0]
                for cut in range(len(base) - 1, 2, -1):
                    if base[:cut] + p in kit_names:
                        names.append(base[:cut] + p)
                        break
            for n in names:
                if n.endswith("*"):
                    out.update({k: note for k in kit_names if k.startswith(n[:-1])})
                elif n in kit_names:
                    out[n] = note
    return out


# Prose exception lists in the cast and effects specs (no table to parse). Each entry cites its source line.
CAST_EXCEPTIONS = {
    "InterveneAbility": "cooldown gap below bound (cast-pipeline.md R5, battlerites.md: 2 unexplained gaps); EX variant",
    "ThunderClapAbility": "cooldown gap below bound (cast-pipeline.md R5, 3 unexplained gaps)",
    "SoulDrainAbility": "cooldown gap below bound; SoulEssence rite explains 2 (battlerites.md)",
    "SpiritRiftAbility": "cooldown gap below bound; granted by VengefulSpirit (battlerites.md)",
    "ExtendedCelestialSplitAbility": "cooldown below bound; Sunwell event reduction (battlerites.md)",
    "VolcanoEruptionAbility": "LevelBasedCooldown 9/8/7 (cast-pipeline.md R5)",
    "AstralBeamAbility": "SubtractEnergy False; channel charges 25 + 75 (battlerites.md, cast-pipeline.md R4)",
    "SunlightAbility": "charge recharge faster than Cooldown, open R9 (battlerites.md)",
    "HealingPotionAbility": "charge recharge faster than Cooldown, open R9 (battlerites.md)",
    "HolyLightAbility": "charge recharge faster than Cooldown, open R9 (battlerites.md)",
}
EFFECTS_EXCEPTIONS = {
    "FrostDebuff": "unknown / bespoke slow (effects-and-buffs.md s1.2)",
    "CripplingGoo": "unknown / bespoke slow, damage from debuff not area (effects-and-buffs.md s1.2, melee-throw-area.md s4)",
    "GradualSlow": "ramp shape not fitted (effects-and-buffs.md s1.2)",
    "GradualHaste": "ramp shape not fitted (effects-and-buffs.md s1.2)",
    "Panic": "speed mechanism unknown (effects-and-buffs.md s1.2)",
}


def build_exceptions(kit_names):
    ex = {f: {} for f in FAMILIES}

    def add(fam, name, note, modeled, src):
        if name in kit_names:
            ex[fam][name] = {"modeled": modeled, "note": note, "source": src}

    for e in gate("projectile")["exceptionRegistry"]:
        add("Projectile", e["name"], e["note"][:160], bool(e["modeled"]), "projectile gate registry")
    for n, note in spec_exception_names("projectile.md", kit_names).items():
        ex["Projectile"].setdefault(n, {"modeled": False, "note": note, "source": "projectile.md s10"})
    for e in gate("strikes")["exceptionRegistry"]:
        add("Strikes", e["name"], e["note"][:160], bool(e["modeled"]), "strikes gate registry")
    for n, note in spec_exception_names("melee-throw-area.md", kit_names).items():
        ex["Strikes"].setdefault(n, {"modeled": False, "note": note, "source": "melee-throw-area.md s4"})
    for e in gate("movement")["exceptionRegistry"]:
        add("Movement", e["name"], e["note"][:160], bool(e["modeled"]), "movement gate registry")
    for n, note in spec_exception_names("movement.md", kit_names).items():
        ex["Movement"].setdefault(n, {"modeled": False, "note": note, "source": "movement.md s7"})
    for n, note in CAST_EXCEPTIONS.items():
        add("Cast", n, note, False, "cast-pipeline.md / battlerites.md")
    for n, note in EFFECTS_EXCEPTIONS.items():
        add("Effects", n, note, False, "effects-and-buffs.md")
    return ex


# ---------------------------------------------------------------- gate lookups
def passfail(d):
    p = sum(v for k, v in d.items() if isinstance(v, int) and k.startswith("pass"))
    f = sum(v for k, v in d.items() if isinstance(v, int) and k.startswith("fail"))
    return p, f


def gate_tables():
    t = {f: {} for f in FAMILIES}
    pr = gate("projectile")["modes"]["data"]["byObjectType"]
    for n, v in pr.items():
        a = v.get("ALL")
        if a and a["n"]:
            t["Projectile"][n] = {"n": a["n"], "pass": a["pass"], "what": "removal checks (data mode)"}
    for n, checks in gate("strikes")["byType"].items():
        tot = sum(c["n"] for c in checks.values())
        if tot:
            t["Strikes"][n] = {"n": tot, "pass": sum(c["pass"] for c in checks.values()), "what": "+".join(sorted(checks))}
    for n, v in gate("movement")["displacement"]["byType"].items():
        if v["objects"]:
            t["Movement"][n] = {"n": v["objects"], "pass": v["allPass"], "what": "objects passing position+removal+flags"}
    for n, v in gate("cast")["perAbility"].items():
        if v["n"]:
            t["Cast"][n] = {"n": v["n"], "pass": round(v["n"] * v["passPct"] / 100), "what": "casts passing release/post/energy timing"}
    eff = gate("effects")
    acc = collections.defaultdict(lambda: [0, 0, set()])
    for chk in ("speed", "ccFlags", "expiry", "ticks", "durationSource", "reapply"):
        for key, d in eff[chk]["byBuffType"].items():
            name = key.split(" [")[0]
            p, f = passfail(d)
            if p + f:
                acc[name][0] += p
                acc[name][1] += p + f
                acc[name][2].add(chk)
    for n, (p, tot, chks) in acc.items():
        t["Effects"][n] = {"n": tot, "pass": p, "what": "+".join(sorted(chks))}
    return t


def family_gate_summary():
    pr = gate("projectile")["modes"]["data"]["totals"]["ALL"]
    st = gate("strikes")["byFamily"]
    stn = sum(c["n"] for f in st.values() for c in f.values())
    stp = sum(c["pass"] for f in st.values() for c in f.values())
    mv = gate("movement")["displacement"]["total"]
    ca = gate("cast")["main"]
    ef = gate("effects")
    rt = gate("rites")["summary"]
    sc = rt["syncedConstants"]
    return {
        "Projectile": {"gate": "Data host - projectile gate.json", "rate": pr["rate"], "n": pr["n"], "unit": "removal checks, data mode"},
        "Strikes": {"gate": "Data host - strikes gate.json", "rate": round(100 * stp / stn, 2), "n": stn, "unit": "checks over Melee/Throw/Area/PBAoE/Beam"},
        "Movement": {"gate": "Data host - movement gate.json", "rate": round(100 * mv["allPass"] / mv["objects"], 2), "n": mv["objects"], "unit": "displacement objects (all checks)"},
        "Effects": {"gate": "Data host - effects gate.json", "rate": round(100 * sum(ef[k]["summary"]["pass"] for k in ("speed", "ccFlags", "expiry", "ticks", "durationSource", "reapply", "damage", "energy"))
                                                                 / sum(ef[k]["summary"]["total"] for k in ("speed", "ccFlags", "expiry", "ticks", "durationSource", "reapply", "damage", "energy")), 2),
                    "n": sum(ef[k]["summary"]["total"] for k in ("speed", "ccFlags", "expiry", "ticks", "durationSource", "reapply", "damage", "energy")),
                    "unit": "buff checks (speed, cc, expiry, ticks, duration, reapply, damage, energy)"},
        "Cast": {"gate": "Data host - cast gate.json", "rate": ca["passPct"], "n": ca["castsReleased"], "unit": f"released casts, strict; timing-and-fields pass {ca['timingAndFieldsPassPct']}%"},
        "Rites": {"gate": "Data host - rites gate.json", "rate": round(100 * sc["baseAndPredictedMatch"] / (sc["baseAndPredictedMatch"] + sc["unexplained"] + sc["explainedByRites"]), 2),
                  "n": sc["baseAndPredictedMatch"] + sc["unexplained"] + sc["explainedByRites"],
                  "unit": f"synced constants vs predicted, unexplained {sc['unexplained']}; variant releases explained {rt['variantReleases']['explained'] + rt['variantReleases']['kit']}/{rt['variantReleases']['n']}"},
        "(none)": {"gate": None, "rate": None, "n": 0, "unit": "no component family"},
    }


# ---------------------------------------------------------------- evidence
def release_evidence():
    idx = load("Battlerite - v410 attributed original releases.json")
    obj, abi, rite, champ = collections.Counter(), collections.Counter(), collections.Counter(), collections.Counter()
    withloadout = 0
    for rc in idx["recordings"]:
        for r in rc["releases"]:
            obj[r["object"]] += 1
            abi[r["ability"]] += 1
            champ[r["champion"]] += 1
            for b in r["equippedBattlerites"]:
                rite[b] += 1
            withloadout += bool(r["equippedBattlerites"])
    return obj, abi, rite, champ, [(r["recording"], r["matchType"], len(r["releases"])) for r in idx["recordings"]], withloadout


def ledger_evidence():
    """Per object id: v410 sightings from the two ledgers (ability id and cast object id)."""
    seen = collections.Counter()
    per_champ = collections.defaultdict(lambda: {"abilities": 0, "v410Seen": 0, "reproduced": collections.Counter()})
    for fn in ("Battlerite roster parity ledger.json", "Battlerite - alternate ability evidence.json"):
        for c in load(fn)["champions"]:
            for a in c["abilities"]:
                n = sum(r["count"] for r in a.get("originalReferences", []) if r.get("gameplayVersion") == 410)
                for key in ("id", "castObject"):
                    if a.get(key):
                        seen[a[key]] += n
                s = per_champ[c["champion"]]
                s["abilities"] += 1
                s["v410Seen"] += n > 0
                s["reproduced"][a.get("reproducedPrivately", "unverified")] += 1
    return seen, per_champ


# ---------------------------------------------------------------- main
def family_of(components):
    comps = set(components)
    for fam, names in FAMILY_COMPONENTS:
        if comps & names:
            return fam
    return "(none)"


def main():
    cov = load("Battlerite - template coverage map.json")
    kit_names = {o["name"] for c in cov["champions"] for o in c["kit"]}
    exceptions = build_exceptions(kit_names)
    tables = gate_tables()
    fam_gate = family_gate_summary()
    rel_obj, rel_abi, rel_rite, rel_champ, rel_recs, with_loadout = release_evidence()
    led_seen, led_champ = ledger_evidence()

    rites = {r["id"]: r for r in gate("rites")["classification"]["perRite"]}
    unresolved = collections.defaultdict(list)
    for s in gate("rites")["classification"]["unresolvedModifiers"]:
        unresolved[s.split(".")[0]].append(s)
    rite_bespoke_names = {}
    for rid, r in rites.items():
        rite_bespoke_names[rid] = sorted({e.split(" ")[1] for e in r["effects"] if e.startswith("Hook/Bespoke ")})

    champions = []
    for c in cov["champions"]:
        objs = []
        for o in c["kit"]:
            fam = family_of(o["components"])
            rec = {"id": o["id"], "name": o["name"], "template": o["template"], "family": fam, "tier": o["tier"],
                   "bespokeConstants": o["bespokeConstants"], "ownStates": o["ownStates"], "riteHooks": o["riteHooks"]}
            gt = tables[fam].get(o["name"]) if fam in tables else None
            rec["gate"] = ({"n": gt["n"], "pass": gt["pass"], "rate": round(100 * gt["pass"] / gt["n"], 2), "checks": gt["what"]} if gt else None)
            v410 = rel_obj[o["id"]] + rel_abi[o["id"]]
            rec["v410Releases"] = v410
            rec["v410LedgerSightings"] = led_seen[o["id"]]
            if fam == "Rites":
                rec["v410RiteEquipped"] = rel_rite[o["id"]]
                names = rite_bespoke_names.get(o["id"], [])
                unres = unresolved.get(o["name"], [])
                rec["riteBespoke"] = names
                rec["riteUnresolvedModifiers"] = unres
                rec["bespokeConstants"] = names or [u.split(".")[1].split(" ")[0] for u in unres]
                rec["ownStates"] = []
            rec["v410Evidence"] = bool(gt or v410 or rec["v410LedgerSightings"] or rec.get("v410RiteEquipped"))
            ex = exceptions.get(fam, {}).get(o["name"])
            if fam == "(none)":
                rec["status"] = "unknown family"
            elif ex:
                rec["status"] = "exception (named)"
                rec["exception"] = ex
            elif (fam == "Rites" and (rec["riteBespoke"] or rec["riteUnresolvedModifiers"])) or (fam != "Rites" and o["tier"] == "bespoke"):
                rec["status"] = "bespoke (needs script)"
            elif (gt and fam != "Rites") or (fam == "Rites" and rec["v410RiteEquipped"]):
                rec["status"] = "generic, gated"
            else:
                rec["status"] = "generic, no replay evidence"
            if rec["status"] == "generic, gated":
                rec["score"] = round(rec["gate"]["rate"] / 100, 4) if rec["gate"] else 1.0
            elif rec["status"] == "generic, no replay evidence":
                rec["score"] = 0.5
            elif rec["status"] == "exception (named)":
                rec["score"] = 0.5 if ex["modeled"] else 0.0
            else:
                rec["score"] = 0.0
            rec["blocked"] = rec["status"] in ("bespoke (needs script)", "unknown family") or (rec["status"] == "exception (named)" and not ex["modeled"])
            names = list(rec["bespokeConstants"]) + list(rec["ownStates"])
            rec["mechanisms"] = sorted({cluster(n) for n in names})
            if rec["status"] == "unknown family":
                rec["mechanisms"] = sorted(set(rec["mechanisms"]) | {"no component family: " + (o["template"] or "unnamed template")})
            objs.append(rec)

        def stats(rows):
            cnt = collections.Counter(r["status"] for r in rows)
            n = len(rows)
            return {"objects": n, "status": {s: cnt.get(s, 0) for s in STATUS},
                    "readinessPct": round(100 * sum(r["score"] for r in rows) / n, 1) if n else None}

        base = [r for r in objs if r["family"] != "Rites"]
        rite_rows = [r for r in objs if r["family"] == "Rites"]
        all_s, base_s, rite_s = stats(objs), stats(base), stats(rite_rows)
        by_family = {}
        for f in FAMILIES:
            rows = [r for r in objs if r["family"] == f]
            if rows:
                by_family[f] = stats(rows)

        blockers = []
        for r in sorted((r for r in base if r["blocked"]),
                        key=lambda r: (-(len(r["bespokeConstants"]) + len(r["ownStates"])), r["name"]))[:5]:
            why = []
            if r["status"] == "exception (named)":
                why.append(f"exception, not modeled: {r['exception']['note']}")
            if r["status"] == "unknown family":
                why.append(f"no component family (template {r['template']})")
            if r["bespokeConstants"]:
                why.append("constants " + ", ".join(r["bespokeConstants"][:5]) + (" ..." if len(r["bespokeConstants"]) > 5 else ""))
            if r["ownStates"]:
                why.append("own states " + ", ".join(r["ownStates"][:5]) + (" ..." if len(r["ownStates"]) > 5 else ""))
            blockers.append({"object": r["name"], "id": r["id"], "family": r["family"], "template": r["template"], "status": r["status"],
                             "workSize": len(r["bespokeConstants"]) + len(r["ownStates"]), "why": "; ".join(why),
                             "mechanisms": r["mechanisms"], "gateRate": r["gate"]["rate"] if r["gate"] else None})
        rite_blocked = [r for r in rite_rows if r["blocked"]]
        rite_mech = collections.Counter(m for r in rite_blocked for m in r["mechanisms"])
        promotion = [{"object": r["name"], "family": r["family"], "gateRate": r["gate"]["rate"], "gateN": r["gate"]["n"]}
                     for r in base if r["status"] == "bespoke (needs script)" and r["gate"] and r["gate"]["n"] >= 10 and r["gate"]["rate"] >= 95]
        v410_rel = rel_champ.get(c["id"], 0)
        champions.append({
            "champion": c["champion"], "id": c["id"],
            "readinessPct": all_s["readinessPct"], "baseKitReadinessPct": base_s["readinessPct"], "ritesReadinessPct": rite_s["readinessPct"],
            "all": all_s, "baseKit": base_s, "rites": rite_s, "byFamily": by_family,
            "v410Evidence": {"releasesInIndex": v410_rel, "objectsWithEvidence": sum(r["v410Evidence"] for r in objs),
                             "baseObjectsWithEvidence": sum(r["v410Evidence"] for r in base),
                             "ritesEquippedInV410": sum(bool(r.get("v410RiteEquipped")) for r in rite_rows)},
            "ledger": {"abilities": led_champ[c["champion"]]["abilities"], "withV410Sighting": led_champ[c["champion"]]["v410Seen"],
                       "reproducedPrivately": dict(led_champ[c["champion"]]["reproduced"])},
            "topBlockers": blockers,
            "riteBlockers": {"blockedRites": len(rite_blocked), "of": len(rite_rows),
                             "topMechanisms": rite_mech.most_common(4)},
            "promotionCandidates": promotion,
            "objects": objs,
        })

    # ---------------- mechanisms across champions
    mech = collections.defaultdict(lambda: {"base": collections.defaultdict(set), "rites": collections.defaultdict(set), "names": collections.Counter()})
    for ch in champions:
        for r in ch["objects"]:
            if not r["blocked"]:
                continue
            side = "rites" if r["family"] == "Rites" else "base"
            for n in list(r["bespokeConstants"]) + list(r["ownStates"]):
                m = cluster(n)
                mech[m][side][ch["champion"]].add(r["name"])
                mech[m]["names"][n] += 1
            for m in r["mechanisms"]:
                if m.startswith("no component family"):
                    mech[m][side][ch["champion"]].add(r["name"])
    desc = {n: d for n, _, d in MECHANISMS}
    mechanisms = []
    for m, v in mech.items():
        mechanisms.append({
            "mechanism": m, "what": desc.get(m, "objects with no component family: need a new family or a per-object script" if m.startswith("no component") else "names no cluster rule matches"),
            "baseChampions": len(v["base"]), "baseObjects": sum(len(s) for s in v["base"].values()),
            "riteChampions": len(v["rites"]), "rites": sum(len(s) for s in v["rites"].values()),
            "champions": sorted(set(v["base"]) | set(v["rites"])),
            "topNames": [n for n, _ in v["names"].most_common(8)],
            "baseChampionList": sorted(v["base"]),
        })
    mechanisms.sort(key=lambda m: (-m["baseChampions"], -m["baseObjects"], -m["riteChampions"], m["mechanism"]))

    # ---------------- greedy order
    shared = {m["mechanism"] for m in mechanisms if m["mechanism"] not in (OTHER, "presentation only")}
    need = {}
    for ch in champions:
        clusters, oneoff = set(), 0
        for r in ch["objects"]:
            if r["family"] == "Rites" or not r["blocked"]:
                continue
            ms = set(r["mechanisms"]) - {"presentation only"}
            if OTHER in ms or not ms or any(m.startswith("no component family") for m in ms):
                oneoff += 1
            clusters |= {m for m in ms if m in shared and not m.startswith("no component family")}
        need[ch["champion"]] = (clusters, oneoff)
    base_rd = {c["champion"]: c["baseKitReadinessPct"] for c in champions}

    def greedy(pool):
        built, remaining, order = set(), set(pool), []
        while remaining:
            best = min(remaining, key=lambda n: (len(need[n][0] - built) + need[n][1], -base_rd[n], n))
            new = sorted(need[best][0] - built)
            built |= need[best][0]
            remaining.discard(best)
            order.append({"champion": best, "newMechanisms": new, "oneOffObjects": need[best][1],
                          "incrementalCost": len(new) + need[best][1], "baseKitReadinessPct": base_rd[best],
                          "cumulativeMechanisms": len(built)})
        return order

    order = greedy({c["champion"] for c in champions})
    with_ev = {c["champion"] for c in champions if rel_champ.get(c["id"])}
    order_verifiable = greedy(with_ev)

    ranking = sorted(champions, key=lambda c: (-c["readinessPct"], c["champion"]))
    tot = collections.Counter()
    for ch in champions:
        for r in ch["objects"]:
            tot[r["status"]] += 1
    fam_tot = collections.defaultdict(collections.Counter)
    for ch in champions:
        for r in ch["objects"]:
            fam_tot[r["family"]][r["status"]] += 1
    all_rows = [r for ch in champions for r in ch["objects"]]
    pres_only = sum(1 for r in all_rows if r["status"] == "bespoke (needs script)" and r["mechanisms"] and set(r["mechanisms"]) <= {"presentation only"})
    report = {
        "scope": "Per-champion readiness of the data-driven private Battlerite server, from the coverage map, the six component gates, the spec exception lists, "
                 "the roster ledgers and the v410 attributed release index.",
        "method": METHOD, "scoreRules": SCORE_NOTE,
        "inputs": ["Battlerite - template coverage map.json", "Data host - projectile/cast/strikes/movement/effects/rites gate.json",
                   "specs/projectile.md s10, melee-throw-area.md s4, movement.md s7 (parsed); cast-pipeline.md, battlerites.md, effects-and-buffs.md (named in script)",
                   "Battlerite roster parity ledger.json", "Battlerite - alternate ability evidence.json", "Battlerite - v410 attributed original releases.json"],
        "v410Index": {"recordings": rel_recs, "releases": sum(n for _, _, n in rel_recs), "releasesWithEquippedRites": with_loadout,
                      "championsWithReleases": sorted(c["champion"] for c in champions if rel_champ.get(c["id"])),
                      "championsWithoutAnyRelease": sorted(c["champion"] for c in champions if not rel_champ.get(c["id"])),
                      "distinctRitesEquipped": len(rel_rite)},
        "familyGates": fam_gate,
        "totals": {"objects": len(all_rows), "status": {s: tot.get(s, 0) for s in STATUS}, "presentationOnlyBespoke": pres_only,
                   "byFamily": {f: {s: fam_tot[f].get(s, 0) for s in STATUS} for f in FAMILIES if fam_tot[f]}},
        "ranking": [{"rank": i + 1, "champion": c["champion"], "readinessPct": c["readinessPct"], "baseKitReadinessPct": c["baseKitReadinessPct"],
                     "ritesReadinessPct": c["ritesReadinessPct"], "objects": c["all"]["objects"], "status": c["all"]["status"]} for i, c in enumerate(ranking)],
        "mechanisms": mechanisms,
        "recommendedOrder": order,
        "recommendedOrderVerifiable": order_verifiable,
        "champions": champions,
    }
    (OUT / "Battlerite - roster readiness.json").write_text(json.dumps(report, indent=1), encoding="utf-8")
    (OUT / "Battlerite - roster readiness.md").write_text(markdown(report), encoding="utf-8")
    print(json.dumps({"objects": len(all_rows), "status": dict(tot), "champions": len(champions)}))


# ---------------------------------------------------------------- markdown
SHORT = {"generic, gated": "gated", "generic, no replay evidence": "no evid.", "exception (named)": "exception",
         "bespoke (needs script)": "bespoke", "unknown family": "unknown"}


def markdown(r):
    L = ["# Battlerite roster readiness", "",
         "Generated by `work/arena-native/templates/readiness.py`. Every figure is read from the coverage map, the six component gates, the spec "
         "exception lists, the roster ledgers and the v410 attributed release index. Nothing was re-measured.", ""]
    t = r["totals"]
    L += ["## Method", ""] + [f"- {m}" for m in r["method"]] + ["", "Object scores:", ""] + [f"- {k}: {v}" for k, v in r["scoreRules"].items()] + [""]
    v = r["v410Index"]
    L += ["## What v410 evidence exists", "",
          f"The v410 release index holds {v['releases']} attributed releases in {len(v['recordings'])} recordings "
          f"({', '.join(f'{a} {b} {c}' for a, b, c in v['recordings'])}); {v['releasesWithEquippedRites']} releases carry a loadout, naming {v['distinctRitesEquipped']} distinct rites.", "",
          f"Champions with v410 releases ({len(v['championsWithReleases'])}): {', '.join(v['championsWithReleases'])}.", "",
          f"Champions with none ({len(v['championsWithoutAnyRelease'])}): {', '.join(v['championsWithoutAnyRelease'])}. "
          "Their objects can only be 'no replay evidence' or blocked; the readiness figure for them is an upper bound on what is verified.", ""]
    L += ["## Family gates", "", "| Family | Gate | Pass rate | n | Unit |", "| --- | --- | ---: | ---: | --- |"]
    for f, g in r["familyGates"].items():
        L.append(f"| {f} | {g['gate'] or '-'} | {g['rate'] if g['rate'] is not None else '-'} | {g['n']} | {g['unit']} |")
    L += ["", "## Kit objects by family and status", "", "| Family | " + " | ".join(SHORT[s] for s in STATUS) + " | total |", "| --- | " + " | ".join("---:" for _ in STATUS) + " | ---: |"]
    for f, d in t["byFamily"].items():
        L.append(f"| {f} | " + " | ".join(str(d[s]) for s in STATUS) + f" | {sum(d.values())} |")
    L.append("| **all** | " + " | ".join(f"**{t['status'][s]}**" for s in STATUS) + f" | **{t['objects']}** |")
    L += ["", f"{t['presentationOnlyBespoke']} bespoke objects have residue that is presentation-only by the cluster rules (still counted bespoke here; they are the cheapest to re-tier).", ""]
    L += ["## Ranking by readiness", "",
          "Readiness = mean object score, all kit objects. Base kit excludes battlerite (Upgrade) objects. "
          "Status columns count all objects.", "",
          "| # | Champion | Readiness | Base kit | Rites | Objects | gated | no evid. | exception | bespoke | unknown | v410 releases |",
          "| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |"]
    ch_by = {c["champion"]: c for c in r["champions"]}
    for x in r["ranking"]:
        s = x["status"]
        L.append(f"| {x['rank']} | {x['champion']} | {x['readinessPct']}% | {x['baseKitReadinessPct']}% | {x['ritesReadinessPct']}% | {x['objects']} | "
                 f"{s[STATUS[0]]} | {s[STATUS[1]]} | {s[STATUS[2]]} | {s[STATUS[3]]} | {s[STATUS[4]]} | {ch_by[x['champion']]['v410Evidence']['releasesInIndex']} |")
    L += ["", "## Shared bespoke mechanisms", "",
          "Residue of blocked objects (bespoke, unknown family, exception not modeled), clustered by constant and own-state names. "
          "'Base' counts non-Upgrade objects, 'Rites' counts battlerites with a Hook/Bespoke effect or unresolved modifier.", "",
          "| Mechanism | Base champions | Base objects | Rite champions | Rites | Most common names |", "| --- | ---: | ---: | ---: | ---: | --- |"]
    for m in r["mechanisms"]:
        L.append(f"| {m['mechanism']} | {m['baseChampions']} | {m['baseObjects']} | {m['riteChampions']} | {m['rites']} | {', '.join(m['topNames'][:6])} |")
    L += ["", "## Recommended order", "",
          "Greedy on incremental cost (new shared mechanisms plus one-off blocked objects), so each champion is finished once the mechanisms before it exist.", "",
          "| # | Champion | Base kit | One-off objects | New shared mechanisms | Cost | Mechanisms built |", "| ---: | --- | ---: | ---: | --- | ---: | ---: |"]
    for i, o in enumerate(r["recommendedOrder"], 1):
        L.append(f"| {i} | {o['champion']} | {o['baseKitReadinessPct']}% | {o['oneOffObjects']} | {', '.join(o['newMechanisms']) or '-'} | {o['incrementalCost']} | {o['cumulativeMechanisms']} |")
    L += ["", "### Champions with v410 evidence only", "",
          "Same greedy rule restricted to the champions whose abilities appear in the v410 release index, so each step can be gated against replays.", "",
          "| # | Champion | Base kit | One-off objects | New shared mechanisms | Cost | Mechanisms built |", "| ---: | --- | ---: | ---: | --- | ---: | ---: |"]
    for i, o in enumerate(r["recommendedOrderVerifiable"], 1):
        L.append(f"| {i} | {o['champion']} | {o['baseKitReadinessPct']}% | {o['oneOffObjects']} | {', '.join(o['newMechanisms']) or '-'} | {o['incrementalCost']} | {o['cumulativeMechanisms']} |")
    L += ["", "## Champions", ""]
    for c in sorted(r["champions"], key=lambda c: -c["readinessPct"]):
        s = c["all"]["status"]
        e = c["v410Evidence"]
        L += [f"### {c['champion']}", "",
              f"Readiness {c['readinessPct']}% (base kit {c['baseKitReadinessPct']}%, rites {c['ritesReadinessPct']}%). {c['all']['objects']} objects: "
              + ", ".join(f"{s[k]} {k}" for k in STATUS) + ".",
              f"v410: {e['releasesInIndex']} indexed releases, {e['baseObjectsWithEvidence']} of {c['baseKit']['objects']} base objects with any evidence, "
              f"{e['ritesEquippedInV410']} of {c['rites']['objects']} rites seen equipped. Ledger: {c['ledger']['abilities']} ability records, "
              f"{c['ledger']['withV410Sighting']} with a v410 sighting, reproduced {c['ledger']['reproducedPrivately']}.", "",
              "| Family | Objects | Readiness | " + " | ".join(SHORT[k] for k in STATUS) + " |", "| --- | ---: | ---: | " + " | ".join("---:" for _ in STATUS) + " |"]
        for f, d in c["byFamily"].items():
            L.append(f"| {f} | {d['objects']} | {d['readinessPct']}% | " + " | ".join(str(d["status"][k]) for k in STATUS) + " |")
        L += ["", "Top blockers (base kit):", ""]
        if c["topBlockers"]:
            for b in c["topBlockers"]:
                gr = f" (gate {b['gateRate']}%)" if b["gateRate"] is not None else ""
                L.append(f"- **{b['object']}** ({b['family']}, {b['status']}){gr}: {b['why']}. Mechanisms: {', '.join(b['mechanisms']) or '-'}.")
        else:
            L.append("- none")
        rb = c["riteBlockers"]
        L.append(f"- Rites: {rb['blockedRites']} of {rb['of']} need a script; mechanisms " + ", ".join(f"{m} ({n})" for m, n in rb["topMechanisms"]) + ".")
        if c["promotionCandidates"]:
            L.append("- Promotion candidates (bespoke by tier, gate >= 95% on >= 10 checks): " + ", ".join(
                f"{p['object']} {p['gateRate']}% n={p['gateN']}" for p in c["promotionCandidates"]) + ".")
        L.append("")
    return "\n".join(L)


if __name__ == "__main__":
    main()
