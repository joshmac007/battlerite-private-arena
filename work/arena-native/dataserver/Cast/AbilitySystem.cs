// Data-driven Ability / cast pipeline component (gameplay version 410).
//
// Host-agnostic: the host feeds presses (slot or ability, tick, aim) and per-tick status flags; the component returns the
// Character cast fields per tick, release events (spawn CastObject on that tick), energy deltas, per-slot cooldown /
// charge / chain / recast state and the movement speed fraction. All timing comes from the retail Ability constants.
//
// Rule status tags used below (see specs/cast-pipeline.md and outputs/Data host - cast gate.json):
//   [verified]  measured on v410 replays, residual stated in the spec or the cast gate report
//   [gate]      chosen by the cast gate among competing models (evidence in the gate report)
//   [inferred]  best-supported model, not separable from alternatives with the data in hand
//   [unknown]   placeholder; no evidence
using System;
using System.Collections.Generic;
using System.Linq;

namespace DataHost.Cast {

/// <summary>Resolved retail constants for one Ability type (inheritance applied by RetailType).</summary>
public sealed class AbilityDef {
    public int TypeId; public string Name, Path;
    public double CastTime, PostCastTime, Cooldown, GlobalCooldown, AbilityResetTime, EnergyCost, InterruptCooldown, MissCooldown;
    public bool IgnoreGlobalCooldown, IgnorePostCasting, SubtractEnergy, IsUltimate, EXSharedCooldown, UpdateChargesWhileCast;
    public bool CanMoveWhileCasting, IgnoreInterrupted, CanInterruptOnMove, InterruptChanneling, InterruptLowerPrio, ChargeupAbility;
    public double MoveFraction, MoveIn, MoveOut, MoveDuration, ChargeupMinTime;
    public double? MoveFractionPost; public bool? CanMoveWhilePost;
    public int Priority, CastMode, MaxCharges;
    public int CastObject, AbilityNext, EXAbility;
    public double[] LevelBasedCooldown;
    // Cast object derived
    public int RecastAbility; public double RecastDuration; public bool ResetCooldownOnRecast; public bool IsChannel;
    /// <summary>Recast granted by the cast object itself (SpiritGuide, Javelin...), null when none. Rites add more through
    /// AbilitySystem.GrantRecast.</summary>
    public RecastSpec Recast;
    public double ChannelDuration, ChannelPostCast;
    /// <summary>[verified] Channel buff lifetime in ticks: round(30*Duration), one less when the buff destroys itself after its
    /// last Ticks event (DestroyAfterTicks): FireStormWildfire 44 (51/57, Duration 1.5), FireStorm 29 (2/2), DireThorns 20 (30/35),
    /// PrismaticStrike 9 (25/26), Retribution 4 (31/31), SnowCone 36 (2/2), SunriseTrance 36 (21/43). ChannelPostCast does not extend it.</summary>
    public int ChannelTicks;
    public int ChannelBuffType;

    /// <summary>ceil(30*CastTime) with float noise removed (0.3*30 must give 9, not 10).</summary>
    public int CastTicksRaw { get { return (int)Math.Ceiling(Math.Round(30 * CastTime, 6)); } }
    /// <summary>[verified R3] post-cast length P = max(1, ceil(30*PostCastTime)).</summary>
    public int PostTicks { get { return Math.Max(1, (int)Math.Ceiling(Math.Round(30 * PostCastTime, 6))); } }
    public double EffectiveEnergyCost { get { return IsUltimate && EnergyCost <= 0 ? 100 : EnergyCost; } }

    public static AbilityDef FromRetail(RetailType t) {
        var d = new AbilityDef {
            TypeId = t.Id, Name = t.Name, Path = t.Path,
            CastTime = t.Float("CastTime", 1), PostCastTime = t.Float("PostCastTime", 0.2), Cooldown = t.Float("Cooldown", 10),
            GlobalCooldown = t.Float("GlobalCooldown", 0.2), AbilityResetTime = t.Float("AbilityResetTime"), EnergyCost = t.Float("EnergyCost"),
            InterruptCooldown = t.Float("InterruptCooldown", 1), MissCooldown = t.Float("MissCooldown", -1),
            IgnoreGlobalCooldown = t.Bool("IgnoreGlobalCooldown"), IgnorePostCasting = t.Bool("IgnorePostCasting"),
            SubtractEnergy = t.Bool("SubtractEnergy", true), IsUltimate = t.Bool("IsUltimateAbility"), EXSharedCooldown = t.Bool("EXSharedCooldown", true),
            UpdateChargesWhileCast = t.Bool("UpdateChargesWhileCast"), CanMoveWhileCasting = t.Bool("CanMoveWhileCasting"),
            IgnoreInterrupted = t.Bool("IgnoreInterrupted"), CanInterruptOnMove = t.Bool("CanInterruptOnMove"),
            InterruptChanneling = t.Bool("InterruptChanneling"), InterruptLowerPrio = t.Bool("InterruptLowerPrio"),
            ChargeupAbility = t.Bool("ChargeupAbility"), ChargeupMinTime = t.Float("ChargeupMinTime"),
            MoveFraction = t.Float("MoveSpeedFractionCasting"), MoveIn = t.Float("MoveSpeedFractionInDuration", 0.2),
            MoveOut = t.Float("MoveSpeedFractionOutDuration", 0.2), MoveDuration = t.Float("MoveSpeedFractionDuration"),
            Priority = t.Int("Priority"), CastMode = t.Int("CastMode"), MaxCharges = t.Is("AbilityWithCharges") ? t.Int("MaxCharges") : 0,
            CastObject = t.TypeId("CastObject"), AbilityNext = t.TypeId("AbilityNext"), EXAbility = t.TypeId("EXAbility"),
        };
        if (t.HasConst("MoveSpeedFractionPostCasting")) d.MoveFractionPost = t.Float("MoveSpeedFractionPostCasting");
        if (t.HasConst("CanMoveWhilePostCasting")) d.CanMoveWhilePost = t.Bool("CanMoveWhilePostCasting");
        if (t.HasConst("LevelBasedCooldown")) d.LevelBasedCooldown = t.FloatList("LevelBasedCooldown");
        var co = t.TypeRef("CastObject");
        if (co != null) {
            d.Recast = RecastSpec.FromObject(co, d.TypeId);
            if (d.Recast != null) { d.RecastAbility = d.Recast.RecastAbility; d.RecastDuration = d.Recast.Duration; d.ResetCooldownOnRecast = d.Recast.ResetCooldownOnRecast; }
            d.IsChannel = co.Is("Channeling");
            if (d.IsChannel) {
                d.ChannelDuration = co.Float("Duration", 1); d.ChannelPostCast = co.Float("ChannelPostCast", 0); d.ChannelBuffType = co.Id;
                bool afterTicks = co.Is("Ticks") && co.Bool("DestroyAfterTicks");
                d.ChannelTicks = Math.Max(1, (int)Math.Round(30 * d.ChannelDuration, MidpointRounding.AwayFromZero) - (afterTicks ? 1 : 0));
            }
        }
        return d;
    }
    public override string ToString() { return Name + " (" + TypeId + ")"; }
}

public enum RecastTrigger { Release, Hit, TravelEnd, Counter, Removal }

/// <summary>A recast window (RecastBuff): opened by a release or a hit of SourceAbility, lets slot RecastSlotIndex cast RecastAbility
/// for Duration seconds. Evidence (v410, 109 RecastBuff entities; spec R11):
///   [verified] the RecastBuff entity spawns on the trigger tick: Lunatic/LunarStrike at release 66/66, SpiritGuide on removal
///              (v409+v410 census: 249/251 Hit/RangeEnd/Wall removals, 0/7 destroyed), Whiplash/EvilClutch on hit 17/17; fields
///              RecastSlotId (0-based slot), RecastAbility, Duration.
///   [verified] used: removed at the recast cast's post-cast end (LesserLunarStrike rm = release+6 = P 58/58, SpiritGuideRecast +9 = P
///              22/22, Whiplash +3 = P 15/15).
///   [verified] unused: removed on the first tick with age >= Duration + 0.25 s (world clock: excess 252..273 ms, 9/9) unless the owner
///              is casting then; a cast in progress delays the removal to its post-cast end (4/4).
///   [inferred] ResetCooldownOnRecast (RecastBuff default True): the source ability's cooldown restarts when the recast releases
///              (LunarStrike: recast->next LunarStrike >= 12.49 s with Cooldown 12, base->base >= 13.06 s); False (Whiplash) keeps the
///              original clock (recast->next EvilClutch 7.81 s with Cooldown 8).
///   [verified] trigger: Counter for Trance/DirectionalShield/DirectHitCounter buffs (TimeBenderBuff 63/63 on projectile negate,
///              Parry+Riposte on direct hit negate, WujuReform/Sunrise/Bulwark/Gust/ArcaneBarrier 0 on release); Removal for
///              anchor-projectile recasts whose buff carries TargetPosition (SpiritGuide, SoulTransfer); TravelEnd for TravelBuff/Dash;
///              Release for Throw or plain Buff; else Hit.</summary>
public sealed class RecastSpec {
    public int SourceAbility, RecastAbility, BuffType, RecastSlotIndex;   // RecastSlotIndex: 1-based slot (RecastSlotId + 1); 0 = source slot
    public double Duration = 3; public double MinDuration; public bool ResetCooldownOnRecast = true; public RecastTrigger Trigger;
    /// <summary>TravelEnd: seconds from the release to the window (granting TravelBuff PreWaitTime + Duration).</summary>
    public double Delay;
    /// <summary>When false, the recast slot opens without emitting a wire RecastBuff entity (Blossom HopAndSkipUpgrade: 0/87 wire
    /// RecastBuff spawns across v409+v410 replays; InstinctStealth/InstinctStealthCautious carry RecastSlotId directly).</summary>
    public bool WireBuff = true;
    /// <summary>Variable-duration or bounceable dash (ElusiveStrikeCharged): the host opens the window on actual dash end rather than
    /// a fixed Delay timer from release.</summary>
    public bool DynamicEnd;
    /// <summary>[verified v409] The cast object names the recast, but a battlerite with AbilityType = source and a RecastDuration constant enables
    /// it (Javelin -> SpearSlingerJavelinAbility via SpearSlingerUpgrade: 0 RecastBuff after 214 Javelin casts without the rite). Opened only
    /// through the rite's grant (FromRite).</summary>
    public bool RiteGated;
    /// <summary>Recastable cast objects (Jumong SteadyShotRecast, BlackArrowRecast, RainOfArrowsRecast; WeaponChargeThreshold 3). v409 (one Jumong,
    /// 514 Recastable releases): the RecastBuff spawns on the release tick (118/118 at +0) only when the weapon charge is >= the threshold.
    /// [inferred] charge = slot-1 (Hunting Arrow) champion hits: with >= 3 hits since the previous window 37/46 releases open one, with fewer
    /// 81/468; releases with < 3 hits within 3 s of an earlier window open one 36/53 times (3-7 s: 15/61), so an unused window keeps the charge.
    /// Model: the charge is spent when a Recastable recast releases. No synced state or buff carries the charge (live buffs checked).</summary>
    public int ChargeThreshold;
    public string Origin;
    /// <summary>[verified] removal after an unused window: age >= Duration + this (seconds, world clock).</summary>
    public const double ExpiryGrace = 0.25;

