"""Ability-template constants vs the 416 champion abilities.

Usage: ability_constants.py <gameplay.json> <template coverage map.json> <out.json> [out.md]

For each constant declared by the Ability template (id 23) and by the components the abilities add
(AbilityWithCharges) count how many of the 416 champion abilities resolve to a value other than the
template default, list the common values, and attach the cast-pipeline rule that reads it.
The 416 set is the coverage map's kit objects whose direct template is Ability.
"""
import collections
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from gp_model import Gp, ABILITY

# constant -> (rule id, note). Rule ids refer to sections of specs/cast-pipeline.md.
RULE = {
    "Cooldown": ("R5 cooldown", "cooldown length"),
    "CastTime": ("R2 windup", "windup, release tick"),
    "PostCastTime": ("R3 post-cast", "post-cast length"),
    "CastObject": ("R2 windup", "object spawned at release"),
    "GlobalCooldown": ("R6 GCD", "lockout after any cast"),
    "IgnoreGlobalCooldown": ("R6 GCD", "skip GCD check"),
    "EnergyCost": ("R10 energy", "EX / ultimate cost"),
    "SubtractEnergy": ("R10 energy", "spend energy on cast"),
    "EXAbility": ("R10 energy", "EX variant ability id"),
    "EXSharedCooldown": ("R10 energy", "EX shares base cooldown"),
    "IsUltimateAbility": ("R10 energy", "ultimate gating"),
    "IsUltimateFamilyAbility": ("R10 energy", "ultimate gating"),
    "AbilityNext": ("R7 chain", "next ability in combo"),
    "AbilityResetTime": ("R7 chain", "window before chain resets"),
    "CanMoveWhileCasting": ("R12 movement", "move during windup"),
    "MoveSpeedFractionCasting": ("R12 movement", "speed fraction during windup"),
    "MoveSpeedFractionInDuration": ("R12 movement", "ease-in time"),
    "MoveSpeedFractionOutDuration": ("R12 movement", "ease-out time"),
    "MoveSpeedFractionDuration": ("R12 movement", "fraction hold time"),
    "MoveOptions": ("R12 movement", "movement mode flags"),
    "LockRotationDuringCast": ("R13 aim", "no turning during windup"),
    "CanInterruptOnMove": ("R14 interrupt", "cast cancels when moving"),
    "AlwaysInterruptOnMove": ("R14 interrupt", "cast cancels when moving"),
    "InterruptOnDamage": ("R14 interrupt", "cast cancels on damage"),
    "InterruptCooldown": ("R14 interrupt", "cooldown applied after interrupt"),
    "InterruptChanneling": ("R14 interrupt", "ability interrupts a channel"),
    "InterruptLowerPrio": ("R14 interrupt", "interrupts lower priority cast"),
    "InterruptedByAnything": ("R14 interrupt", ""),
    "IgnoreInterrupted": ("R14 interrupt", ""),
    "IgnoreInterruptType": ("R14 interrupt", ""),
    "DefaultInterrupt": ("R14 interrupt", "DO NOT CHANGE"),
    "SelfInterrupt": ("R14 interrupt", "DO NOT CHANGE"),
    "Priority": ("R14 interrupt", "cast priority"),
    "IgnorePostCasting": ("R3 post-cast", "can be cast during post-cast"),
    "StopCloseToEnemies": ("R13 aim", "auto-stop near enemies (client move)"),
    "StopDistance": ("R13 aim", ""),
    "StopConeAngle": ("R13 aim", ""),
    "StopDistanceIncludeOwnerRadius": ("R13 aim", ""),
    "ChargeupAbility": ("R8 chargeup", "hold-to-charge"),
    "ChargeupMinTime": ("R8 chargeup", ""),
    "ChargeupManualRelease": ("R8 chargeup", ""),
    "IsPrimaryChargedAbility": ("R8 chargeup", ""),
    "ForceReleaseInputBetweenCast": ("R4 input", "need key-up between casts"),
    "CastMode": ("R4 input", "input mode"),
    "MaxLatencyCompensation": ("R4 input", "latency forgiveness for press time"),
    "WaitForServerCast": ("R4 input", "client waits server ack"),
    "ManualAbilityGroup": ("R4 input", "slot grouping"),
    "UpdateChargesWhileCast": ("R9 charges", ""),
    "MaxCharges": ("R9 charges", "AbilityWithCharges"),
    "ConsumableCharges": ("R9 charges", "AbilityWithCharges"),
    "MissCooldown": ("R5 cooldown", "cooldown when the cast missed (own constant)"),
    "LevelBasedCooldown": ("R5 cooldown", "own constant"),
    "RealCooldown": ("R5 cooldown", "own constant"),
    "HideCastBar": ("presentation", ""),
    "BreaksStealth": ("R11 side effects", ""),
    "CanBeSpellBlocked": ("R11 side effects", ""),
    "IsOut": ("R11 side effects", ""),
    "IsHeavyAbility": ("R11 side effects", ""),
    "SwapCost": ("R11 side effects", ""),
    "Dismounts": ("R11 side effects", "mount interaction"),
    "IsMountedAbility": ("R11 side effects", ""),
    "UseBlessings": ("R11 side effects", ""),
    "IsUpgradeAbility": ("R11 side effects", ""),
    "IsConsumableAbility": ("R11 side effects", ""),
    "IsLimitBreakAbility": ("R11 side effects", ""),
    "CanMoveWhilePostCasting": ("R12 movement", "own constant"),
    "MoveSpeedFractionPostCasting": ("R12 movement", "own constant"),
    "InterruptOnMove": ("R14 interrupt", "own constant"),
}
PRES = {"EffectAsset", "SpriteAsset", "AnimationAsset", "LocalizationAsset"}


