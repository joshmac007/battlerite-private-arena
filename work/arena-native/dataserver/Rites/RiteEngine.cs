// Data-driven battlerite (Upgrade) engine. Spec: specs/battlerites.md. Gate: Rites/RitesGate.cs.
//
// Retail model (from Gameplay.go.bin v410):
//   * A battlerite is a type deriving from template Upgrade (1289093466): UpgradeAbilitySlot (StunShared.AbilitySlot),
//     UpgradeType (StunShared.UpgradeType, tooltip category), AbilityType (the ability it belongs to), plus free-form
//     constants. 18 rites also derive from component UpgradeCooldownReduction (CooldownReduction, CooldownReductionAbilities).
//   * Kit objects name the rites that change them with `Upgrade<Name>` GameObjectTypeId constants ("hooks"). The hook
//     name is the server code's name and often differs from the rite's name (ColdSnapThrow.UpgradeCrystallizedGround
//     -> IceAgeUpgrade). The retail server reads the rite's constants from the hooked object's own logic.
//   * Equipped rites per champion are synced on BattleriteStateSystem (1492120810): Owner + EquippedBattlerites list.
//
// This engine turns the free-form constants into effects by name rules (RiteCatalog.Classify), so that components read
// modified data through RiteLoadout.Effective(type) without per-rite code:
//   (a) NumericModifier : Bonus<X>/<X>Bonus/<X>Modifier/<X>Increase add to X; <X>Factor (X a non-buff stat) multiplies X by 1+v;
//                         <X>Decrease/<X>Reduction subtract; exact-name override when the rite spawns nothing.
//   (b) Variant         : GameObjectTypeId constants that point at another Ability (ExtendedAbility, NewAbilityType, RecastAbility...).
//   (c) Trigger         : GameObjectTypeId constants that point at a non-ability object (BuffType, DebuffType, AbilityToTrigger...),
//                         with the parameters (Duration, BuffDuration, DurationModifier...) attached.
//   (d) Hook            : `Upgrade<Name>` hooks on kit objects plus every constant the rules leave uninterpreted (bespoke logic).
//   (e) Resource        : cooldown (CooldownReduction*, *CooldownIncrease/Decrease), charges (*Charges), energy (*Energy*), health.
// (a), (b) and unconditional (e) are applied generically; (c) and (d) are exposed as queries.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DataHost.Rites {

public enum RiteClass { NumericModifier, Variant, Trigger, Hook, Resource }

public enum RiteOp {
    Add,            // target += v
    Factor,         // target *= (1 + v)
    Set,            // target = v
    VariantReplace, // ability slot casts Target instead of the rite's AbilityType
    VariantRecast,  // a recast ability (RecastBuff window) appears after casting the rite's ability
    VariantGrant,   // an extra/alternative ability made available by the rite's logic (buff-granted, conditional)
    Trigger,        // spawn/apply Target (buff, projectile, area...) from the rite's ability or hooked objects
    Cooldown,       // ability Cooldown += v (negative = reduction)
    CooldownOnEvent,// cooldown reduction applied by bespoke logic on an event (hit, recast...), not static
    Charges,        // ability MaxCharges += v
    Energy,         // energy cost/gain related value (bespoke)
    Health,         // max health/shield/heal pool related value (bespoke)
    HookFlag,       // the hooked object's logic checks the rite
    Bespoke,        // constant read by bespoke logic (no generic meaning)
}

/// <summary>One interpreted rite constant.</summary>
public sealed class RiteEffect {
    public RiteClass Class;
    public RiteOp Op;
    public RetailType Rite;
    /// <summary>The rite constant that carries the value (null for hook flags).</summary>
    public RetailConst Source;
    /// <summary>Object whose constant is changed / ability replaced / object spawned (null when unresolved).</summary>
    public RetailType Target;
    /// <summary>Constant (or state) name on Target that is modified (NumericModifier/Resource), or hook constant name (Hook).</summary>
    public string TargetConst;
    public double Value;
    /// <summary>Ability slot (StunShared.AbilitySlot ordinal; 999 none) for variants.</summary>
    public int Slot = 999;
    /// <summary>False when the rule could not find the target constant/object (still classified).</summary>
    public bool Resolved;
    /// <summary>True for effects applied generically by RiteLoadout.Effective (static, unconditional).</summary>
    public bool Applied;
    /// <summary>Trigger parameters attached to this trigger effect (Duration, BuffDuration, DurationModifier...).</summary>
    public List<RetailConst> Parameters = new List<RetailConst>();
    /// <summary>Numeric modifiers that apply only to the triggered object (e.g. NoEscape DurationModifier on BurrowAlternate).</summary>
    public List<RiteEffect> TriggeredModifiers = new List<RiteEffect>();
    public string Note;
    public override string ToString() {
        return Class + "/" + Op + " " + (Source != null ? Source.Name : "") + (Target != null ? " -> " + Target.Name : "") +
               (TargetConst != null ? "." + TargetConst : "") + (Op == RiteOp.Add || Op == RiteOp.Factor || Op == RiteOp.Set || Op == RiteOp.Cooldown || Op == RiteOp.Charges ? " " + Value.ToString("R", CultureInfo.InvariantCulture) : "");
    }
}