    /// <summary>[verified v409] Counter/shield buffs (Trance, DirectionalShield, DirectHitCounter) open on counter/negation, never at release;
    /// anchor projectiles whose RecastBuff carries TargetPosition (SpiritGuide, SoulTransfer) open on projectile removal (Hit/RangeEnd/Wall);
    /// TravelBuff grants open at the travel end, the first tick with age >= PreWaitTime + Duration (world clock):
    /// FrogLeap (0 + 0.55 s) RecastBuff at release + 17 (208/208), Displace (0.15 + 0.3 s) at release + 14 (211/211), JetPack/UTurnUpgrade
    /// at the travel removal. Throw / other Buff grants open at the release; projectiles and bespoke objects on the first hit.</summary>
    static RecastTrigger TriggerFor(RetailType grantingObject, RetailType buff = null) {
        if (grantingObject == null) return RecastTrigger.Hit;
        if (grantingObject.Is("Trance") || grantingObject.Is("DirectionalShield") || grantingObject.Is("DirectHitCounter")) return RecastTrigger.Counter;
        RetailState ts;
        if (grantingObject.Is("Projectile") && buff != null && buff.TryState("TargetPosition", out ts)) return RecastTrigger.Removal;
        if (IsTravel(grantingObject)) return RecastTrigger.TravelEnd;
        return grantingObject.Is("Throw") || grantingObject.Is("Buff") ? RecastTrigger.Release : RecastTrigger.Hit;
    }
    /// <summary>[inferred] Dashes as travels: v409 dash-sourced windows open at the dash removal (WrathOfTheTigerDash, ElusiveStrikeCharged end+0).</summary>
    static bool IsTravel(RetailType o) { return o != null && (o.Is("TravelBuff") || o.Is("Dash")); }
    static double DelayFor(RetailType grantingObject) {
        return IsTravel(grantingObject) ? grantingObject.Float("PreWaitTime", 0) + grantingObject.Float("Duration", 0) : 0;
    }
    static bool IsDynamicEnd(RetailType co) {
        return co != null && co.Is("Dash") && (co.HasConst("SpellTypeBounce") || (co.HasConst("MinDuration") && co.Float("MinDuration", 0) > 0));
    }
    /// <summary>Recast constants on a cast object or follow-up summon/buff (RecastAbility + RecastBuff, RecastDuration / RecastAbilityDuration / Duration,
    /// RecastSlotId / RecastAbilitySlot / RecastSlot, ResetCooldownOnRecast / RecastResetsCooldown).</summary>
    public static RecastSpec FromObject(RetailType co, int sourceAbility) {
        int ra = co.TypeId("RecastAbility"); if (ra == 0) return null;
        // [verified v409] AllowRecast False: the recast's own cast object (FrogLeapRecast, DisplaceRecast, WujuReformFlyRecast, DragonPalmRecast,
        // KineticEnergyTravel) inherits RecastAbility/RecastBuff from its base but never opens a window (match gate v409: 123 FrogLeapRecast and
        // 156 DisplaceRecast RecastBuff spawns had no replay counterpart)
        if (co.HasConst("AllowRecast") && !co.Bool("AllowRecast")) return null;
        if (sourceAbility == ra) return null;   // a recast never re-grants itself
        var buff = co.TypeRef("RecastBuff");
        var s = new RecastSpec { SourceAbility = sourceAbility, RecastAbility = ra, BuffType = buff != null ? buff.Id : 0, Origin = co.Name, Trigger = TriggerFor(co, buff), Delay = DelayFor(co), DynamicEnd = IsDynamicEnd(co) };
        if (co.Is("Recastable") && co.HasConst("WeaponChargeThreshold")) s.ChargeThreshold = co.Int("WeaponChargeThreshold");
        s.Duration = co.HasConst("RecastDuration") ? co.Float("RecastDuration")
            : co.HasConst("RecastAbilityDuration") ? co.Float("RecastAbilityDuration")
            : co.HasConst("RecastBuffDuration") ? co.Float("RecastBuffDuration")
            : co.Float("Duration", 3);
        int slot = co.HasConst("RecastSlotId") ? co.Int("RecastSlotId", -1)
            : co.HasConst("RecastAbilitySlot") ? co.Int("RecastAbilitySlot", -1)
            : co.Int("RecastSlot", -1);
        s.RecastSlotIndex = slot + 1;
        s.ResetCooldownOnRecast = co.HasConst("ResetCooldownOnRecast") ? co.Bool("ResetCooldownOnRecast")
            : co.HasConst("RecastResetsCooldown") ? co.Bool("RecastResetsCooldown")
            : (buff == null || ResetDefault(buff));
        return s;
    }
    static bool ResetDefault(RetailType buff) { RetailState st; return !buff.TryState("ResetCooldownOnRecast", out st) || RetailValue.Bool(st.Value); }
    /// <summary>True when another buff in the same champion folder carries the recast window directly (RecastSlotId + a reference to this rite),
    /// e.g. Blossom InstinctStealth / InstinctStealthCautious -> HopAndSkipUpgrade (0/87 wire RecastBuffs in replays).</summary>
    static bool CarriedByNonRecastBuff(RetailType rite, RetailCatalog cat) {
        var dir = rite.Path ?? ""; int sep = dir.IndexOf('\\');
        if (sep >= 0) { int sep2 = dir.IndexOf('\\', sep + 1); if (sep2 >= 0) dir = dir.Substring(0, sep2 + 1); }
        foreach (var t in cat.Types) {
            if (!t.Is("Buff") || t.Is("RecastBuff") || !t.HasConst("RecastSlotId")) continue;
            if (dir.Length > 0 && (t.Path == null || !t.Path.StartsWith(dir, StringComparison.Ordinal))) continue;
            foreach (var c in t.Consts.Values)
                if (c.ValueType == "GameObjectTypeId" && c.Owner.IsCharacterPath && t.TypeId(c.Name) == rite.Id) return true;
        }
        return false;
    }
    /// <summary>Recast granted by an equipped battlerite (LunaticUpgrade, WhiplashUpgrade, RiposteUpgrade...): a GameObjectTypeId constant that
    /// is a RecastBuff, an Ability constant other than AbilityType, a *Recast*Duration float and a *Recast*Slot* int. Null when the rite grants none.</summary>
    public static RecastSpec FromRite(RetailType rite, AbilityLibrary lib) {
        RetailType buff = null, ability = null; double dur = -1, minDur = 0; int slot = -1; bool? reset = null;
        foreach (var c in rite.Consts.Values) {
            if (!c.Owner.IsCharacterPath) continue;
            if (c.ValueType == "GameObjectTypeId" && c.Name != "AbilityType") {
                var r = rite.TypeRef(c.Name); if (r == null) continue;
                if (r.Is("RecastBuff") && buff == null) buff = r;
                else if (r.Is("Ability") && ability == null) ability = r;
            }
            else if (c.ValueType == "Float" && c.Name.EndsWith("Duration") && c.Name.Contains("Recast")) {
                if (c.Name.StartsWith("Min", StringComparison.Ordinal)) minDur = rite.Float(c.Name);
                else if (!c.Name.Contains("Short")) dur = rite.Float(c.Name);
            }
            else if (c.ValueType == "Int" && c.Name.Contains("Slot") && c.Name.Contains("Recast")) slot = rite.Int(c.Name);
            else if (c.ValueType == "Bool" && c.Name == "ResetCooldownOnRecast") reset = rite.Bool(c.Name);
        }
        int src = rite.TypeId("AbilityType");
        if (src == 0) return null;
        var srcDef = lib.Get(src);
        if (buff == null || ability == null) {
            // rite that enables the recast its source's cast object names (SpearSlingerUpgrade: RecastDuration 3 -> Javelin's SpearSlingerJavelinAbility)
            var g = srcDef != null ? srcDef.Recast : null;
            if (g == null || !g.RiteGated || !rite.HasConst("RecastDuration")) return null;
            return new RecastSpec { SourceAbility = src, RecastAbility = g.RecastAbility, BuffType = g.BuffType, Duration = rite.Float("RecastDuration", g.Duration), MinDuration = minDur, RecastSlotIndex = g.RecastSlotIndex,
                ResetCooldownOnRecast = reset ?? g.ResetCooldownOnRecast, Trigger = g.Trigger, Delay = g.Delay, DynamicEnd = g.DynamicEnd, Origin = rite.Name };
        }
        RetailType co = null; if (srcDef != null) lib.Catalog.TryGet(srcDef.CastObject, out co);
        return new RecastSpec { SourceAbility = src, RecastAbility = ability.Id, BuffType = buff.Id, Duration = dur > 0 ? dur : 3, MinDuration = minDur, RecastSlotIndex = slot + 1,
            ResetCooldownOnRecast = reset ?? ResetDefault(buff), Trigger = TriggerFor(co, buff), Delay = DelayFor(co), DynamicEnd = IsDynamicEnd(co),
            WireBuff = !CarriedByNonRecastBuff(rite, lib.Catalog), Origin = rite.Name };
    }
    public override string ToString() { return Origin + ": " + SourceAbility + " -> " + RecastAbility + " (" + Trigger + ", " + Duration + " s, slot " + RecastSlotIndex + ")"; }
}

/// <summary>Character component ChargedAbility/RageTicker (SolarEnergy on Astronomer, JusticeCharge on Paladin). Evidence (v410):
///   [verified] Character fields Rage (1 = charged), RageTickTimer (seconds since the charged release), RageTickTime (8).
///              Every press of slot ChargedAbilitySlot+1 while Rage=1 casts ChargedAbilityType: 104/104 CrescentStrikeCharged and 42/42
///              HammerOfJusticeCharged windups start with Rage=1, all 414 normal-link windups with Rage=0.
///   [verified] Rage drops on the charged release; RageTickTimer then counts world seconds x RageTickSpeed and Rage returns at
///              RageTickTime: 68/110 Astronomer and 41/42 Paladin recharges are exactly 8.0 s; Rage=1 at the fight start.
///   [verified] PrismaticStrike adds 4.0 s per champion hit (19/19 timer jumps on its GradualSlow+Knockback tick; bespoke, the host calls
///              AddChargedProgress). Predicting the variant from the fight start with these rules: 424/428 casts (99.1 %).</summary>
public sealed class ChargedAbilitySpec {
    public AbilityDef Ability; public int SlotIndex; public double TickTime = 8, TickSpeed = 1;
    public static ChargedAbilitySpec FromCharacter(RetailType ch, AbilityLibrary lib) {
        if (!ch.Is("ChargedAbility")) return null;
        var a = lib.Get(ch.TypeId("ChargedAbilityType")); if (a == null) return null;
        return new ChargedAbilitySpec { Ability = a, SlotIndex = ch.Int("ChargedAbilitySlot") + 1, TickTime = ch.Float("RageTickTime", 8), TickSpeed = ch.Float("RageTickSpeed", 1) };
    }
}

/// <summary>Character component CooldownBooster (SunlightCooldownBooster 0.8 s, HolyLightCooldownBooster 0.5 s, HealingPotionCooldownBooster 0.8 s).
/// [inferred] each hit of the owner's objects on a character (CategoryFilter 1, Radius 100) takes CooldownBoost seconds off every running
/// recharge of AbilityType. Replay fit (339 Sunlight/HolyLight/HealingPotion releases, hits = owner energy gains + own self-heals,
/// 170 ms latency slack): parallel per-charge timers with the boost 4 violations, without boost 24; one sequential timer 43 / 104.</summary>
public sealed class CooldownBoosterSpec {
    public int AbilityType; public double Boost;
    public static CooldownBoosterSpec FromCharacter(RetailType ch) {
        if (!ch.Is("CooldownBooster")) return null;
        int a = ch.TypeId("AbilityType"); if (a == 0) return null;
        return new CooldownBoosterSpec { AbilityType = a, Boost = ch.Float("CooldownBoost", 0) };
    }
}

/// <summary>Cache of AbilityDef per type id over one catalog.</summary>
public sealed class AbilityLibrary {
    public readonly RetailCatalog Catalog;
    readonly Dictionary<int, AbilityDef> cache = new Dictionary<int, AbilityDef>();
    public AbilityLibrary(RetailCatalog cat) { Catalog = cat; }
    public AbilityDef Get(int id) {
        AbilityDef d; if (cache.TryGetValue(id, out d)) return d;
        RetailType t; d = id != 0 && Catalog.TryGet(id, out t) && t.Is("Ability") ? AbilityDef.FromRetail(t) : null;
        if (d != null && d.Recast != null && RecastEnablingRites().Contains(d.TypeId)) d.Recast.RiteGated = true;
        cache[id] = d; return d;
    }
    HashSet<int> enablingRites;
    /// <summary>Abilities whose cast-object recast a battlerite enables: an Upgrade with AbilityType = the ability, a RecastDuration constant and no
    /// RecastBuff of its own (SpearSlingerUpgrade -> JavelinAbility).</summary>
    HashSet<int> RecastEnablingRites() {
        if (enablingRites != null) return enablingRites;
        enablingRites = new HashSet<int>();
        foreach (var r in Catalog.Types) {
            if (!r.Is("Upgrade") || !r.HasConst("RecastDuration")) continue;
            bool ownBuff = false;
            foreach (var c in r.Consts.Values) if (c.ValueType == "GameObjectTypeId" && c.Name != "AbilityType") { var x = r.TypeRef(c.Name); if (x != null && x.Is("RecastBuff")) { ownBuff = true; break; } }
            int a = r.TypeId("AbilityType"); if (!ownBuff && a != 0) enablingRites.Add(a);
        }
        return enablingRites;
    }
}

/// <summary>Model switches for the rules the data does not pin down. Defaults = best-supported choice from the cast gate.</summary>
public sealed class CastModel {
    public enum Anchor { CastStart, Release, PostEnd }
    /// <summary>[gate] Latency compensation in ticks for this player. 2 reproduces the modal windup ceil(30*CT)-2; a host
    /// derives it from the player's round trip (the v410 owners split into 2-tick and 1-tick groups).</summary>
    public int LatencyCompTicks = 2;
    /// <summary>[gate] Compensation can not reach back before the previous cast ended: c = min(L, max(0, g + L - 2)) where g =
    /// idle ticks (IsCasting false) up to the virtual start. Off = always L.</summary>
    public bool CapCompensationByIdle = true;
    /// <summary>[gate] When the cooldown clock starts and how many ticks of slack it has (ready = anchor + ceil(30*CD) - slack).</summary>
    /// PostEnd = release + P (cooldown includes the post-cast, cf. the server-only state CooldownExcludingPostCast); slack 5 ticks =
    /// ceil(30*MaxLatencyCompensation 0.15 s): presses are accepted up to the latency window early.
    public Anchor CooldownAnchor = Anchor.PostEnd; public int CooldownSlackTicks = 5;
    /// <summary>[verified] With CooldownAnchor PostEnd: ready = release + ceil(30*(PostCastTime + Cooldown)) + CooldownReadyOffsetTicks, no slack
    /// (the post-cast is summed before rounding). Replay census of consecutive casts on one cooldown clock, next IsCasting rise minus that
    /// tick: v410 SoulBolt 197 at 0 / 0 below (recording seat), RootClaw chain (P 0.25, CD 0.15: 12 ticks, not ceil(7.5)+ceil(4.5) = 13)
    /// 34 at 0 / 0 below, TrickShot 230 at 0 (5 at -1 with a 2-tick post-cast), Fireball 162 at 0, Splinter 119 at 0, ToxicBolt 39 at 0;
    /// v409 SoulBolt 1111 at 0, Moth 1196, Fireball 288, HuntingArrow 134, ShockBlast 127 (MatchGate --cd-census). The recording seat's
    /// held SoulBolt presses that arrive 1-3 ticks early start exactly on that tick (v410: 87 at +1, 42 at +2, 3 at +3), which the
    /// old PostEnd + ceil(30*CD) - 5 started on the press tick. False = the old rule.</summary>
    public bool CooldownSumsPostCast = true; public int CooldownReadyOffsetTicks = 0;
    /// <summary>[verified] Presses at most this many ticks before the cooldown is ready are kept and start on the ready tick (0 = reject).</summary>
    public int BufferCooldownTicks = 5;
    /// <summary>[gate] GCD clock: first legal press tick = anchor + round(30*GlobalCooldown) + GcdOffsetTicks (null = GCD disabled,
    /// post-cast only). Release + 6 + 1 is the tightest offset with zero seeded violations (+2: 4, +3: 40; post end: 114); after a P=3 cast
    /// with GCD 0.2 a different ability never starts before release+8 although post-cast alone would allow release+4.</summary>
    public Anchor? GcdAnchor = Anchor.Release; public int GcdOffsetTicks = 1;
    /// <summary>[gate] Chain link expires AbilityResetTime after this anchor (of the link just cast).</summary>
    public Anchor ChainAnchor = Anchor.Release;
    /// <summary>[inferred] Casting a different slot resets this slot's chain.</summary>
    public bool ChainResetOnOtherSlot = false;
    /// <summary>[inferred] Charges: false = each spent charge returns Cooldown after its own spend (parallel timers, CooldownBooster hits
    /// shorten every running timer); true = one shared recharge timer. Replay fit with the booster: parallel 4 violations, sequential 43
    /// (of 339 Sunlight/HolyLight/HealingPotion releases; CooldownBoosterSpec).</summary>
    public bool ChargesSequential = false;
    /// <summary>[gate] Recharge period as a fraction of Cooldown (battlerites / unknown modifiers).</summary>
    public double ChargePeriodScale = 1.0;
    /// <summary>[inferred] Stop within 3 ticks when !CanMoveWhileCasting (fraction ramps 1 -> 0 over this many ticks).</summary>
    public int StopTicks = 3;
    /// <summary>[verified oracle-findings §4 #fe.#9d] CanMoveWhileCasting abilities keep slowing the hero for In + Duration + Out after
    /// the cast command, after the cast itself has ended (SoulBolt: CastTime 0.3 + post 0.2 but In 0.1 + Duration 0.6 + Out 0.1; v410
    /// 261124-053721 r4 +212..+241: the recording Psychopomp walks at 2.2-2.4 m/s = 3.75 x ~0.6 with IsCasting false between held
    /// SoulBolts, client sample fraction 0.6). The factor is the minimum over RecentlyCastAbilities. Off = the cast-bound ramp only.</summary>
    public bool MoveFractionOutlivesCast = true;
    /// <summary>Extra channel ticks beyond AbilityDef.ChannelTicks. 0: the "+8 over Duration+ChannelPostCast" of the old spec was
    /// FireStormWildfireChannel (Duration 1.5 s = 44 ticks), not FireStormChannel (1.0 s = 29 ticks).</summary>
    public int ChannelOverrunTicks = 0;
    /// <summary>[inferred] No cast starts while a channel buff lives (FireStormWildfire: 0 of 56 channels show IsCasting during ticks 6..41;
    /// PrismaticStrike: 15-19 of 25 next casts start 1-3 ticks after the channel ends), except abilities with InterruptChanneling,
    /// which end it. Presses are buffered like post-cast presses.</summary>
    public bool ChannelBlocksCasts = true;
    /// <summary>[inferred] Apply the character's CooldownBooster on NotifyHit.</summary>
    public bool ApplyCooldownBooster = true;
    /// <summary>[inferred] Interrupt windups on these status flags (IgnoreInterrupted abilities are immune).</summary>
    public bool InterruptOnStun = true, InterruptOnSilence = true, InterruptOnControl = false, InterruptOnImpaired = false;
    /// <summary>[gate] Interrupt only when the flag rises during the windup (it was clear on the previous tick).</summary>
    public bool InterruptOnRisingEdge = true;
    /// <summary>[gate] A press of an ability with InterruptLowerPrio and higher Priority cancels the current windup and starts.</summary>
    public bool LowerPriorityCancel = true;
    /// <summary>[gate] Present CastingAbilityCastTime from world milliseconds (CT*elapsedMs/(T*33.33), truncated to 0.01)
    /// when the host passes StatusFlags.WorldMs; else CT*k/T rounded.</summary>
    public bool ClockFromWorldMs = true;
    /// <summary>[unknown] Apply InterruptCooldown to the interrupted slot (data never shows it).</summary>
    public bool ApplyInterruptCooldown = false;
    /// <summary>[inferred R4] Presses that arrive while illegal (post-cast, GCD) are kept and start at the first legal tick.</summary>
    public int BufferTicks = 6;
    /// <summary>[inferred RecastSpec.ChargeThreshold] Recastable cast objects open their window at the release only with weapon charge >= threshold
    /// (slot-1 hits since the last released Recastable recast). Off: the old Hit trigger. On since the Recastable cast objects spawn their inner
    /// CastObject (MatchSim.Spawn): MatchGate v409 Jumong RecastBuff replay matched 383 -> 431, extra 408 -> 325 (sim matched 368 -> 400).</summary>
    public bool WeaponChargeGate = true;
}

public struct StatusFlags {
    public bool Stunned, Silenced, MovementImpaired, MovementControlled, Dead, Moving;
    /// <summary>Character energy at the start of this tick (host owned). NaN = do not gate on energy.</summary>
    public double Energy;
    /// <summary>World clock of this snapshot in ms (the retail world clock steps 33-35 ms per tick); -1 = unknown.</summary>
    public long WorldMs;
    public static StatusFlags Free(double energy = double.NaN) { return new StatusFlags { Energy = energy, WorldMs = -1 }; }
}

/// <summary>Character network fields driven by the cast pipeline (one snapshot).</summary>
public struct CastFields {
    public bool IsCasting, IsPostCasting, CastingAbilityIsCasting, CastingAbilityIsPostCasting;
    public int CastingAbilityIndex;       // slot index (1-based; 0 none)
    public int CastingAbilityType;        // Ability type id (host maps to wire index); 0 none
    public float CastingAbilityCastTime, CastingAbilityPostCastTime;
    public int AbilityCastCount;
    /// <summary>A channel buff of the last release is alive. Not a wire field: [verified] IsCasting is NOT held through channels
    /// (IsCasting/IsPostCasting/IsMovementImpaired clear at release + P in 54/56 FireStormWildfire, 2/2 FireStorm, 2/2 SnowCone channels).</summary>
    public bool IsChanneling;
    /// <summary>Character wire fields of the ChargedAbility component (Rage 1 = next slot press casts the charged variant; RageTickTimer
    /// = seconds since the charged release, 0 while charged). Only meaningful when AbilitySystem.Charged is set.</summary>
    public bool Rage; public float RageTickTimer;
}

/// <summary>ChannelStarted: channel buff (BuffType, Duration) lives from this release for AbilityDef.ChannelTicks.
/// RecastBuffSpawned: spawn a RecastBuff entity (BuffType) on the owner this tick with RecastSlotId = Slot-1, RecastAbility, Duration,
/// AbilityType = Ability (the source). RecastBuffRemoved: remove it (Reason used / expired / replaced / interrupted / dead).
/// ChargedReady / ChargedConsumed: Rage 0->1 / 1->0.</summary>
public enum CastEventKind { Started, Released, PostEnded, Interrupted, Rejected, Buffered, ChannelEnded, ChannelStarted, RecastBuffSpawned, RecastBuffRemoved, ChargedReady, ChargedConsumed }

public struct CastEvent {
    public CastEventKind Kind; public int Tick, Slot; public AbilityDef Ability; public int CastObject;
    public float AimX, AimY; public double EnergyDelta; public string Reason;
    /// <summary>RecastBuff*/ChannelStarted: buff type id and duration (s); RecastBuffSpawned: recast ability id.</summary>
    public int BuffType, RecastAbility; public double Duration;
    public override string ToString() { return Tick + " " + Kind + " " + (Ability == null ? "-" : Ability.Name) + (Reason != null ? " (" + Reason + ")" : ""); }
}

public sealed class AbilitySlot {
    public int Index; public string Name;
    public AbilityDef Base, EX;
    /// <summary>Link to cast on the next press (chains), and when it falls back to Base.</summary>
    public AbilityDef NextLink; public int ChainExpireTick = int.MinValue;
    public int CooldownReadyTick = int.MinValue;          // shared cooldown of the slot (base, links, shared EX)
    public Dictionary<int, int> OwnCooldownReady = new Dictionary<int, int>();  // EX variants with EXSharedCooldown False
    public int Charges, MaxCharges; public List<int> ChargeReadyTicks = new List<int>(); public int ChargeTimerTick = int.MinValue;
    public AbilityDef Recast; public int RecastExpireTick = int.MinValue;
    public AbilityDef Replacement;   // battlerite upgrade / empowered variant set by host
    public readonly HashSet<int> Family = new HashSet<int>();
    /// <summary>Abilities sharing the slot cooldown: base, its AbilityNext chain and the EX variant's chain. Family members reached
    /// only through cast objects (buff-granted follow-ups such as SmiteProjectile, battlerite variants) keep their own cooldown.</summary>
    public readonly HashSet<int> CooldownGroup = new HashSet<int>();
    public override string ToString() { return "slot" + Index + " " + Name; }
}

/// <summary>Per-character cast pipeline.</summary>
public sealed class AbilitySystem {
    public readonly AbilityLibrary Lib; public readonly CastModel Model;
    public readonly List<AbilitySlot> Slots = new List<AbilitySlot>();
    public readonly List<CastEvent> Events = new List<CastEvent>();
    public CastFields Fields;
    public double MovementFraction = 1;