def is_default(tv, dv):
    if tv == dv:
        return True
    try:
        return abs(float(tv) - float(dv)) < 1e-9
    except ValueError:
        return False


def main():
    gp = Gp(sys.argv[1])
    cov = json.loads(Path(sys.argv[2]).read_text(encoding="utf-8"))
    abil = sorted({o["id"] for c in cov["champions"] for o in c["kit"] if o["template"] == "Ability"})
    assert all(ABILITY in gp.ancestors(i) for i in abil)
    names = collections.OrderedDict()
    for n, c in gp.rows[ABILITY]["_c"].items():
        names[n] = (c["ValueType"], c["Value"], "Ability")
    charges_example = None
    for i in abil:
        for a in gp.ancestors(i):
            if gp.name(a) == "AbilityWithCharges" and not gp.is_char(a):
                charges_example = charges_example or i
                for n, c in gp.rows[a]["_c"].items():
                    names.setdefault(n, (c["ValueType"], c["Value"], "AbilityWithCharges"))
    own = collections.Counter()
    for i in abil:
        seen = set()
        for a in [i] + gp.ancestors(i):
            seen |= set(gp.rows[a]["_c"])
        for n in seen - set(names):
            own[n] += 1
    out = []
    for n, (vt, dv, src) in names.items():
        vals = collections.Counter()
        for i in abil:
            r = gp.const(i, n)
            if r is not None and not is_default(r[1], dv):
                vals[r[1]] += 1
        rule = RULE.get(n, ("presentation" if vt in PRES else "unmapped", ""))
        out.append({"constant": n, "type": vt, "default": dv, "declaredBy": src, "nonDefault": sum(vals.values()),
                    "rule": rule[0], "note": rule[1], "distinctValues": len(vals),
                    "topValues": [[v, c] for v, c in vals.most_common(6)]})
    for n, c in own.most_common():
        vals = collections.Counter()
        vt = None
        for i in abil:
            r = gp.const(i, n)
            if r:
                vt = r[0]
                vals[r[1]] += 1
        out.append({"constant": n, "type": vt, "default": None, "declaredBy": "ability row only", "nonDefault": c,
                    "rule": RULE.get(n, ("unmapped", ""))[0], "note": RULE.get(n, ("", ""))[1],
                    "distinctValues": len(vals), "topValues": [[v, k] for v, k in vals.most_common(6)]})
    states = [{"state": n, "type": s["ValueType"], "sync": s["SyncType"], "default": s["Value"], "from": "Ability"}
              for n, s in gp.rows[ABILITY]["_s"].items()]
    if charges_example:
        for a in gp.ancestors(charges_example):
            if gp.name(a) == "AbilityWithCharges" and not gp.is_char(a):
                states += [{"state": n, "type": s["ValueType"], "sync": s["SyncType"], "default": s["Value"],
                            "from": "AbilityWithCharges"} for n, s in gp.rows[a]["_s"].items()]
    report = {"abilityCount": len(abil), "constants": out, "states": states}
    Path(sys.argv[3]).write_text(json.dumps(report, indent=1), encoding="utf-8")
    if len(sys.argv) > 4:
        lines = ["| constant | type | default | non-default of %d | rule | common non-default values |" % len(abil),
                 "|---|---|---|---:|---|---|"]
        for o in out:
            tv = ", ".join("%s x%d" % (v[:18], c) for v, c in o["topValues"][:4])
            lines.append("| %s | %s | %s | %d | %s | %s |" % (o["constant"], o["type"], o["default"], o["nonDefault"], o["rule"], tv))
        Path(sys.argv[4]).write_text("\n".join(lines), encoding="utf-8")
    print(len(abil), "abilities,", len(out), "constants")


main()