/// <summary>A battlerite with its resolved targets and interpreted effects.</summary>
public sealed class RiteInfo {
    public RetailType Type;
    public string Champion;
    public RetailType Ability;          // AbilityType (null for 7 passive/kit-wide rites)
    public int Slot;                    // UpgradeAbilitySlot ordinal (999 = None)
    public int Category;                // UpgradeType ordinal
    public bool HasCooldownComponent;   // inherits UpgradeCooldownReduction
    /// <summary>Kit objects whose Upgrade&lt;Name&gt; constant points at this rite, with the hook constant name.</summary>
    public List<KeyValuePair<RetailType, string>> Hooks = new List<KeyValuePair<RetailType, string>>();
    /// <summary>Objects searched to resolve modifier stems: hooks, then the ability's cast object and its references, then the ability.</summary>
    public List<RetailType> Targets = new List<RetailType>();
    public List<RiteEffect> Effects = new List<RiteEffect>();
    public HashSet<RiteClass> Classes = new HashSet<RiteClass>();
    public RiteClass Primary;
    public override string ToString() { return Type.Name + " (" + Type.Id + ")"; }
}

public sealed class RiteCatalog {
    public const int UpgradeTemplate = 1289093466, UpgradeCooldownReductionComponent = 39786471, AbilityTemplate = 23,
                     BattleriteStateSystem = 1492120810, BuffTemplate = 22;
    public static readonly string[] SlotNames = { "M1", "M2", "Space", "Q", "E", "R", "F", "Passive" };
    public static readonly string[] CategoryNames = { "Defense", "Offense", "Mobility", "Utility", "Support", "Control", "Mixed" };
    static readonly HashSet<string> Meta = new HashSet<string> { "Name", "Description", "Icon", "GoldCost", "UpgradeType", "UpgradeAbilitySlot", "AbilityType", "OriginalOwnerOnly", "CooldownReductionIncludeEX", "TooltipData" };

    public readonly RetailCatalog Data;
    readonly Dictionary<int, RiteInfo> byId = new Dictionary<int, RiteInfo>();
    readonly Dictionary<int, List<KeyValuePair<RiteInfo, string>>> hooksByTarget = new Dictionary<int, List<KeyValuePair<RiteInfo, string>>>();
    public IReadOnlyCollection<RiteInfo> Rites { get { return byId.Values; } }
    public RiteInfo Info(int id) { RiteInfo r; return byId.TryGetValue(id, out r) ? r : null; }

    /// <summary>
    /// Load the champion rites. <paramref name="riteIds"/> = explicit list (e.g. the 467 of the coverage map); null = every
    /// Upgrade-derived type under Characters\ whose path contains "Upgrades" or that is referenced by a hook.
    /// </summary>
    public RiteCatalog(RetailCatalog data, IEnumerable<KeyValuePair<int, string>> riteIds = null) {
        Data = data;
        var ids = riteIds != null ? riteIds.ToList()
            : data.Types.Where(t => t.IsCharacterPath && t.Id != UpgradeTemplate && t.Is(UpgradeTemplate)).Select(t => new KeyValuePair<int, string>(t.Id, null)).ToList();
        // hooks: every Upgrade* GameObjectTypeId constant (own, not inherited) that names a rite
        var rawHooks = new Dictionary<int, List<KeyValuePair<RetailType, string>>>();
        foreach (var t in data.Types) foreach (var c in t.OwnConsts) {
            if (!c.Name.StartsWith("Upgrade", StringComparison.Ordinal) || c.ValueType != "GameObjectTypeId") continue;
            int v; if (!int.TryParse(c.Value.Split(' ')[0], out v) || v == 0) continue;
            List<KeyValuePair<RetailType, string>> l; if (!rawHooks.TryGetValue(v, out l)) rawHooks[v] = l = new List<KeyValuePair<RetailType, string>>();
            l.Add(new KeyValuePair<RetailType, string>(t, c.Name));
        }
        foreach (var kv in ids) {
            RetailType t; if (!data.TryGet(kv.Key, out t)) continue;
            var r = new RiteInfo { Type = t, Champion = kv.Value };
            r.Ability = t.TypeRef("AbilityType");
            r.Slot = t.Enum("UpgradeAbilitySlot").Value;
            r.Category = t.Enum("UpgradeType").Value;
            r.HasCooldownComponent = t.Is(UpgradeCooldownReductionComponent);
            List<KeyValuePair<RetailType, string>> hl;
            if (rawHooks.TryGetValue(t.Id, out hl)) r.Hooks.AddRange(hl);
            byId[t.Id] = r;
            foreach (var h in r.Hooks) {
                List<KeyValuePair<RiteInfo, string>> l; if (!hooksByTarget.TryGetValue(h.Key.Id, out l)) hooksByTarget[h.Key.Id] = l = new List<KeyValuePair<RiteInfo, string>>();
                l.Add(new KeyValuePair<RiteInfo, string>(r, h.Value));
            }
        }
        foreach (var r in byId.Values) Classify(r);
    }