    // current cast
    AbilityDef cur; AbilitySlot curSlot; int vStart, releaseTick, postEndTick, windupT; float aimX, aimY; bool channel; int channelEnd;
    int lastCastEndTick = int.MinValue / 2;      // first tick with IsCasting false after the previous cast
    int gcdReadyTick = int.MinValue;
    int castCount;
    struct Pending { public AbilitySlot Slot; public AbilityDef Force; public int Tick; public float X, Y; public bool Ex; public bool Seeded; }
    readonly List<Pending> pending = new List<Pending>();
    double moveStartFrac = 1; int moveRampStart;
    StatusFlags prevFlags; long worldMs = -1, startMs = -1, prevStartMs = -1, lastStepMs = -1;

    // ChargedAbility component (SolarEnergy / JusticeCharge)
    public ChargedAbilitySpec Charged;
    bool chargedReady = true; double chargedProgress;
    // CooldownBooster component
    public CooldownBoosterSpec Booster;
    // recasts: rite grants, hit/removal-triggered grants waiting for a hit/removal, live RecastBuff windows
    public readonly List<RecastSpec> RecastGrants = new List<RecastSpec>();
    readonly Dictionary<int, KeyValuePair<RecastSpec, AbilitySlot>> pendingHitRecast = new Dictionary<int, KeyValuePair<RecastSpec, AbilitySlot>>();
    readonly Dictionary<int, KeyValuePair<RecastSpec, AbilitySlot>> pendingRemovalRecast = new Dictionary<int, KeyValuePair<RecastSpec, AbilitySlot>>();
    sealed class RecastWindow { public RecastSpec Spec; public AbilitySlot Slot; public AbilityDef Source, Recast; public int OpenTick, SourceKey; public long OpenMs; public double Duration; public bool Used; }
    readonly List<RecastWindow> windows = new List<RecastWindow>();
    sealed class PendingTravel { public RecastSpec Spec; public AbilitySlot Slot; public int Tick; public long Ms; }
    readonly List<PendingTravel> pendingTravel = new List<PendingTravel>();
    /// <summary>[verified RecastSpec.TriggerFor] TravelEnd grants: open on the first tick with age >= Delay (world clock; ticks when unknown).</summary>
    void OpenTravelWindows(int tick) {
        for (int i = 0; i < pendingTravel.Count; i++) {
            var p = pendingTravel[i];
            bool due = worldMs >= 0 && p.Ms >= 0 ? (worldMs - p.Ms) >= p.Spec.Delay * 1000 - 0.5 : tick - p.Tick >= (int)Math.Ceiling(Math.Round(30 * p.Spec.Delay, 6));
            if (!due) continue;
            pendingTravel.RemoveAt(i--); OpenRecast(p.Spec, p.Slot, tick);
        }
    }
    RecastWindow curWindow;   // window consumed by the current cast