    /// <summary>Rites hooked by a kit object (its Upgrade&lt;Name&gt; constants), with the hook constant name.</summary>
    public IReadOnlyList<KeyValuePair<RiteInfo, string>> HooksOn(int typeId) {
        List<KeyValuePair<RiteInfo, string>> l; return hooksByTarget.TryGetValue(typeId, out l) ? (IReadOnlyList<KeyValuePair<RiteInfo, string>>)l : new KeyValuePair<RiteInfo, string>[0];
    }

    // ---------------------------------------------------------------- classification rules
    static bool IsNumeric(RetailConst c) { return c.ValueType == "Float" || c.ValueType == "Int"; }
    bool IsAbility(RetailType t) { return t != null && t.Is(AbilityTemplate); }
    static double Num(RetailConst c) { return RetailValue.Float(c.Value); }

    // stats that are buff parameters when named <X>Factor (Slow/Haste/... factors are set on the spawned buff, not multipliers)
    static readonly HashSet<string> FactorStats = new HashSet<string> { "Range", "Radius", "Duration", "Damage", "Healing", "Speed", "Distance", "Knockback", "KnockbackRange", "Cooldown", "Size", "Width", "Length", "Shield", "ShieldAmount" };

    RetailType FindTarget(RiteInfo r, string constName, bool numericOnly) {
        foreach (var t in r.Targets) { RetailConst c; if (t.TryConst(constName, out c) && (!numericOnly || IsNumeric(c)) && !c.Owner.Is(UpgradeTemplate)) return t; }
        return null;
    }

    void BuildTargets(RiteInfo r) {
        var seen = new HashSet<int>();
        Action<RetailType> add = x => { if (x != null && x.Id != r.Type.Id && seen.Add(x.Id)) r.Targets.Add(x); };
        foreach (var h in r.Hooks) add(h.Key);
        if (r.Ability != null) {
            var cast = r.Ability.TypeRef("CastObject");
            add(cast);
            if (cast != null) foreach (var c in cast.Consts.Values) if (c.ValueType == "GameObjectTypeId" && !c.Name.StartsWith("Upgrade", StringComparison.Ordinal)) {
                RetailType x; int v = RetailValue.TypeId(c.Value); if (v != 0 && Data.TryGet(v, out x) && x.IsCharacterPath && !IsAbility(x)) add(x);
            }
            add(r.Ability);
        }
    }