    public AbilitySystem(AbilityLibrary lib, CastModel model = null) { Lib = lib; Model = model ?? new CastModel(); }

    /// <summary>Slots Ability1..Ability8 of a character type, with EX variants, chain links and recasts in each family.</summary>
    public static AbilitySystem ForCharacter(AbilityLibrary lib, int characterTypeId, CastModel model = null) {
        var sys = new AbilitySystem(lib, model);
        RetailType ch; if (!lib.Catalog.TryGet(characterTypeId, out ch)) throw new ArgumentException("unknown character " + characterTypeId);
        for (int i = 1; i <= 8; i++) {
            var def = lib.Get(ch.TypeId("Ability" + i)); if (def == null) continue;
            var slot = sys.AddSlot(i, def);
            var exId = ch.TypeId("Ability" + i + "EX"); if (exId != 0 && lib.Get(exId) != null) slot.EX = lib.Get(exId);
        }
        sys.Charged = ChargedAbilitySpec.FromCharacter(ch, lib);
        if (sys.Charged != null) { var cs = sys.Slot(sys.Charged.SlotIndex); if (cs != null) cs.Family.Add(sys.Charged.Ability.TypeId); }
        sys.Booster = CooldownBoosterSpec.FromCharacter(ch);
        return sys;
    }

    /// <summary>Add a recast granted by an equipped battlerite (RecastSpec.FromRite). The recast ability joins the target slot's family.</summary>
    public void GrantRecast(RecastSpec spec) {
        if (spec == null || Lib.Get(spec.RecastAbility) == null) return;
        RecastGrants.Add(spec);
        var slot = (spec.RecastSlotIndex > 0 ? Slot(spec.RecastSlotIndex) : null) ?? ResolveSlot(spec.SourceAbility);
        if (slot != null) slot.Family.Add(spec.RecastAbility);
        // a rite whose recast ability is its plain 'Ability' constant (DispatchUpgrade -> MagneticOrbBounceAbility) is read by the loadout as a
        // slot replacement; the recast only opens after the source cast (v409: 9 Magnetic Orb releases, each followed by its Dispatch bounce)
        foreach (var s in Slots) if (s.Replacement != null && s.Replacement.TypeId == spec.RecastAbility) s.Replacement = null;
    }

    // ---- weapon charge (Recastable cast objects, RecastSpec.ChargeThreshold)
    int weaponCharge; bool? hasWeaponCharge;
    /// <summary>[inferred RecastSpec.ChargeThreshold] Slot-1 hits since the last released Recastable recast.</summary>
    public int WeaponCharge { get { return weaponCharge; } }
    /// <summary>Host / drill: seed the weapon charge (e.g. 3 = charged).</summary>
    public void SetWeaponCharge(int charge) { weaponCharge = Math.Max(0, charge); }
    bool HasWeaponCharge { get {
        if (hasWeaponCharge == null) hasWeaponCharge = Slots.Any(s => s.Family.Any(id => { var d = Lib.Get(id); return d != null && d.Recast != null && d.Recast.ChargeThreshold > 0; }));
        return hasWeaponCharge.Value; } }

    // ---- ChargedAbility API
    /// <summary>Rage: the next press of the charged slot casts the charged variant.</summary>
    public bool ChargedReady { get { return chargedReady; } }
    /// <summary>RageTickTimer wire value (seconds of recharge progress; 0 while charged).</summary>
    public double ChargedProgress { get { return chargedReady ? 0 : chargedProgress; } }
    /// <summary>Host: set the charge (true at the fight start, observed on every round).</summary>
    public void SetChargedReady(int tick, bool ready) {
        if (Charged == null || ready == chargedReady) return;
        chargedReady = ready; chargedProgress = 0;
        Log(ready ? CastEventKind.ChargedReady : CastEventKind.ChargedConsumed, tick, Slot(Charged.SlotIndex), Charged.Ability, "host");
    }
    /// <summary>Host: bespoke progress (PrismaticStrike: +RageTickTime/2 = 4 s per champion hit).</summary>
    public void AddChargedProgress(int tick, double seconds) {
        if (Charged == null || chargedReady) return;
        chargedProgress += seconds;
        if (chargedProgress >= Charged.TickTime - 1e-6) { chargedReady = true; chargedProgress = 0; Log(CastEventKind.ChargedReady, tick, Slot(Charged.SlotIndex), Charged.Ability, "progress"); }
    }

    /// <summary>Host: a cast object released by this character with AbilityType abilityId hit characterHits characters this tick (damage,
    /// heal or self-heal). Opens hit-triggered recast windows (SpiritGuide, Whiplash) and applies the CooldownBooster.</summary>
    public void NotifyHit(int abilityId, int tick, int characterHits = 1) {
        if (characterHits > 0 && abilityId != 0 && HasWeaponCharge) { var s1 = Slot(1); if (s1 != null && s1.Family.Contains(abilityId)) weaponCharge += characterHits; }
        KeyValuePair<RecastSpec, AbilitySlot> g;
        if (abilityId != 0 && pendingHitRecast.TryGetValue(abilityId, out g)) { pendingHitRecast.Remove(abilityId); OpenRecast(g.Key, g.Value, tick); }
        if (characterHits > 0) ApplyBoost(tick, characterHits);
    }

    /// <summary>[inferred CooldownBoosterSpec] take hits*CooldownBoost off every running recharge of the booster's ability.</summary>
    public void ApplyBoost(int tick, int hits) {
        if (Booster == null || !Model.ApplyCooldownBooster || Booster.Boost <= 0) return;
        var s = ResolveSlot(Booster.AbilityType); if (s == null) return;
        int dt = (int)Math.Round(30 * Booster.Boost * hits);
        if (s.MaxCharges > 0) {
            if (Model.ChargesSequential) { if (s.ChargeTimerTick != int.MinValue) s.ChargeTimerTick -= dt; }
            else for (int i = 0; i < s.ChargeReadyTicks.Count; i++) s.ChargeReadyTicks[i] -= dt;
            RefreshCharges(s, tick);
        }
        else if (s.CooldownReadyTick > tick) s.CooldownReadyTick = Math.Max(tick, s.CooldownReadyTick - dt);
    }

    /// <summary>Host: an anchor-projectile cast object (SpiritGuide, SoulTransfer) left the world (Hit, RangeEnd, Wall, Negated).
    /// Opens removal-triggered recast windows.</summary>
    public void NotifyRemoval(int abilityId, int tick, long openMs = -1) {
        KeyValuePair<RecastSpec, AbilitySlot> g;
        if (abilityId != 0 && pendingRemovalRecast.TryGetValue(abilityId, out g)) { pendingRemovalRecast.Remove(abilityId); OpenRecast(g.Key, g.Value, tick, null, 0, openMs); }
    }

    /// <summary>Host: open a recast window directly (spawned follow-up/summon/buff recast like Queen/InfestingBuff, counter/shield negate
    /// like TimeBenderBuff/Parry+Riposte, or dynamic dash end like ElusiveStrike+QuickStrike).</summary>
    public void OpenRecastWindow(RecastSpec spec, int tick, double? durationOverride = null, int sourceKey = 0, long openMs = -1) {
        if (spec == null) return;
        OpenRecast(spec, ResolveSlot(spec.SourceAbility), tick, durationOverride, sourceKey, openMs);
    }

    /// <summary>Host: close any live unused recast window tied to sourceKey (e.g. Queen died/expired, InfestingBuff ended).</summary>
    public void CloseRecastByKey(int sourceKey, int tick, string reason) {
        if (sourceKey == 0) return;
        foreach (var w in windows.Where(x => x.SourceKey == sourceKey && !x.Used).ToList()) CloseWindow(w, tick, reason);
    }

    /// <summary>Recast specs fired by a release of d: the cast object's own plus battlerite grants for d (including ability subtypes
    /// such as ElusiveStrikeChargedExtendedAbility inheriting ElusiveStrikeChargedAbility).</summary>
    public IEnumerable<RecastSpec> RecastSpecsFor(AbilityDef d) {
        if (d.Recast != null && !d.Recast.RiteGated && Lib.Get(d.Recast.RecastAbility) != null) yield return d.Recast;
        RetailType dt = null;
        foreach (var g in RecastGrants) {
            if (g.SourceAbility == d.TypeId) { yield return g; continue; }
            if (g.RecastAbility == d.TypeId) continue;
            if (dt == null) Lib.Catalog.TryGet(d.TypeId, out dt);
            if (dt != null && dt.Is(g.SourceAbility)) yield return g;
        }
    }

    void OpenRecast(RecastSpec spec, AbilitySlot source, int tick, double? durationOverride = null, int sourceKey = 0, long openMs = -1) {
        var rd = Lib.Get(spec.RecastAbility); if (rd == null) return;
        var slot = (spec.RecastSlotIndex > 0 ? Slot(spec.RecastSlotIndex) : null) ?? source; if (slot == null) return;
        slot.Family.Add(rd.TypeId);
        foreach (var old in windows.Where(w => w.Slot == slot && !w.Used).ToList()) CloseWindow(old, tick, "replaced");
        double dur = durationOverride ?? spec.Duration;
        var win = new RecastWindow { Spec = spec, Slot = slot, Source = Lib.Get(spec.SourceAbility), Recast = rd, OpenTick = tick, OpenMs = openMs >= 0 ? openMs : worldMs, Duration = dur, SourceKey = sourceKey };
        windows.Add(win);
        slot.Recast = rd; slot.RecastExpireTick = tick + (int)Math.Ceiling(Math.Round(30 * dur, 6)) - 1;
        if (spec.WireBuff)
            Events.Add(new CastEvent { Kind = CastEventKind.RecastBuffSpawned, Tick = tick, Slot = slot.Index, Ability = win.Source, BuffType = spec.BuffType, RecastAbility = rd.TypeId, Duration = dur, Reason = spec.Origin });
    }

    void CloseWindow(RecastWindow w, int tick, string reason) {
        if (!windows.Remove(w)) return;
        if (w.Slot.Recast == w.Recast && !w.Used) { w.Slot.Recast = null; w.Slot.RecastExpireTick = int.MinValue; }
        if (curWindow == w) curWindow = null;
        if (w.Spec.WireBuff)
            Events.Add(new CastEvent { Kind = CastEventKind.RecastBuffRemoved, Tick = tick, Slot = w.Slot.Index, Ability = w.Source, BuffType = w.Spec.BuffType, RecastAbility = w.Recast.TypeId, Duration = w.Duration, Reason = reason });
    }

    /// <summary>[verified RecastSpec] unused windows: removed on the first tick with age >= Duration + 0.25 s while not casting.</summary>
    void ExpireWindows(int tick) {
        foreach (var w in windows.ToList()) {
            if (w.Used) continue;
            double limit = w.Duration + RecastSpec.ExpiryGrace;
            bool expired = worldMs >= 0 && w.OpenMs >= 0 ? (worldMs - w.OpenMs) >= limit * 1000 - 0.5 : tick - w.OpenTick >= (int)Math.Ceiling(Math.Round(30 * limit, 6));
            if (expired && cur == null) CloseWindow(w, tick, "expired");
        }
    }