    void Classify(RiteInfo r) {
        BuildTargets(r);
        var t = r.Type;
        var own = t.Consts.Values.Where(c => !Meta.Contains(c.Name) && (c.Owner == t || c.Owner.Id == UpgradeCooldownReductionComponent)).ToList();
        var used = new HashSet<string>();
        Func<RetailConst, RiteClass, RiteOp, RiteEffect> mk = (c, cl, op) => {
            var e = new RiteEffect { Class = cl, Op = op, Rite = t, Source = c };
            if (c != null && IsNumeric(c)) e.Value = Num(c);
            r.Effects.Add(e); if (c != null) used.Add(c.Name); return e;
        };
        bool recastWindow = own.Any(c => c.Name.Contains("Recast"));

        // (b) variants and (c) triggers: object references
        var triggers = new List<RiteEffect>(); var refs = new List<RetailConst>();
        foreach (var c in own.Where(c => c.ValueType == "GameObjectTypeId")) {
            RetailType x; int v = RetailValue.TypeId(c.Value);
            if (v == 0 || !Data.TryGet(v, out x)) { used.Add(c.Name); continue; }
            if (IsAbility(x)) {
                if (r.Ability != null && x.Id == r.Ability.Id) { used.Add(c.Name); continue; }   // SunwellAbility = own ability (reference for bespoke cooldown logic)
                // ability references used by resource logic (CooldownAbility, ChargeAbilityType, AbilityReset, <P>AbilityType with <P>CooldownReduction)
                var prefix = StripSuffix(c.Name, "AbilityType", "Ability");
                if (c.Name.Contains("Cooldown") || c.Name.Contains("Charge") || c.Name.Contains("Reset") ||
                    own.Any(o => o.Name != c.Name && o.Name.StartsWith(prefix, StringComparison.Ordinal) && ResourceName(o.Name) && prefix.Length > 2)) { used.Add(c.Name); refs.Add(c); continue; }
                RiteOp op = c.Name.Contains("Recast") || recastWindow ? RiteOp.VariantRecast
                          : c.Name.Contains("Replace") ? RiteOp.VariantReplace
                          : (c.Name == "ExtendedAbility" || c.Name == "NewAbilityType" || c.Name == "AbilityExtended" || x.Name.Contains("Extended") || c.Name == "Ability" || c.Name.EndsWith("AbilityType1") || c.Name.EndsWith("AbilityType2") || c.Name == "RookBounceAbility") ? RiteOp.VariantReplace
                          : RiteOp.VariantGrant;
                // rename conventions: <Rite>Ability pointing at an "Extended"/alternative of the same slot = replacement
                if (op == RiteOp.VariantGrant && r.Ability != null && SameFamily(r.Ability, x)) op = RiteOp.VariantReplace;
                var e = mk(c, RiteClass.Variant, op); e.Target = x; e.Resolved = true;
                e.Slot = SlotFor(r, own);
            } else {
                var e = mk(c, RiteClass.Trigger, RiteOp.Trigger); e.Target = x; e.Resolved = true; e.TargetConst = c.Name;
                triggers.Add(e);
            }
        }
        // trigger parameters: <stem>Duration etc. where stem = trigger constant name minus Type/Buff/Debuff suffix; or a
        // constant that exists on the triggered type; or a generic name when there is exactly one trigger.
        foreach (var c in own.Where(c => !used.Contains(c.Name) && IsNumeric(c) && !ResourceName(c.Name))) {
            RiteEffect host = null; string mod = null;
            foreach (var e in triggers) {
                var stem = StripSuffix(e.TargetConst, "Type", "Buff", "Debuff", "Object", "ObjectType");
                if (stem.Length >= 3 && c.Name.StartsWith(stem, StringComparison.Ordinal) && c.Name.Length > stem.Length) { host = e; break; }
            }
            if (host == null) foreach (var e in triggers) {
                RetailConst tc;
                if (e.Target.TryConst(c.Name, out tc) && IsNumeric(tc)) { host = e; break; }
                var stat = StripSuffix(c.Name, "Modifier");
                if (stat != c.Name && e.Target.TryConst(stat, out tc) && IsNumeric(tc)) { host = e; mod = stat; break; }
                if (stat != c.Name && e.Target.TryConst(stat + "Duration", out tc) && IsNumeric(tc)) { host = e; mod = stat + "Duration"; break; }
            }
            if (host == null && triggers.Count == 1 && GenericParam(c.Name)) host = triggers[0];
            if (host == null) continue;
            used.Add(c.Name);
            if (mod != null && host.TargetConst == "AbilityToTrigger")
                host.TriggeredModifiers.Add(new RiteEffect { Class = RiteClass.NumericModifier, Op = RiteOp.Add, Rite = t, Source = c, Target = host.Target, TargetConst = mod, Value = Num(c), Resolved = true });
            else host.Parameters.Add(c);
        }

        // (e) resources
        foreach (var c in own.Where(c => !used.Contains(c.Name) && IsNumeric(c))) {
            var n = c.Name;
            if (n == "CooldownReduction" || (n.EndsWith("CooldownReduction") || n.EndsWith("CooldownDecrease")) || n.EndsWith("CooldownIncrease")) {
                bool plain = n == "CooldownReduction" || n.EndsWith("CooldownIncrease");
                bool onEvent = n.Contains("OnHit") || !plain;
                var e = mk(c, RiteClass.Resource, onEvent ? RiteOp.CooldownOnEvent : RiteOp.Cooldown);
                e.Value = (n.EndsWith("Increase") ? 1 : -1) * Num(c);
                e.TargetConst = "Cooldown";
                e.Target = CooldownTarget(r, own, n);
                e.Resolved = e.Target != null;
                e.Applied = !onEvent && e.Resolved;
                continue;
            }
            if (n.Contains("CooldownReduction") || n.Contains("Cooldown")) { var e = mk(c, RiteClass.Resource, RiteOp.CooldownOnEvent); e.Value = -Num(c); e.TargetConst = "Cooldown"; e.Target = r.Ability; continue; }
            if (c.ValueType == "Int" && n.EndsWith("Charges") && !n.Contains("Weapon") && !n.StartsWith("Min")) {
                var ab = AbilityRef(r, own, n) ?? r.Ability;
                bool charged = ab != null && ab.HasConst("MaxCharges");
                var e = mk(c, RiteClass.Resource, RiteOp.Charges); e.Target = ab; e.TargetConst = "MaxCharges";
                // "MaxCharges" on a rite with ChargesRestored (Moonlight) is a conditional cap: bespoke
                e.Resolved = charged; e.Applied = charged && !own.Any(o => o.Name == "ChargesRestored") && n != "BoltedMaxCharges";
                if (n == "MaxCharges" && e.Applied && ab != null) e.Value = Num(c) - ab.Int("MaxCharges");  // absolute cap -> delta
                continue;
            }
            if (n.Contains("Charges") || n.Contains("Recharge")) { var e = mk(c, RiteClass.Resource, RiteOp.Charges); e.Target = r.Ability; e.TargetConst = "MaxCharges"; e.Note = "bespoke charge logic"; continue; }
            if (n.Contains("Energy")) { var e = mk(c, RiteClass.Resource, RiteOp.Energy); e.Target = r.Ability; continue; }
            if (n == "BonusHealth" || n.EndsWith("MaxHealth") || n == "Health") { var e = mk(c, RiteClass.Resource, RiteOp.Health); e.Target = r.Targets.FirstOrDefault(); continue; }
        }

        // (a) numeric modifiers on target constants
        foreach (var c in own.Where(c => !used.Contains(c.Name) && IsNumeric(c))) {
            var n = c.Name; string stem = null; RiteOp op = RiteOp.Add; double sign = 1;
            if (n.StartsWith("Bonus", StringComparison.Ordinal) && n.Length > 5) stem = n.Substring(5);
            else if (n.EndsWith("Bonus") && n.Length > 5) stem = n.Substring(0, n.Length - 5);
            else if (n.EndsWith("Modifier") && n.Length > 8) stem = n.Substring(0, n.Length - 8);
            else if (n.EndsWith("Increase") && n.Length > 8) stem = n.Substring(0, n.Length - 8);
            else if (n.EndsWith("Decrease") && n.Length > 8) { stem = n.Substring(0, n.Length - 8); sign = -1; }
            else if (n.EndsWith("Reduction") && n.Length > 9 && n != "DamageReduction") { stem = n.Substring(0, n.Length - 9); sign = -1; }
            else if ((n.EndsWith("Factor") || n.EndsWith("IncreaseFactor") || n.EndsWith("BonusFactor")) && n.Length > 6) {
                var s = StripSuffix(n, "IncreaseFactor", "BonusFactor", "Factor");
                if (FactorStats.Contains(s)) { stem = s; op = RiteOp.Factor; }
            }
            if (stem != null) {
                var tgt = FindTarget(r, stem, true);
                // Range/Radius "Bonus" values below 1 are fractions (ArcaneShenanigans RangeFactor 0.15 is a verified factor; a +0.1 m
                // range rite is implausible): treated as factors, unverified until a replay carries one (see spec).
                bool fraction = op == RiteOp.Add && sign > 0 && n.Contains("Bonus") && (stem == "Range" || stem == "Radius") && Math.Abs(Num(c)) < 1;
                if (fraction) op = RiteOp.Factor;
                var e = mk(c, RiteClass.NumericModifier, op); e.Value = sign * Num(c); e.TargetConst = stem; e.Target = tgt; e.Resolved = tgt != null;
                if (fraction) e.Note = "fractional Range/Radius bonus treated as factor (unverified)";
                e.Applied = e.Resolved && !n.EndsWith("Tooltip");
                if (!e.Resolved) e.Note = "stem '" + stem + "' not a numeric constant on any target object";
                continue;
            }
            // exact-name override: only when the rite spawns nothing (otherwise the name is a parameter of the new effect)
            if (triggers.Count == 0) {
                var tgt = FindTarget(r, n, true);
                if (tgt != null && r.Hooks.Any(h => h.Key.Id == tgt.Id)) {
                    var e = mk(c, RiteClass.NumericModifier, RiteOp.Set); e.Target = tgt; e.TargetConst = n; e.Resolved = true;
                    e.Note = "same-name constant on hooked object; treated as an override (unverified)";
                    continue;
                }
            }
        }
        // (d) hooks and bespoke residue
        foreach (var h in r.Hooks) r.Effects.Add(new RiteEffect { Class = RiteClass.Hook, Op = RiteOp.HookFlag, Rite = t, Target = h.Key, TargetConst = h.Value, Resolved = true });
        foreach (var c in own.Where(c => !used.Contains(c.Name) && !c.ValueType.EndsWith("Asset") && c.ValueType != "GameValueList")) mk(c, RiteClass.Hook, RiteOp.Bespoke);
        // UpgradeCooldownReduction list is consumed by the cooldown rule; other lists are bespoke parameters
        foreach (var c in own.Where(c => !used.Contains(c.Name) && c.ValueType == "GameValueList" && c.Name != "CooldownReductionAbilities")) mk(c, RiteClass.Hook, RiteOp.Bespoke);

        foreach (var e in r.Effects) r.Classes.Add(e.Class);
        r.Primary = r.Classes.Contains(RiteClass.Variant) ? RiteClass.Variant
                  : r.Classes.Contains(RiteClass.Trigger) ? RiteClass.Trigger
                  : r.Effects.Any(e => e.Class == RiteClass.Resource && e.Applied) ? RiteClass.Resource
                  : r.Effects.Any(e => e.Class == RiteClass.NumericModifier && e.Applied) ? RiteClass.NumericModifier
                  : r.Classes.Contains(RiteClass.Resource) ? RiteClass.Resource
                  : RiteClass.Hook;
    }