    /// <summary>Live RecastBuff windows (slot index, recast ability id, open tick).</summary>
    public IEnumerable<KeyValuePair<int, int>> OpenRecasts { get { return windows.Select(w => new KeyValuePair<int, int>(w.Slot.Index, w.Recast.TypeId)); } }

    public AbilitySlot AddSlot(int index, AbilityDef def) {
        var s = new AbilitySlot { Index = index, Name = def.Name, Base = def, EX = Lib.Get(def.EXAbility) };
        if (def.MaxCharges > 0) { s.MaxCharges = s.Charges = def.MaxCharges; }
        var q = new Queue<int>(); q.Enqueue(def.TypeId);
        while (q.Count > 0) {
            var d = Lib.Get(q.Dequeue()); if (d == null || !s.Family.Add(d.TypeId)) continue;
            q.Enqueue(d.AbilityNext); q.Enqueue(d.EXAbility); q.Enqueue(d.RecastAbility);
        }
        foreach (var root in new[] { def, s.EX }) for (var d = root; d != null && s.CooldownGroup.Add(d.TypeId); d = Lib.Get(d.AbilityNext)) { }
        Slots.Add(s); return s;
    }

    /// <summary>Slot that owns an ability: family member, else subtype of a member, else same retail folder.</summary>
    public AbilitySlot ResolveSlot(int abilityId) {
        foreach (var s in Slots) if (s.Family.Contains(abilityId)) return s;
        RetailType t; if (!Lib.Catalog.TryGet(abilityId, out t)) return null;
        foreach (var s in Slots) foreach (var m in s.Family) if (m != abilityId && t.Is(m)) return s;
        foreach (var s in Slots) foreach (var m in s.Family) {
            var md = Lib.Get(m); if (md == null) continue;
            var dir = md.Path.Substring(0, Math.Max(0, md.Path.LastIndexOf('\\')));
            if (dir.Length > 0 && t.Path.StartsWith(md.Path + "\\", StringComparison.Ordinal)) return s;
            if (dir.Length > 0 && t.Path.StartsWith(dir + "\\", StringComparison.Ordinal) && dir.Count(c => c == '\\') >= 2) return s;
        }
        return null;
    }

    public AbilitySlot Slot(int index) { return Slots.FirstOrDefault(s => s.Index == index); }

    /// <summary>The ability a press of this slot would cast at tick (recast > replacement/chain link > base; EX on request).</summary>
    public AbilityDef Resolve(AbilitySlot s, int tick, bool ex) {
        if (s.Recast != null && tick <= s.RecastExpireTick) return s.Recast;
        if (ex && s.EX != null) return s.EX;
        if (Charged != null && chargedReady && s.Index == Charged.SlotIndex) return Charged.Ability;   // [verified ChargedAbilitySpec]
        if (s.NextLink != null && tick <= s.ChainExpireTick) return s.NextLink;
        return s.Replacement ?? s.Base;
    }

    /// <summary>Queue a press; it is evaluated in Step(tick). forceAbility overrides slot resolution (host knows better,
    /// e.g. a battlerite variant). seeded = replay mode: start even when a gate rule would reject (rejection still logged).</summary>
    public void Press(int slotIndex, int tick, float aimX = 0, float aimY = 0, bool ex = false, int forceAbility = 0, bool seeded = false) {
        var s = Slot(slotIndex);
        var f = forceAbility != 0 ? Lib.Get(forceAbility) : null;
        if (s == null && f != null) s = ResolveSlot(f.TypeId) ?? AddSlot(100 + Slots.Count, f);
        if (s == null) { Log(CastEventKind.Rejected, tick, null, null, "no slot " + slotIndex); return; }
        pending.Add(new Pending { Slot = s, Force = f, Tick = tick, X = aimX, Y = aimY, Ex = ex, Seeded = seeded });
    }

    /// <summary>Host-driven interrupt (counter, knockback, death...).</summary>
    public void Interrupt(int tick, string reason) {
        if (cur != null && tick < releaseTick) DoInterrupt(tick, reason); else if (channel) EndChannel(tick, reason);
        if (reason == "dead") { foreach (var w in windows.ToList()) CloseWindow(w, tick, "dead"); pendingHitRecast.Clear(); pendingRemovalRecast.Clear(); pendingTravel.Clear(); }
    }

    /// <summary>Idle ticks (IsCasting false) up to and including tick s.</summary>
    public int IdleTicksAt(int s) { return cur != null && s < postEndTick ? 0 : s - lastCastEndTick + 1; }

    /// <summary>[verified R2 + gate] windup ticks from the virtual start: ceil(30*CT) - c, c = latency compensation capped by idle time.</summary>
    public int WindupTicks(AbilityDef d, int virtualStart, bool cancelsPost) {
        int L = Model.LatencyCompTicks, c = L;
        if (Model.CapCompensationByIdle && !cancelsPost) { int g = virtualStart - lastCastEndTick + 1; c = Math.Min(L, Math.Max(0, g + L - 2)); }
        return Math.Max(1, d.CastTicksRaw - c);
    }

    /// <summary>Reason a cast of d from slot s can not start at tick a, or null. Ignores post-cast (handled by caller).</summary>
    public string Blocker(AbilitySlot s, AbilityDef d, int a, StatusFlags f) {
        if (f.Dead) return "dead";
        if (f.Stunned) return "stunned";
        // [verified] IgnoreInterrupted abilities start while IsInterrupted (v409+v410 replays: UnburrowAlternateAbility 309/310 starts and
        // QueenCommandAbility 13/270 with IsInterrupted set the snapshot before). Own travel (IsInterrupted from TravelOptions) still blocks
        // everything else, recasts included: FrogLeapRecast 0/202, DisplaceRecast 0/238, JetPackUTurn 0/66, LastMinute 0/48,
        // InstinctRecast 0/52, DragonPalmRecast 0/41, QuickStrike 0/77 starts while the previous travel was running (earliest 1 tick after it ends).
        if (f.Silenced && !d.IgnoreInterrupted) return "silenced";
        bool isRecast = s.Recast == d && a <= s.RecastExpireTick;
        if (!isRecast) {
            if (s.MaxCharges > 0 && d == (s.Replacement ?? s.Base)) { RefreshCharges(s, a); if (s.Charges <= 0) return "charges"; }
            else if (a < CooldownReady(s, d)) return "cooldown";
        }
        if (Model.GcdAnchor != null && !d.IgnoreGlobalCooldown && a < gcdReadyTick) return "gcd";
        double cost = d.EffectiveEnergyCost;
        if (cost > 0 && !double.IsNaN(f.Energy) && f.Energy + 1e-6 < cost) return "energy";
        return null;
    }

    /// <summary>Retail client cast intake for a press of slot (ex) at tick (oracle-findings §2, client #JY.#CY/#DY over #mY.#WX):
    /// "send" = castable now (the client increments its cast counter and sends the cast), "queue" = blocked by a reason the client
    /// queues (GCD, interrupted/spell-blocked, cooldown left &lt; QueueMinCooldown 0.1 s, current cast left &lt; QueueMinCastTime 0.25 s
    /// unless the same slot is casting with a total under 3 s, channel left &lt; QueueMinChannelTime 0.25 s), "hold" = not queued (a
    /// held key retries every frame). Live presses reach the server already client-queued; offline drills use this to send a press
    /// at the tick a real client would.</summary>
    public string ClientIntake(int slotIndex, bool ex, int tick, StatusFlags f) {
        var s = Slot(slotIndex); if (s == null) return "hold:noslot";
        var d = Resolve(s, tick, ex); if (d == null) return "hold:noability";
        const double castQ = 0.25 * 30, cdQ = 0.1 * 30, chanQ = 0.25 * 30;
        bool inWindup = cur != null && tick <= releaseTick;
        bool inPost = cur != null && !inWindup && tick < postEndTick;
        bool prioCancel = inWindup && tick < releaseTick && Model.LowerPriorityCancel && d.InterruptLowerPrio && d.Priority > cur.Priority;
        if ((inWindup && !prioCancel) || (inPost && !d.IgnorePostCasting)) {
            double left = (inWindup ? releaseTick - tick + 1 : 0) + (d.IgnorePostCasting ? 0 : Math.Max(0, postEndTick - Math.Max(tick, releaseTick + 1)));
            double total = (cur.CastTicksRaw + (d.IgnorePostCasting ? 0 : cur.PostTicks)) / 30.0;
            if (total < 3 && (curSlot == s)) return "hold:casting";       // same slot / ability group under 3 s: never queued
            return left < castQ ? "queue:casting" : "hold:casting";
        }
        if (channel && Model.ChannelBlocksCasts && !d.InterruptChanneling) return channelEnd - tick < chanQ ? "queue:channeling" : "hold:channeling";
        string why = Blocker(s, d, tick, f);
        if (why == null) return "send";
        if (why == "gcd" || why == "silenced") return "queue:" + why;
        if (why == "cooldown") return (CooldownReady(s, d) - tick < cdQ ? "queue:" : "hold:") + why;
        return "hold:" + why;
    }

    static bool OwnCooldown(AbilitySlot s, AbilityDef d) { return !s.CooldownGroup.Contains(d.TypeId) || (d == s.EX && !(d.EXSharedCooldown && s.Base.EXSharedCooldown)); }
    /// <summary>Own-clock key: the AbilityNext chain of a swapped-in replacement shares one clock, as a base slot's chain does (SmiteBuff:
    /// SmiteProjectileAbility -> Second -> Third). [inferred] v410 261124-060238: the recording Paladin's SmiteProjectileSecond press 4 ticks
    /// after the first's post-cast starts on release + Cooldown 0.2 + PostCastTime 0.2 of SmiteProjectileAbility (2 ticks after the press);
    /// CooldownSlackTicks 5 still lets the sim start it on the press tick. Other abilities keep their own id.</summary>
    int CooldownKey(AbilitySlot s, AbilityDef d) {
        if (s.Replacement == null || d == s.Replacement) return d.TypeId;
        var a = Lib.Get(s.Replacement.AbilityNext);
        for (int i = 0; i < 8 && a != null && a != s.Replacement; i++, a = Lib.Get(a.AbilityNext)) if (a == d) return s.Replacement.TypeId;
        return d.TypeId;
    }
    public int CooldownReady(AbilitySlot s, AbilityDef d) {
        if (!OwnCooldown(s, d)) return s.CooldownReadyTick;
        int r; return s.OwnCooldownReady.TryGetValue(CooldownKey(s, d), out r) ? r : int.MinValue;
    }

    void RefreshCharges(AbilitySlot s, int tick) {
        if (s.MaxCharges <= 0) return;
        if (Model.ChargesSequential) {
            while (s.Charges < s.MaxCharges && s.ChargeTimerTick != int.MinValue && tick >= s.ChargeTimerTick) {
                s.Charges++;
                s.ChargeTimerTick = s.Charges < s.MaxCharges ? s.ChargeTimerTick + ChargePeriod(s) : int.MinValue;
            }
        } else {
            s.ChargeReadyTicks.RemoveAll(t => { if (tick >= t) { s.Charges++; return true; } return false; });
        }
    }
    int ChargePeriod(AbilitySlot s) { return (int)Math.Round(30 * (s.Replacement ?? s.Base).Cooldown * Model.ChargePeriodScale); }

    int AnchorTick(CastModel.Anchor a) { return a == CastModel.Anchor.CastStart ? vStart : a == CastModel.Anchor.Release ? releaseTick : releaseTick + cur.PostTicks; }

    /// <summary>Advance to tick: evaluate presses, release, post-cast end, interrupts; returns the fields of this snapshot.</summary>
    public CastFields Step(int tick, StatusFlags f) {
        // interrupts on status (windup only) [inferred R14]
        if (cur != null && tick < releaseTick && !cur.IgnoreInterrupted) {
            bool edge = Model.InterruptOnRisingEdge;
            string why = f.Dead ? "dead" : (f.Stunned && Model.InterruptOnStun && !(edge && prevFlags.Stunned)) ? "stun"
                : (f.Silenced && Model.InterruptOnSilence && !(edge && prevFlags.Silenced)) ? "silence"
                : (f.MovementControlled && Model.InterruptOnControl && !(edge && prevFlags.MovementControlled)) ? "controlled"
                : (f.MovementImpaired && Model.InterruptOnImpaired && !(edge && prevFlags.MovementImpaired)) ? "impaired"
                : (f.Moving && cur.CanInterruptOnMove) ? "moved" : null;
            if (why != null) DoInterrupt(tick, why);
        }
        prevFlags = f;
        worldMs = f.WorldMs;
        // charged ability recharge [verified ChargedAbilitySpec]: world seconds x RageTickSpeed since the charged release
        if (Charged != null && !chargedReady) {
            double dt = worldMs >= 0 && lastStepMs >= 0 ? (worldMs - lastStepMs) / 1000.0 : 1 / 30.0;
            AddChargedProgress(tick, Math.Max(0, dt) * Charged.TickSpeed);
        }
        lastStepMs = worldMs;
        if (channel && tick >= channelEnd) EndChannel(tick, null);
        // post end
        if (cur != null && tick >= postEndTick && tick > releaseTick) EndPost(tick);
        ExpireWindows(tick);
        OpenTravelWindows(tick);
        // presses
        for (int i = 0; i < pending.Count; i++) {
            var p = pending[i];
            if (p.Tick > tick) continue;
            var d = p.Force ?? Resolve(p.Slot, tick, p.Ex);
            bool inWindup = cur != null && tick <= releaseTick;            // release tick itself still belongs to the old cast
            bool inPost = cur != null && !inWindup && tick < postEndTick;
            bool prioCancel = inWindup && tick < releaseTick && Model.LowerPriorityCancel && d.InterruptLowerPrio && d.Priority > cur.Priority;
            bool chanBlock = channel && Model.ChannelBlocksCasts && !d.InterruptChanneling;
            string why = (inWindup && !prioCancel) ? "casting" : (inPost && !d.IgnorePostCasting) ? "postcast" : chanBlock ? "channeling" : Blocker(p.Slot, d, tick, f);
            if (why != null && !p.Seeded) {
                if (tick - p.Tick < Model.BufferTicks && (why == "postcast" || why == "gcd" || why == "casting" || why == "channeling")) continue; // keep buffered
                // [verified] a press that reaches the server before the cooldown is ready (the client predicts its own clock) waits for it:
                // the v410 recording seat's held SoulBolt presses 1-3 ticks early start on the ready tick (MatchGate recordedSeatPressRecVsSim);
                // high-latency seats (L > 2, e.g. L=4 training Fireball presses 6-9 ticks early) need proportionally more buffer slack.
                int bufCd = Model.BufferCooldownTicks > 0 ? Model.BufferCooldownTicks + Math.Max(0, Model.LatencyCompTicks - 2) * 2 : 0;
                if (why == "cooldown" && bufCd > 0 && CooldownReady(p.Slot, d) - tick <= bufCd) continue;
                Log(CastEventKind.Rejected, tick, p.Slot, d, why); pending.RemoveAt(i--); continue;
            }
            if (why != null) Log(CastEventKind.Rejected, tick, p.Slot, d, "seeded:" + why);
            pending.RemoveAt(i--);
            if (prioCancel) DoInterrupt(tick, "lowerPriority:" + d.Name);
            if (channel) EndChannel(tick, d.InterruptChanneling ? "interruptedBy:" + d.Name : "castStarted:" + d.Name);
            Start(p.Slot, d, tick, p.X, p.Y, inPost || prioCancel);
            break;
        }
        // release
        if (cur != null && tick == releaseTick) Release(tick);
        Present(tick);
        return Fields;
    }

    void Start(AbilitySlot s, AbilityDef d, int a, float x, float y, bool cancelsPost) {
        if (cur != null) EndPost(a);   // cancel a post-cast (IgnorePostCasting) or a seeded overlap
        // chain bookkeeping [gate]
        if (Model.ChainResetOnOtherSlot) foreach (var o in Slots) if (o != s) o.ChainExpireTick = int.MinValue;
        // recast press [verified RecastSpec]: the window closes for presses; its RecastBuff lives until this cast's post-cast end
        curWindow = null;
        if (s.Recast == d && a <= s.RecastExpireTick) {
            curWindow = windows.FirstOrDefault(w => w.Slot == s && w.Recast == d && !w.Used);
            if (curWindow != null) curWindow.Used = true;
            s.Recast = null; s.RecastExpireTick = int.MinValue;
        }
        cur = d; curSlot = s; vStart = a - 1; aimX = x; aimY = y;
        windupT = WindupTicks(d, vStart, cancelsPost);
        releaseTick = vStart + windupT; postEndTick = releaseTick + d.PostTicks;
        if (!d.IgnoreGlobalCooldown && Model.GcdAnchor == CastModel.Anchor.CastStart) gcdReadyTick = vStart + (int)Math.Round(30 * d.GlobalCooldown) + Model.GcdOffsetTicks;
        if (Model.CooldownAnchor == CastModel.Anchor.CastStart) StartCooldown(s, d);
        moveStartFrac = MovementFraction; moveRampStart = vStart; startMs = prevStartMs;
        if (Model.MoveFractionOutlivesCast && d.CanMoveWhileCasting && d.MoveFraction > 0) { recentMove.RemoveAll(rm => rm.Key == d); recentMove.Add(new KeyValuePair<AbilityDef, int>(d, vStart)); recentPrev.Remove(d); }
        Log(CastEventKind.Started, a, s, d, null);
    }

    void StartCooldown(AbilitySlot s, AbilityDef d) {
        if (curWindow != null && curWindow.Recast == d) {
            // [inferred RecastSpec] ResetCooldownOnRecast: the source ability's cooldown restarts at the recast's anchor; the recast's own
            // Cooldown is not applied to the slot (LesserLunarStrike inherits Cooldown 12, WhiplashAbility 1)
            var src = curWindow.Source;
            if (curWindow.Spec.ResetCooldownOnRecast && src != null && src.Cooldown > 0) {
                var ss = ResolveSlot(src.TypeId) ?? s;
                int srcReady = ReadyTick(src.Cooldown);
                if (OwnCooldown(ss, src)) ss.OwnCooldownReady[src.TypeId] = srcReady; else ss.CooldownReadyTick = Math.Max(ss.CooldownReadyTick, srcReady);
            }
            return;
        }
        if (s.MaxCharges > 0 && d == (s.Replacement ?? s.Base)) {
            RefreshCharges(s, AnchorTick(Model.CooldownAnchor));
            s.Charges--;
            int at = AnchorTick(Model.CooldownAnchor);
            if (Model.ChargesSequential) { if (s.ChargeTimerTick == int.MinValue) s.ChargeTimerTick = at + ChargePeriod(s); }
            else s.ChargeReadyTicks.Add(at + ChargePeriod(s));
            return;
        }
        double cd = d.Cooldown;
        if (d.LevelBasedCooldown != null && d.LevelBasedCooldown.Length > 0) cd = d.LevelBasedCooldown[0]; // [unknown] level 1
        if (cd <= 0) return;
        int ready = ReadyTick(cd);
        if (OwnCooldown(s, d)) s.OwnCooldownReady[CooldownKey(s, d)] = ready;   // [inferred] EXSharedCooldown False: own clock
        else s.CooldownReadyTick = Math.Max(s.CooldownReadyTick, ready);
    }

    int ReadyTick(double cd) {
        if (Model.CooldownSumsPostCast && Model.CooldownAnchor == CastModel.Anchor.PostEnd)
            return releaseTick + (int)Math.Ceiling(Math.Round(30 * (cur.PostCastTime + cd), 6)) + Model.CooldownReadyOffsetTicks;
        return AnchorTick(Model.CooldownAnchor) + (int)Math.Ceiling(Math.Round(30 * cd, 6)) - Model.CooldownSlackTicks;
    }