    static bool ResourceName(string n) { return n.Contains("Cooldown") || n.EndsWith("Charges") || n.Contains("Energy"); }
    static bool GenericParam(string n) {
        return n == "Duration" || n == "Damage" || n == "Healing" || n == "Radius" || n == "Delay" || n == "Ticks" || n.EndsWith("Duration") || n.EndsWith("Factor") ||
               n == "ShieldValue" || n == "ShieldAmount" || n == "Count";
    }
    static string StripSuffix(string s, params string[] suffixes) {
        foreach (var x in suffixes) if (s.EndsWith(x, StringComparison.Ordinal) && s.Length > x.Length) return s.Substring(0, s.Length - x.Length);
        return s;
    }
    static bool SameFamily(RetailType a, RetailType b) {
        var na = a.Name.Replace("Ability", ""); return b.Name.Contains(na);
    }
    int SlotFor(RiteInfo r, List<RetailConst> own) {
        foreach (var n in new[] { "AbilitySlot", "RecastSlot", "RecastSlotId", "Slot", "RecastAbilitySlot" }) {
            var c = own.FirstOrDefault(x => x.Name == n); if (c != null) return RetailValue.Int(c.Value);
        }
        return r.Slot;
    }
    RetailType AbilityRef(RiteInfo r, List<RetailConst> own, string constName) {
        // <Prefix>Charges / <Prefix>CooldownReduction pairs with <Prefix>Ability / CooldownAbility(Type) when present
        foreach (var p in new[] { "Charges", "CooldownReduction", "CooldownIncrease", "CooldownDecrease", "MaxCharges" }) {
            if (!constName.EndsWith(p)) continue;
            var prefix = constName.Substring(0, constName.Length - p.Length);
            foreach (var cand in new[] { prefix + "Ability", prefix + "AbilityType", "CooldownAbility", "CooldownAbilityType", "ChargeAbilityType" }) {
                var c = own.FirstOrDefault(x => x.Name == cand && x.ValueType == "GameObjectTypeId");
                RetailType t; if (c != null && Data.TryGet(RetailValue.TypeId(c.Value), out t) && IsAbility(t)) return t;
            }
        }
        return null;
    }
    RetailType CooldownTarget(RiteInfo r, List<RetailConst> own, string constName) {
        return AbilityRef(r, own, constName) ?? r.Ability;
    }

    /// <summary>Abilities whose Cooldown a cooldown effect changes: CooldownReductionAbilities when present (UpgradeCooldownReduction), else the target.</summary>
    public IEnumerable<RetailType> CooldownAbilities(RiteEffect e) {
        var list = e.Rite.TypeIdList("CooldownReductionAbilities");
        if (e.Source != null && e.Source.Name == "CooldownReduction" && list.Length > 0) {
            foreach (var id in list) { RetailType t; if (id != 0 && Data.TryGet(id, out t)) yield return t; }
            // CooldownReductionIncludeEX: the EX variants of those abilities too
            if (e.Rite.Bool("CooldownReductionIncludeEX", true)) foreach (var id in list) { RetailType t; if (Data.TryGet(id, out t)) { var ex = t.TypeRef("EXAbility"); if (ex != null) yield return ex; } }
        } else if (e.Target != null) {
            yield return e.Target;
            var ex = e.Target.TypeRef("EXAbility"); if (ex != null) yield return ex;
        }
    }
}

/// <summary>The equipped rites of one champion and the effective data they produce.</summary>
public sealed class RiteLoadout {
    public readonly RiteCatalog Catalog;
    public readonly IReadOnlyList<RiteInfo> Rites;
    readonly Dictionary<int, List<RiteEffect>> constMods = new Dictionary<int, List<RiteEffect>>();   // target type -> applied (a)
    readonly Dictionary<int, List<RiteEffect>> abilityMods = new Dictionary<int, List<RiteEffect>>(); // ability -> applied (e)
    readonly Dictionary<int, RiteEffect> replace = new Dictionary<int, RiteEffect>();                 // base ability -> replacement
    readonly Dictionary<int, int> replacedBase = new Dictionary<int, int>();                          // replacement -> base ability
    readonly Dictionary<int, EffectiveType> cache = new Dictionary<int, EffectiveType>();
    public readonly List<string> Unknown = new List<string>();

    public RiteLoadout(RiteCatalog catalog, IEnumerable<int> equipped) {
        Catalog = catalog;
        var list = new List<RiteInfo>();
        foreach (var id in equipped) { var r = catalog.Info(id); if (r != null) list.Add(r); else Unknown.Add(id.ToString()); }
        Rites = list;
        var equippedIds = new HashSet<int>(list.Select(x => x.Type.Id));
        foreach (var r in list) {
            var repEffects = new List<RiteEffect>();
            foreach (var e in r.Effects) {
                if (e.Class == RiteClass.NumericModifier && e.Applied) Add(constMods, e.Target.Id, e);
                else if (e.Class == RiteClass.Resource && e.Applied) {
                    if (e.Op == RiteOp.Cooldown) foreach (var a in catalog.CooldownAbilities(e)) Add(abilityMods, a.Id, e);
                    else if (e.Target != null) Add(abilityMods, e.Target.Id, e);
                } else if (e.Class == RiteClass.Variant && e.Op == RiteOp.VariantReplace && r.Ability != null) {
                    repEffects.Add(e);
                }
            }
            if (repEffects.Count == 1) {
                var e = repEffects[0]; replace[r.Ability.Id] = e; replacedBase[e.Target.Id] = r.Ability.Id;
            } else if (repEffects.Count > 1) {
                // Paired ability-replacement rites (HeatUpgrade + WildfireUpgrade, SurpriseAttackUpgrade + ThrowingTechniqueUpgrade,
                // FullyStockedUpgrade + DynamicSolutionUpgrade): AbilityType1 (or primary <Rite>Ability) applies alone, while
                // AbilityType2 (or the combined variant) applies only when the paired Upgrade* rite is also equipped.
                bool paired = r.Type.Consts.Values.Any(c => c.Owner == r.Type && c.ValueType == "GameObjectTypeId" && c.Name.StartsWith("Upgrade", StringComparison.Ordinal) && equippedIds.Contains(RetailValue.TypeId(c.Value)))
                    || list.Any(o => o != r && o.Ability != null && o.Ability.Id == r.Ability.Id && o.Effects.Any(e => e.Class == RiteClass.Variant && e.Op == RiteOp.VariantReplace));
                var ab1 = repEffects.FirstOrDefault(e => e.Source != null && e.Source.Name.EndsWith("AbilityType1", StringComparison.Ordinal));
                var ab2 = repEffects.FirstOrDefault(e => e.Source != null && e.Source.Name.EndsWith("AbilityType2", StringComparison.Ordinal));
                RiteEffect chosen;
                if (ab1 != null && ab2 != null) chosen = paired ? ab2 : ab1;
                else {
                    var ownName = repEffects.FirstOrDefault(e => e.Source != null && e.Source.Name == r.Type.Name.Replace("Upgrade", "Ability"));
                    var other = repEffects.FirstOrDefault(e => e != ownName);
                    chosen = (ownName != null && other != null) ? (paired ? other : ownName) : repEffects[repEffects.Count - 1];
                }
                replace[r.Ability.Id] = chosen;
                foreach (var e in repEffects) replacedBase[e.Target.Id] = r.Ability.Id;
            }
        }
    }
    static void Add(Dictionary<int, List<RiteEffect>> d, int k, RiteEffect e) { List<RiteEffect> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<RiteEffect>(); l.Add(e); }