    void Release(int tick) {
        var d = cur; var s = curSlot;
        castCount++;
        double delta = d.SubtractEnergy ? -d.EffectiveEnergyCost : 0;
        if (!d.IgnoreGlobalCooldown && Model.GcdAnchor == CastModel.Anchor.Release) gcdReadyTick = tick + (int)Math.Round(30 * d.GlobalCooldown) + Model.GcdOffsetTicks;
        if (!d.IgnoreGlobalCooldown && Model.GcdAnchor == CastModel.Anchor.PostEnd) gcdReadyTick = tick + d.PostTicks + (int)Math.Round(30 * d.GlobalCooldown) + Model.GcdOffsetTicks;
        if (Model.CooldownAnchor != CastModel.Anchor.CastStart) StartCooldown(s, d);
        // chain [gate]: next press of this slot casts AbilityNext until AbilityResetTime expires
        if (d.AbilityNext != 0 && Lib.Get(d.AbilityNext) != null) {
            s.NextLink = Lib.Get(d.AbilityNext);
            int anchor = Model.ChainAnchor == CastModel.Anchor.CastStart ? vStart : Model.ChainAnchor == CastModel.Anchor.Release ? tick : postEndTick;
            s.ChainExpireTick = d.AbilityResetTime > 0 ? anchor + (int)Math.Round(30 * d.AbilityResetTime) : int.MaxValue;
        } else if (s.Family.Contains(d.TypeId) && d != s.EX && !(Charged != null && d == Charged.Ability)) { s.NextLink = null; s.ChainExpireTick = int.MinValue; }   // [gate] the charged variant keeps the chain (98.78% vs 98.60% when it resets)
        Events.Add(new CastEvent { Kind = CastEventKind.Released, Tick = tick, Slot = s.Index, Ability = d, CastObject = d.CastObject, AimX = aimX, AimY = aimY, EnergyDelta = delta });
        // charged variant consumed [verified ChargedAbilitySpec]
        if (Charged != null && d == Charged.Ability && chargedReady) { chargedReady = false; chargedProgress = 0; Log(CastEventKind.ChargedConsumed, tick, s, d, null); }
        if (curWindow != null && curWindow.Recast == d && curWindow.Spec.ChargeThreshold > 0) weaponCharge = 0;   // [inferred] the recast spends the weapon charge
        // recast windows [verified RecastSpec]: open now (Release trigger), at TravelEnd (non-dynamic TravelBuff/Dash), on projectile removal
        // (Removal trigger), or on the first hit (Hit trigger). Counter triggers and dynamic-end dashes are opened by the host.
        foreach (var spec in RecastSpecsFor(d).ToList()) {
            if (curWindow != null && curWindow.Recast == d && spec.RecastAbility == d.TypeId) continue;   // a used recast does not reopen itself
            if (spec.ChargeThreshold > 0 && Model.WeaponChargeGate) { if (weaponCharge >= spec.ChargeThreshold) OpenRecast(spec, s, tick); continue; }   // Recastable: charge gate, opens at the release
            if (spec.Trigger == RecastTrigger.Counter) continue;
            if (spec.Trigger == RecastTrigger.Removal) { pendingRemovalRecast[d.TypeId] = new KeyValuePair<RecastSpec, AbilitySlot>(spec, s); continue; }
            if (spec.Trigger == RecastTrigger.Release) OpenRecast(spec, s, tick);
            else if (spec.Trigger == RecastTrigger.TravelEnd) { if (!spec.DynamicEnd) pendingTravel.Add(new PendingTravel { Spec = spec, Slot = s, Tick = tick, Ms = worldMs }); }
            else pendingHitRecast[d.TypeId] = new KeyValuePair<RecastSpec, AbilitySlot>(spec, s);
        }
        // channel [verified AbilityDef.ChannelTicks]: the channel buff lives ChannelTicks from the release; IsCasting is not extended
        if (d.IsChannel) {
            channel = true; channelEnd = tick + d.ChannelTicks + Model.ChannelOverrunTicks;
            Events.Add(new CastEvent { Kind = CastEventKind.ChannelStarted, Tick = tick, Slot = s.Index, Ability = d, BuffType = d.ChannelBuffType, Duration = d.ChannelDuration, CastObject = d.CastObject });
        }
    }

    void EndPost(int tick) {
        if (cur == null) return;
        Log(CastEventKind.PostEnded, tick, curSlot, cur, null);
        cur = null; curSlot = null; lastCastEndTick = tick;
        if (curWindow != null) CloseWindow(curWindow, tick, "used");
    }

    void DoInterrupt(int tick, string reason) {
        if (Model.ApplyInterruptCooldown && cur.InterruptCooldown > 0) curSlot.CooldownReadyTick = Math.Max(curSlot.CooldownReadyTick, tick + (int)Math.Round(30 * cur.InterruptCooldown));
        else if (Model.CooldownAnchor == CastModel.Anchor.CastStart && curSlot.MaxCharges == 0) curSlot.CooldownReadyTick = int.MinValue; // [unknown] refund
        Log(CastEventKind.Interrupted, tick, curSlot, cur, reason);
        cur = null; curSlot = null; lastCastEndTick = tick;
        if (curWindow != null) CloseWindow(curWindow, tick, "interrupted");   // [unknown] RemoveOnInterrupt not observed
    }

    void EndChannel(int tick, string reason) { if (!channel) return; channel = false; Log(CastEventKind.ChannelEnded, tick, null, null, reason); }

    void Present(int tick) {
        var o = new CastFields { AbilityCastCount = castCount, IsChanneling = channel, Rage = Charged != null && chargedReady, RageTickTimer = (float)ChargedProgress };
        if (cur != null) {
            o.IsCasting = true; o.CastingAbilityType = cur.TypeId; o.CastingAbilityIndex = curSlot.Index;
            if (tick < releaseTick) {
                o.CastingAbilityIsCasting = true;
                if (Model.ClockFromWorldMs && worldMs >= 0 && startMs >= 0)   // [gate] world clock drives the cast clock
                    o.CastingAbilityCastTime = (float)(Math.Floor(Math.Min(1.0, (worldMs - startMs) / (windupT * 1000.0 / 30)) * cur.CastTime * 100 + 1e-6) / 100);
                else o.CastingAbilityCastTime = (float)Math.Round(cur.CastTime * (tick - vStart) / windupT, 2);   // [verified R2b]
            } else {
                o.IsPostCasting = o.CastingAbilityIsPostCasting = true;
                o.CastingAbilityPostCastTime = (float)Math.Round((tick - releaseTick) / 30.0, 2);          // [verified R3]
            }
        }
        Fields = o;
        MovementFraction = ComputeMove(tick);
        prevStartMs = worldMs;   // world ms of this tick = virtual start of a cast pressed next tick
    }

    /// <summary>[verified shape R12] linear ramp 1 -> MoveSpeedFractionCasting over MoveSpeedFractionInDuration from the cast start;
    /// stop within StopTicks when !CanMoveWhileCasting; [inferred] hold through post, ramp back over OutDuration.</summary>
    readonly List<KeyValuePair<AbilityDef, int>> recentMove = new List<KeyValuePair<AbilityDef, int>>();
    readonly Dictionary<AbilityDef, double> recentPrev = new Dictionary<AbilityDef, double>();

    double RecentMove(int tick) {
        double f = 1;
        for (int i = 0; i < recentMove.Count; i++) {
            var d = recentMove[i].Key; double t = (tick - recentMove[i].Value) / 30.0;
            double inD = d.MoveIn, dur = d.MoveDuration > 0 ? d.MoveDuration : Math.Max(0, d.CastTime - d.MoveIn), outD = d.MoveOut;
            if (t > inD + dur + outD) { recentMove.RemoveAt(i--); recentPrev.Remove(d); continue; }
            double prev; if (!recentPrev.TryGetValue(d, out prev)) prev = 1;
            double v = t > inD + dur ? d.MoveFraction + (1 - d.MoveFraction) * (outD > 0 ? (t - inD - dur) / outD : 1)
                : Math.Min(prev, d.MoveFraction + (1 - d.MoveFraction) * (inD > 0 ? Math.Max(0, 1 - t / inD) : 0));
            recentPrev[d] = v; f = Math.Min(f, v);
        }
        return f;
    }

    double ComputeMove(int tick) {
        if (Model.MoveFractionOutlivesCast) {
            double r = RecentMove(tick);
            if (cur == null) return r;
            // Retail #f.#fe::#5d: CanMoveWhileCasting with MoveSpeedFractionCasting <= 0 returns false (factor 1.0, no cast slow),
            // matching GaloppAbility, SmiteAbility, ClarityPotionAbility, StealthAbility, etc. (75 abilities).
            if (cur.CanMoveWhileCasting && !(tick >= releaseTick && (cur.MoveFractionPost.HasValue || cur.CanMoveWhilePost == true))) return r;
            return Math.Min(r, CastMove(tick));
        }
        return CastMove(tick);
    }

    double CastMove(int tick) {
        if (cur == null) return 1;
        double k = tick - vStart;
        bool hasPostOverride = tick >= releaseTick && (cur.MoveFractionPost.HasValue || cur.CanMoveWhilePost == true);
        if (cur.CanMoveWhileCasting && cur.MoveFraction <= 0 && !hasPostOverride) return 1;
        double target = cur.CanMoveWhileCasting ? (cur.MoveFraction > 0 ? cur.MoveFraction : 1) : 0;
        double inTicks = cur.CanMoveWhileCasting ? Math.Max(0, 30 * cur.MoveIn) : Model.StopTicks;
        if (tick >= releaseTick && cur.MoveFractionPost.HasValue) target = cur.MoveFractionPost.Value;
        if (tick >= releaseTick && cur.CanMoveWhilePost == true) target = cur.MoveFractionPost ?? 1;
        if (inTicks <= 0 || k >= inTicks) return target;
        return moveStartFrac + (target - moveStartFrac) * k / inTicks;
    }

    void Log(CastEventKind k, int tick, AbilitySlot s, AbilityDef d, string why) {
        Events.Add(new CastEvent { Kind = k, Tick = tick, Slot = s == null ? 0 : s.Index, Ability = d, Reason = why });
    }

    // ---- introspection for hosts / gate ----
    public AbilityDef Current { get { return cur; } }
    public int ReleaseTick { get { return releaseTick; } }
    public int PostEndTick { get { return postEndTick; } }
    public int VirtualStart { get { return vStart; } }
    public int LastCastEndTick { get { return lastCastEndTick; } }
    public bool Channeling { get { return channel; } }
    public int ChannelEndTick { get { return channel ? channelEnd : int.MinValue; } }
    /// <summary>Overwrite the cast counter (host sync, e.g. seeding from a replay).</summary>
    public void SetCastCount(int n) { castCount = n; }
}
}