    public bool Has(int riteId) { return Rites.Any(r => r.Type.Id == riteId); }

    /// <summary>Effective view of a retail type with this loadout's static modifiers applied.</summary>
    public EffectiveType Effective(RetailType t) {
        EffectiveType e; if (cache.TryGetValue(t.Id, out e)) return e;
        var mods = new List<RiteEffect>();
        List<RiteEffect> l;
        // a modifier on a kit object also applies to kit types that inherit it (GrandConjurationDuplicate : GrandConjuration
        // inherits the UpgradeArcaneShenanigans hook; replay: 7/7 duplicates fly 11.5)
        foreach (var anc in t.Ancestors) {
            if (anc != t && !anc.IsCharacterPath) continue;
            if (constMods.TryGetValue(anc.Id, out l)) mods.AddRange(l);
            if (anc == t && abilityMods.TryGetValue(t.Id, out l)) mods.AddRange(l);
        }
        // a replacement ability keeps the resource modifiers of the ability it replaces (Cosmic Reach's ExtendedCelestialSplit)
        int b; if (replacedBase.TryGetValue(t.Id, out b) && abilityMods.TryGetValue(b, out l)) mods.AddRange(l);
        return cache[t.Id] = new EffectiveType(t, mods, null);
    }
    public EffectiveType Effective(int typeId) { return Effective(Catalog.Data.Get(typeId)); }

    /// <summary>Effective view of an object spawned by a trigger (applies the trigger's own modifiers, e.g. NoEscape on BurrowAlternate).</summary>
    public EffectiveType EffectiveTriggered(RetailType t, RiteEffect trigger) {
        var basis = Effective(t);
        return new EffectiveType(t, basis.Modifiers.Concat(trigger.TriggeredModifiers).ToList(), trigger);
    }

    /// <summary>Ability actually cast from a slot whose kit ability is <paramref name="abilityId"/> (replacement variants).</summary>
    public int ResolveAbility(int abilityId) { RiteEffect e; return replace.TryGetValue(abilityId, out e) ? e.Target.Id : abilityId; }

    /// <summary>Kit ability that <paramref name="variantId"/> replaces under this loadout (0 when none).</summary>
    public int ReplacedBase(int variantId) { int b; return replacedBase.TryGetValue(variantId, out b) ? b : 0; }
    /// <summary>Rite effects that make <paramref name="abilityId"/> castable or spawn it outside its own slot (grant/recast variants, triggers).</summary>
    public IEnumerable<RiteEffect> Grants(int abilityId) {
        return Rites.SelectMany(r => r.Effects).Where(e => e.Target != null && e.Target.Id == abilityId && (e.Op == RiteOp.VariantGrant || e.Op == RiteOp.VariantRecast || e.Op == RiteOp.Trigger));
    }
    /// <summary>Conditional (bespoke, event-driven) cooldown effects on an ability or the kit ability it replaces.</summary>
    public IEnumerable<RiteEffect> ConditionalCooldown(int abilityId) {
        int b = ReplacedBase(abilityId);
        return Rites.SelectMany(r => r.Effects).Where(e => e.Op == RiteOp.CooldownOnEvent && e.Target != null && (e.Target.Id == abilityId || e.Target.Id == b));
    }
    /// <summary>All variant abilities (replace, recast, grant) this loadout makes castable.</summary>
    public IEnumerable<RiteEffect> Variants { get { return Rites.SelectMany(r => r.Effects).Where(e => e.Class == RiteClass.Variant); } }

    /// <summary>Trigger registrations whose rite belongs to ability <paramref name="abilityId"/> or hooks <paramref name="typeId"/>.</summary>
    public IEnumerable<RiteEffect> Triggers(int typeId) {
        foreach (var r in Rites) {
            bool rel = (r.Ability != null && r.Ability.Id == typeId) || r.Hooks.Any(h => h.Key.Id == typeId) || r.Targets.Any(x => x.Id == typeId);
            if (!rel) continue;
            foreach (var e in r.Effects) if (e.Class == RiteClass.Trigger) yield return e;
        }
    }
    public IEnumerable<RiteEffect> AllTriggers { get { return Rites.SelectMany(r => r.Effects).Where(e => e.Class == RiteClass.Trigger); } }

    /// <summary>
    /// Hook query for an object's own logic: the equipped rite named by the object's `Upgrade&lt;Name&gt;` constant, or null.
    /// Usage in a component: <c>var rite = loadout.Hook(type, "UpgradeArcaneShenanigans"); if (rite != null) bounces = rite.Int("Bounces");</c>
    /// </summary>
    public RetailType Hook(RetailType type, string hookConst) {
        int id = type.TypeId(hookConst); if (id == 0) return null;
        var r = Rites.FirstOrDefault(x => x.Type.Id == id); return r == null ? null : r.Type;
    }
    /// <summary>Every (hook constant, equipped rite) pair active on an object.</summary>
    public IEnumerable<KeyValuePair<string, RetailType>> ActiveHooks(RetailType type) {
        foreach (var c in type.Consts.Values) {
            if (!c.Name.StartsWith("Upgrade", StringComparison.Ordinal) || c.ValueType != "GameObjectTypeId") continue;
            int id = RetailValue.TypeId(c.Value); if (id == 0) continue;
            var r = Rites.FirstOrDefault(x => x.Type.Id == id);
            if (r != null) yield return new KeyValuePair<string, RetailType>(c.Name, r.Type);
        }
    }
}

/// <summary>
/// A retail type seen through a loadout. Float/Int return modified values for constants that applied (a)/(e) effects target;
/// everything else falls through to the retail type. Order: Set (last wins), then all Add, then product of (1+Factor).
/// For a state derived from a constant (projectile Range = C.Range - SpawnOffset.y) use <see cref="Derived"/>: the factor
/// multiplies the derived value (GrandConjuration: (10.5-0.5)*1.15 = 11.5, matches 35/35 replay spawns).
/// </summary>
public sealed class EffectiveType {
    public readonly RetailType Base;
    public readonly IReadOnlyList<RiteEffect> Modifiers;
    public readonly RiteEffect Trigger;
    internal EffectiveType(RetailType t, List<RiteEffect> mods, RiteEffect trigger) { Base = t; Modifiers = mods; Trigger = trigger; }

    public IEnumerable<RiteEffect> On(string name) { return Modifiers.Where(m => m.TargetConst == name); }
    public bool IsModified(string name) { return Modifiers.Any(m => m.TargetConst == name); }
    double Raw(string name, double def) {
        double v = Base.Float(name, def);
        foreach (var m in On(name)) if (m.Op == RiteOp.Set) v = m.Value;
        return v;
    }
    /// <summary>Base (or Set) value plus all additive modifiers (Add, Cooldown, Charges).</summary>
    public double Additive(string name, double def = 0) {
        double v = Raw(name, def);
        foreach (var m in On(name)) if (m.Op == RiteOp.Add || m.Op == RiteOp.Cooldown || m.Op == RiteOp.Charges) v += m.Value;
        return v;
    }
    /// <summary>Product of (1 + factor) over Factor modifiers (1 when none).</summary>
    public double Factor(string name) { double f = 1; foreach (var m in On(name)) if (m.Op == RiteOp.Factor) f *= 1 + m.Value; return f; }
    public double Float(string name, double def = 0) { return Additive(name, def) * Factor(name); }
    public float Single(string name, float def = 0) { return (float)Float(name, def); }
    public int Int(string name, int def = 0) { return (int)Math.Round(Float(name, def)); }
    /// <summary>Float32 evaluation in retail order (base, Set, Adds, offset, then factors), for wire comparisons: 0.7f-0.5f = 0.19999999 truncates to 0.19.</summary>
    public float SingleExact(string name, float offset = 0) {
        float v = (float)Base.Float(name, 0);
        foreach (var m in On(name)) if (m.Op == RiteOp.Set) v = (float)m.Value;
        foreach (var m in On(name)) if (m.Op == RiteOp.Add || m.Op == RiteOp.Cooldown || m.Op == RiteOp.Charges) v += (float)m.Value;
        v += offset;
        foreach (var m in On(name)) if (m.Op == RiteOp.Factor) v *= (float)(1 + m.Value);
        return v;
    }
    /// <summary>A state computed from constant <paramref name="name"/>: (Additive(name) + offset) * Factor(name).</summary>
    public double Derived(string name, double offset) { return (Additive(name) + offset) * Factor(name); }
    // pass-through for non-numeric constants
    public bool Bool(string name, bool def = false) { return Base.Bool(name, def); }
    public int TypeId(string name) { return Base.TypeId(name); }
    public RetailType TypeRef(string name) { return Base.TypeRef(name); }
    public override string ToString() { return Base.Name + (Modifiers.Count > 0 ? " [" + string.Join("; ", Modifiers.Select(m => m.ToString())) + "]" : ""); }
}
}
