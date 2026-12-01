// Ruh Kaan kit scripts on the data-driven host. NOTE: Ruh Kaan's retail folder is Characters\Harbinger (champion type Harbinger,
// 550061327 = roster ledger Ruh Kaan id). Only the bespoke residue lives here: melee hit lists (Strikes Melee), projectile flight
// (Projectile), leap motion (Movement TravelBuff), knockback targets (KnockbackRules), buff timing (Effects, Ticks) come from the family
// components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are switches in RuhKaanKit.Measured,
// settled by RuhKaanGate (outputs/Data host - Ruh Kaan kit gate.json; evidence = v409 recordings, gameplay identical to v410).
//
// Install: RuhKaanKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.RuhKaan
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Harbinger.</summary>
    public sealed class RuhKaanData
    {
        public const string Folder = @"Characters\Harbinger";
        public readonly RetailCatalog Cat;
        public readonly RetailType Champion, Curse, DefiledBlade, ChargedBlade, ShadowBolt, ClawOfTheWicked, ClawOfTheUndying, ConsumeBuff, ReapingScythe,
            SinisterStrike, NetherVoid, ShadowBeastBuff, ShadowClaw, Fang, ShadowFuryBuff, HungerEffect;
        public readonly int WickedStrikeRite, LeechBladeRite, GrimEdgeRite, AgonyRite, AfflictionRite, NetherChainsRite, DemonicHuntRite, ShadowFuryRite, GorgeRite,
            DeathGripRite, ColdEmbraceRite, TenaciousDemonRite, HungerRite, ShadowProwlRite, ReaperRite, NightStalkerRite, NetherBladeRite, AccumulateRite;
        public readonly float LeechChargeHeal, LeechCurseHeal, GrimEdgeDamage, AgonyBonus, AfflictionDuration, AfflictionFactor, NetherChainsBonus,
            ColdEmbraceRootDuration, TenaciousDrain, TenaciousRangeFactor, AccumulateFactor, WickedStrikeDuration, DeathGripReduction;
        public readonly int AfflictionDebuff, ColdEmbraceRoot, WickedStrikeBuff, ConsumeDebuff, ChargedSilence;
        public readonly int ConsumeAbility, ClawAbility, ShadowBoltAbility;

        public RuhKaanData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Champion = T("Harbinger"); Curse = T("Curse"); DefiledBlade = T("DefiledBlade"); ChargedBlade = T("ChargedDefiledBlade"); ShadowBolt = T("ShadowBolt");
            ClawOfTheWicked = T("ClawOfTheWicked"); ClawOfTheUndying = T("ClawOfTheUndying"); ConsumeBuff = T("ConsumeBuff"); ReapingScythe = T("ReapingScytheBuff");
            SinisterStrike = T("SinisterStrike"); NetherVoid = T("NetherVoidTravelBuff"); ShadowBeastBuff = T("ShadowBeastBuff"); ShadowClaw = T("ShadowClaw");
            Fang = T("FangOfTheFaceless"); ShadowFuryBuff = T("ShadowFuryBuff"); HungerEffect = T("HungerEffect");
            ConsumeAbility = T("ConsumeAbility").Id; ClawAbility = T("ClawOfTheWickedAbility").Id; ShadowBoltAbility = T("ShadowBoltAbility").Id;
            ConsumeDebuff = ConsumeBuff.TypeId("Debuff"); ChargedSilence = ChargedBlade.TypeId("SilenceType");
            var u = T("WickedStrikeUpgrade"); WickedStrikeRite = u.Id; WickedStrikeDuration = u.Single("Duration");
            var wsCo = DefiledBlade.CreateObjects.FirstOrDefault(c => c.ConstantDataName == "UpgradeWickedStrike"); WickedStrikeBuff = wsCo != null ? wsCo.DefaultTypeId : 0;
            u = T("LeechBladeUpgrade"); LeechBladeRite = u.Id; LeechChargeHeal = u.Single("HealingPerChargeHit"); LeechCurseHeal = u.Single("HealingPerCurseHit");
            u = T("GrimEdgeUpgrade"); GrimEdgeRite = u.Id; GrimEdgeDamage = u.Single("Damage");
            u = T("AgonyUpgrade"); AgonyRite = u.Id; AgonyBonus = u.Single("AgonyBonusDamage");
            u = T("AfflictionUpgrade"); AfflictionRite = u.Id; AfflictionDebuff = u.TypeId("DebuffType"); AfflictionDuration = u.Single("DebuffDuration"); AfflictionFactor = u.Single("DebuffFactor");
            u = T("NetherChainsUpgrade"); NetherChainsRite = u.Id; NetherChainsBonus = u.Single("BonusDamage");
            DemonicHuntRite = T("DemonicHuntUpgrade").Id; ShadowFuryRite = T("ShadowFuryUpgrade").Id; GorgeRite = T("GorgeUpgrade").Id;
            u = T("DeathGripUpgrade"); DeathGripRite = u.Id; DeathGripReduction = u.Single("DeathGripCooldownReduction");
            u = T("ColdEmbraceUpgrade"); ColdEmbraceRite = u.Id; ColdEmbraceRoot = u.TypeId("RootDebuff"); ColdEmbraceRootDuration = u.Single("RootDuration");
            u = T("TenaciousDemonUpgrade"); TenaciousDemonRite = u.Id; TenaciousDrain = u.Single("Drain"); TenaciousRangeFactor = u.Single("BonusRangeFactor");
            HungerRite = T("HungerUpgrade").Id; ShadowProwlRite = T("ShadowProwlUpgrade").Id; ReaperRite = T("ReaperUpgrade").Id; NightStalkerRite = T("NightStalkerUpgrade").Id;
            NetherBladeRite = T("NetherBladeUpgrade").Id;
            u = T("AccumulateDarknessUpgrade"); AccumulateRite = u.Id; AccumulateFactor = u.Single("DamageModifier");
        }

        /// <summary>Champions and ArenaDummy count as characters (energy, curse); objects with Health (totems, clones) take damage only.</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public bool Has(IKitContext ctx, EntityId target, int typeId) { return typeId != 0 && ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        /// <summary>Target carries a Curse applied by this Ruh Kaan (measured switch: any owner).</summary>
        public bool Cursed(IKitContext ctx, EntityId target, EntityId owner)
        {
            return ctx.BuffsOn(target).Any(b => b.TypeId == Curse.Id && (RuhKaanKit.Measured.AnyOwnersCurse || b.Owner == owner));
        }

        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount, CharacterView target)
        {
            if (amount > 0 && IsCharacter(target)) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration, string note, float amount = 0)
        {
            if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Remove(IKitContext ctx, KitObject o, EntityId target, int typeId, string note)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = typeId, Cause = o.Id, Note = note });
        }
        public void CurseOn(IKitContext ctx, KitObject o, CharacterView c, string note)
        {
            if (IsCharacter(c)) Buff(ctx, o, c.Id, Curse.Id, Curse.Single("Duration"), note);
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, int type, Vector2 dir, float range, float duration, string note = null)
        {
            if (type == 0) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = type, Duration = duration,
                Position = target.Position + d * range, Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir, string note = null)
        {
            if (s == null || s.Type == null) return;
            Knockback(ctx, o, target, s.Type.Id, dir, s.Range, s.Duration, note);
        }
        public Vector2 OwnerToTarget(IKitContext ctx, KitObject o, Vector2 targetPos)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            var v = targetPos - p; return V2.Len(v) > 1e-3f ? v : ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
        }
        public void ReduceCooldown(IKitContext ctx, KitObject o, int ability, float seconds, string note)
        {
            if (ability != 0 && seconds > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Source = o.Owner, Target = o.Owner, TypeId = ability, Amount = seconds, Cause = o.Id, Note = note });
        }
    }

    public static class RuhKaanKit
    {
        public static RuhKaanData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Optional research log (the gate's --debug).</summary>
        public static Action<string> Log;

        /// <summary>Measured switches (settled by RuhKaanGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Curse bonuses read any Curse on the target (true) or only Curses this Ruh Kaan applied.</summary>
            public static bool AnyOwnersCurse = false;
            /// <summary>Defiled Blade on a cursed enemy: +BonusDamage and Ruh Kaan heals BonusHealing (+Leech Blade HealingPerCurseHit).</summary>
            public static bool BladeCurseBonus = true;
            /// <summary>A Defiled Blade hit on a cursed enemy consumes the Curse.</summary>
            public static bool BladeConsumesCurse = false;
            /// <summary>Charged Defiled Blade heals Ruh Kaan Healing per enemy character hit (+Leech Blade HealingPerChargeHit).</summary>
            public static bool ChargedHealsPerHit = true;
            /// <summary>Charged Defiled Blade on an already cursed enemy adds BonusDamage / BonusHealing (+Leech Blade HealingPerCurseHit) too
            /// (measured: 20 = 18 + 2 on cursed targets; heal 26 = 12 + 6 + 6 + 2 with Leech Blade).</summary>
            public static bool ChargedCurseBonus = true;
            /// <summary>Charged Defiled Blade silences (SilenceType, SilenceDuration) every enemy character hit.</summary>
            public static bool ChargedSilences = true;
            /// <summary>Sinister Strike lands on the first tick with age >= Duration (post-move); false = removal tick.</summary>
            public static bool StrikeLandsAtDuration = true;
            /// <summary>The landing time is the type's Duration constant (0.3 s) instead of the synced distance-scaled Duration (measured false: synced
            /// 0.23 -> 238 ms, 0.25/0.26 -> 271 ms, 0.28-0.30 -> 305 ms = first tick with age >= synced Duration).</summary>
            public static bool StrikeUsesTypeDuration = false;
            /// <summary>Sinister Strike's landing circle (Radius + target SpellCollisionRadius) is centred FakeRadius ahead of the landing pose along
            /// the synced Direction (false: on the landing pose). Measured false: landing target sets 105/144 vs 140/144.</summary>
            public static bool StrikeCentreAhead = false;
            /// <summary>Extra slack (m) on the Sinister Strike landing circle.</summary>
            public static float StrikeSlack = 0f;
            /// <summary>Nether Chains: every Sinister Strike hit deals +BonusDamage and applies NetherChainsBuffType (Curse) (false: bonus only on
            /// cursed enemies, no curse).</summary>
            public static bool NetherChainsAlways = true;
            /// <summary>Wicked Strike: Charged Defiled Blade's Silence lasts the rite Duration 0.8 s (instead of SilenceDuration 0.3).</summary>
            public static bool WickedStrikeSilence = true;
            /// <summary>Cold Embrace: every Claw of the Wicked hit applies CurseDebuff (Curse) and RootDebuff (Immobilize 1.2 s) (false: root only
            /// on cursed enemies).</summary>
            public static bool ColdEmbraceAlways = true;
            /// <summary>Agony: every Shadow Bolt hit deals +AgonyBonusDamage (measured 36 = 30 + 6 on uncursed targets and objects); false = cursed only.</summary>
            public static bool AgonyAlways = true;
            /// <summary>Landing threshold slack (ms) for the TravelBuff landings (Sinister Strike, Nether Void).</summary>
            public static float LandSlackMs = 0f;
            /// <summary>Area tests add the target's SpellCollisionRadius to Radius.</summary>
            public static bool AreaAddsBody = true;
            /// <summary>Nether Void lands at PreWaitTime + Duration (post-move); false = removal tick.</summary>
            public static bool VoidLandsAtDuration = true;
            /// <summary>Claw of the Wicked heals Ruh Kaan Healing on an enemy hit.</summary>
            public static bool ClawHealsOwner = true;
            /// <summary>Reaping Scythe heals Ruh Kaan Healing per enemy hit per tick.</summary>
            public static bool ScytheHealPerHit = true;
            /// <summary>Fang / Shadow Claw heal Ruh Kaan Healing per enemy hit.</summary>
            public static bool BeastHealsPerHit = true;
            /// <summary>Pull rule (Claw of the Wicked / Shadow Claw): distance = |owner - target| - KnockbackMinDist (capped by KnockbackRange).</summary>
            public static bool PullToMinDist = true;
            /// <summary>Pull Duration = KnockbackDuration x (DurationFactorRate + (1 - DurationFactorRate) x distance / R) (true) or KnockbackDuration.</summary>
            public static bool PullDurationScales = true;
            /// <summary>Tenacious Demon's BonusRangeFactor also lengthens the pull range R (fits the Claw durations: 0.35 s at 6.16 m).</summary>
            public static bool TenaciousRange = true;
            /// <summary>Claw of the Wicked pulls at most R - KnockbackMinDist (measured cap 6.15-6.17 m with Tenacious Demon, R - MinDist = 6.24).</summary>
            public static bool ClawCapMinusMinDist = true;
            /// <summary>Shadow Claw's pull takes the target's input influence (KnockbackRules offset; Claw of the Wicked's does not).</summary>
            public static bool ShadowClawInputInfluence = true;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(RuhKaanKit).Assembly.GetTypes())
            {
                if (t.ContainsGenericParameters) continue;
                foreach (var f in t.GetFields(S)) if (!f.IsLiteral) ClearLedger(f.GetValue(null), f.FieldType, true);
            }
            if (Data != null) foreach (var f in Data.GetType().GetFields(I)) ClearLedger(f.GetValue(Data), f.FieldType, false);
        }
        static void ClearLedger(object v, Type ft, bool stringKeys)
        {
            if (v == null || !ft.IsGenericType) return;
            var g = ft.GetGenericTypeDefinition(); if (g != typeof(Dictionary<,>) && g != typeof(HashSet<>)) return;
            var key = ft.GetGenericArguments()[0]; if (key != typeof(EntityId) && !(stringKeys && key == typeof(string))) return;
            ft.GetMethod("Clear").Invoke(v, null);
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new RuhKaanData(cat);
            Scripts.AddRange(new KitScript[] {
                new DefiledBladeScript(Data), new ChargedBladeScript(Data), new ShadowBoltScript(Data), new ClawOfTheWickedScript(Data), new ClawOfTheUndyingScript(Data),
                new ConsumeScript(Data), new ReapingScytheScript(Data), new SinisterStrikeScript(Data), new NetherVoidScript(Data), new FangScript(Data), new ShadowClawScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }

        /// <summary>Pull toward the owner (Claw of the Wicked, Shadow Claw, Claw of the Undying). Measured (78 Claw pulls): distance =
        /// |owner - target| - KnockbackMinDist, capped at the range R = KnockbackRange (x (1 + BonusRangeFactor) with Tenacious Demon on Claw of
        /// the Wicked); Duration = KnockbackDuration x (DurationFactorRate + (1 - DurationFactorRate) x distance / R) (0.2..0.35 s on Claw).</summary>
        internal static void Pull(IKitContext ctx, RuhKaanData d, KitObject o, CharacterView c, string note)
        {
            int type = o.Type.TypeId("KnockbackType"); if (type == 0) return;
            Vector2 op; if (!ctx.TryPosition(o.Owner, out op)) return;
            float dist = V2.Dist(op, c.Position);
            float maxR = Math.Max(o.Type.Single("KnockbackRange"), o.Type.Single("MaxKnockbackRange"));
            if (o.Type.Id == d.ClawOfTheWicked.Id && ctx.HasRite(o.Owner, d.TenaciousDemonRite) && Measured.TenaciousRange) maxR *= 1 + d.TenaciousRangeFactor;
            float minD = o.Type.Single("KnockbackMinDist");
            float cap = o.Type.Id == d.ClawOfTheWicked.Id && Measured.ClawCapMinusMinDist ? maxR - minD : maxR;
            float r = Measured.PullToMinDist ? Math.Max(0, Math.Min(cap, dist - minD)) : maxR;
            float kd = o.Type.Single("KnockbackDuration"), dfr = o.Type.Single("DurationFactorRate");
            float dur;
            if (kd <= 0) { float mn = o.Type.Single("MinKnockbackDuration"), mx = o.Type.Single("MaxKnockbackDuration"); dur = maxR > 0 ? mn + (mx - mn) * r / maxR : mx; }
            else dur = Measured.PullDurationScales && dfr > 0 && maxR > 0 ? kd * (dfr + (1 - dfr) * r / maxR) : kd;
            d.Knockback(ctx, o, c, type, op - c.Position, r, dur, o.Type.Id == d.ClawOfTheWicked.Id || !Measured.ShadowClawInputInfluence ? note : null);
        }
    }

    // ---------------------------------------------------------------- Defiled Blade (M1)
    /// <summary>Melee hit list = Strikes. Bespoke: Damage + EnergyGain per enemy character; on a cursed enemy +BonusDamage and Ruh Kaan heals
    /// BonusHealing (+Leech Blade HealingPerCurseHit).</summary>
    public sealed class DefiledBladeScript : KitScript
    {
        readonly RuhKaanData d;
        public DefiledBladeScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DefiledBlade", "DefiledBladeSecond" }; } }
        public override string Mechanism { get { return "Melee hit list (Strikes); Damage+EnergyGain; cursed enemy: +BonusDamage, owner heals BonusHealing (+LeechBlade)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!RuhKaanData.Enemy(target, o.Team)) return;
            float dmg = o.Type.Single("Damage");
            bool cursed = d.Cursed(ctx, target.Id, o.Owner);
            if (cursed && RuhKaanKit.Measured.BladeCurseBonus)
            {
                dmg += o.Type.Single("BonusDamage");
                d.Heal(ctx, o, o.Owner, o.Type.Single("BonusHealing") + (ctx.HasRite(o.Owner, d.LeechBladeRite) ? d.LeechCurseHeal : 0), "CurseHit");
                if (RuhKaanKit.Measured.BladeConsumesCurse) d.Remove(ctx, o, target.Id, d.Curse.Id, "consumed");
            }
            d.Damage(ctx, o, target.Id, dmg);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
        }
    }

    /// <summary>Charged Defiled Blade (Shadow Energy): melee hit list = Strikes. Per enemy: Damage (+Grim Edge), EnergyGain, Curse, Silence;
    /// Ruh Kaan heals Healing (+Leech Blade HealingPerChargeHit).</summary>
    public sealed class ChargedBladeScript : KitScript
    {
        readonly RuhKaanData d;
        public ChargedBladeScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ChargedDefiledBlade" }; } }
        public override string Mechanism { get { return "Melee hit list (Strikes); Damage (+GrimEdge)+EnergyGain, Curse (BuffType), Silence; owner heals Healing (+LeechBlade)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!RuhKaanData.Enemy(target, o.Team)) return;
            bool cursed = d.Cursed(ctx, target.Id, o.Owner);
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.GrimEdgeRite) ? d.GrimEdgeDamage : 0);
            float heal = 0;
            if (RuhKaanKit.Measured.ChargedHealsPerHit) heal += o.Type.Single("Healing") + (ctx.HasRite(o.Owner, d.LeechBladeRite) ? d.LeechChargeHeal : 0);
            if (cursed && RuhKaanKit.Measured.ChargedCurseBonus) { dmg += o.Type.Single("BonusDamage"); heal += o.Type.Single("BonusHealing") + (ctx.HasRite(o.Owner, d.LeechBladeRite) ? d.LeechCurseHeal : 0); }
            d.Damage(ctx, o, target.Id, dmg);
            d.Heal(ctx, o, o.Owner, heal, "ChargedHit");
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            if (!d.IsCharacter(target)) return;
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), d.Curse.Single("Duration"), "Curse");
            bool wicked = ctx.HasRite(o.Owner, d.WickedStrikeRite);
            if (RuhKaanKit.Measured.ChargedSilences && o.Type.Bool("InflictsSilence"))
                d.Buff(ctx, o, target.Id, d.ChargedSilence, wicked && RuhKaanKit.Measured.WickedStrikeSilence ? d.WickedStrikeDuration : o.Type.Single("SilenceDuration"), wicked ? "Silence (WickedStrike)" : "Silence");
        }
    }

    // ---------------------------------------------------------------- Shadow Bolt (M2)
    /// <summary>Projectile flight = Projectile. Bespoke hit: Damage (+Agony on a cursed enemy), EnergyGain, knockback (KnockbackRules: travel
    /// direction); Affliction debuff.</summary>
    public sealed class ShadowBoltScript : KitScript
    {
        readonly RuhKaanData d;
        public ShadowBoltScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShadowBolt" }; } }
        public override string Mechanism { get { return "Projectile; hit Damage (+Agony vs cursed) + EnergyGain, knockback 0.8/0.2 along the flight; Affliction debuff"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!RuhKaanData.Enemy(target, o.Team)) return;
            float dmg = o.Type.Single("Damage");
            if (ctx.HasRite(o.Owner, d.AgonyRite) && (RuhKaanKit.Measured.AgonyAlways || d.Cursed(ctx, target.Id, o.Owner))) dmg += d.AgonyBonus;
            d.Damage(ctx, o, target.Id, dmg);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            var dir = o.State.Vec("Direction"); if (V2.Len(dir) < 0.1f) dir = d.OwnerToTarget(ctx, o, target.Position);
            d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), dir);
            if (ctx.HasRite(o.Owner, d.AfflictionRite) && d.IsCharacter(target)) d.Buff(ctx, o, target.Id, d.AfflictionDebuff, d.AfflictionDuration, "Affliction", d.AfflictionFactor);
        }
    }

    // ---------------------------------------------------------------- Claw of the Wicked (E) / Claw of the Undying (EX E)
    /// <summary>Projectile flight = Projectile. Bespoke hit: Damage + EnergyGain, pull toward Ruh Kaan (ClawOfTheWickedKnockback), Ruh Kaan
    /// heals Healing; Tenacious Demon drain; Cold Embrace root on a cursed enemy.</summary>
    public sealed class ClawOfTheWickedScript : KitScript
    {
        readonly RuhKaanData d;
        public ClawOfTheWickedScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ClawOfTheWicked" }; } }
        public override string Mechanism { get { return "Projectile; hit Damage+EnergyGain, pull to KnockbackMinDist of Ruh Kaan, owner heals Healing; TenaciousDemon drain; ColdEmbrace root vs cursed"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!RuhKaanData.Enemy(target, o.Team)) return;
            bool cursed = d.Cursed(ctx, target.Id, o.Owner);
            float drain = ctx.HasRite(o.Owner, d.TenaciousDemonRite) ? d.TenaciousDrain : 0;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + drain);
            if (RuhKaanKit.Measured.ClawHealsOwner) d.Heal(ctx, o, o.Owner, o.Type.Single("Healing") + drain, "Claw");
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            RuhKaanKit.Pull(ctx, d, o, target, "pull");
            if (ctx.HasRite(o.Owner, d.ColdEmbraceRite) && d.IsCharacter(target))
            {
                if (RuhKaanKit.Measured.ColdEmbraceAlways) { d.CurseOn(ctx, o, target, "ColdEmbrace"); d.Buff(ctx, o, target.Id, d.ColdEmbraceRoot, d.ColdEmbraceRootDuration, "ColdEmbrace"); }
                else if (cursed) d.Buff(ctx, o, target.Id, d.ColdEmbraceRoot, d.ColdEmbraceRootDuration, "ColdEmbrace");
            }
        }
    }

    /// <summary>EX Claw: ally hit: ally heals Healing, Ruh Kaan heals SelfHeal, the ally is pulled (KnockbackType 39, Max range/duration).</summary>
    public sealed class ClawOfTheUndyingScript : KitScript
    {
        readonly RuhKaanData d;
        public ClawOfTheUndyingScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ClawOfTheUndying" }; } }
        public override string Mechanism { get { return "Projectile (allies); ally heals Healing, owner heals SelfHeal, ally pulled toward Ruh Kaan"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.IsDead || target.Id == o.Owner) return;
            // [data only] ProjectileCollisionFilter 352 includes the enemy-character bit (32, the default every enemy projectile uses), so the
            // claw stops on the first enemy too; no Damage constant: the enemy is only pulled by KnockbackType (team-agnostic). 0 v409 releases.
            if (target.Team != o.Team) { RuhKaanKit.Pull(ctx, d, o, target, "pull"); return; }
            d.Heal(ctx, o, target.Id, o.Type.Single("Healing"), "Undying");
            d.Heal(ctx, o, o.Owner, o.Type.Single("SelfHeal"), "UndyingSelf");
            RuhKaanKit.Pull(ctx, d, o, target, "pull");
        }
    }

    // ---------------------------------------------------------------- Consume (Q, DirectionalShield counter)
    /// <summary>ConsumeBuff (DirectionalShield + DirectHitCounter, 180 deg). Bespoke negation: the attacker gets Debuff for DebuffDuration;
    /// Shadow Fury rite: ShadowFuryBuff on Ruh Kaan.</summary>
    public sealed class ConsumeScript : KitScript
    {
        readonly RuhKaanData d;
        public ConsumeScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ConsumeBuff" }; } }
        public override string Mechanism { get { return "counter: negated direct hit -> attacker Debuff (DebuffDuration); ShadowFury buff on Ruh Kaan"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit)
        {
            if (!o.Get("first", false)) { o.Scratch["first"] = true; if (ctx.HasRite(o.Owner, d.ShadowFuryRite)) d.Buff(ctx, o, o.Owner, d.ShadowFuryBuff.Id, 0, "ShadowFury"); }
            // one Debuff per attacker per tick (measured: a second negation from the same attacker 12 ticks later re-applies it).
            // Replay census (v409, 0/63 negated projectiles applied GradualSlow): only negated melee attacks slow the attacker.
            if (hit.IsProjectile) return;
            var seen = o.Get<HashSet<long>>("hit", null); if (seen == null) o.Scratch["hit"] = seen = new HashSet<long>();
            if (!seen.Add(((long)ctx.NowMillis << 20) ^ attacker.Id.Index)) return;
            if (attacker.Team != o.Team && d.IsCharacter(attacker)) d.Buff(ctx, o, attacker.Id, d.ConsumeDebuff, o.Type.Single("DebuffDuration"), "ConsumeDebuff");
        }
    }

    // ---------------------------------------------------------------- Reaping Scythe (EX Space, channel)
    /// <summary>Ticks (TickCount 6 over Duration 1.5, TickOnImpact): every enemy within Radius of Ruh Kaan takes Damage; Ruh Kaan heals Healing
    /// per enemy hit.</summary>
    public sealed class ReapingScytheScript : KitScript
    {
        readonly RuhKaanData d;
        public ReapingScytheScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ReapingScytheBuff" }; } }
        public override string Mechanism { get { return "Ticks channel: enemies within Radius take Damage, owner heals Healing per hit"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            int n = KitTicks.Due(o, ctx, dur, o.Type.Int("TickCount"), o.Type.Bool("TickOnImpact"), SkipSpawnTick);
            if (n <= 0) return;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float r = o.Type.Single("Radius");
            for (int i = 0; i < n; i++)
                foreach (var c in ctx.Characters)
                {
                    if (!RuhKaanData.Enemy(c, o.Team)) continue;
                    if (V2.Dist(c.Position, p) > r + (RuhKaanKit.Measured.AreaAddsBody ? c.SpellCollisionRadius : 0)) continue;
                    d.Damage(ctx, o, c.Id, o.Type.Single("Damage"), "tick");
                    if (RuhKaanKit.Measured.ScytheHealPerHit) d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "Scythe");
                    if (ctx.HasRite(o.Owner, d.NetherChainsRite)) d.CurseOn(ctx, o, c, "NetherChains");
                }
        }
        static bool SkipSpawnTick = false;
    }

    // ---------------------------------------------------------------- Sinister Strike (Space, TravelBuff melee)
    /// <summary>TravelBuff dash = Movement. Bespoke landing (first tick with age >= Duration, post-move): every enemy within Radius of the
    /// landing pose takes Damage (+Nether Chains BonusDamage vs cursed) + EnergyGain, knockback (owner -> target).</summary>
    public sealed class SinisterStrikeScript : KitScript
    {
        readonly RuhKaanData d;
        public SinisterStrikeScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SinisterStrike" }; } }
        public override string Mechanism { get { return "TravelBuff; landing: Radius area Damage (+NetherChains vs cursed) + EnergyGain, knockback 0.8/0.2"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (!RuhKaanKit.Measured.StrikeLandsAtDuration || o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0 || RuhKaanKit.Measured.StrikeUsesTypeDuration) dur = o.Type.Single("Duration");
            if (ctx.NowMillis - o.SpawnMillis >= (dur + o.Type.Single("PreWaitTime")) * 1000 - RuhKaanKit.Measured.LandSlackMs) Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!RuhKaanKit.Measured.StrikeLandsAtDuration && !o.Get("landed", false) && reason != KitRemoveReason.Interrupted) Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            o.Scratch["landed"] = true;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float r = o.Type.Single("Radius");
            var spec = KnockbackRules.For(o.Type);
            var sdir = o.State.Vec("Direction"); if (V2.Len(sdir) < 0.1f) sdir = ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            var centre = RuhKaanKit.Measured.StrikeCentreAhead ? p + V2.Norm(sdir) * o.Type.Single("FakeRadius") : p;
            foreach (var c in ctx.Characters.ToList())
            {
                if (!RuhKaanData.Enemy(c, o.Team)) continue;
                Vector2 q = c.Position; ctx.TryPosition(c.Id, out q);
                if (V2.Dist(q, centre) > r + RuhKaanKit.Measured.StrikeSlack + (RuhKaanKit.Measured.AreaAddsBody ? c.SpellCollisionRadius : 0)) continue;
                if (ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                bool cursed = d.Cursed(ctx, c.Id, o.Owner);
                bool chains = ctx.HasRite(o.Owner, d.NetherChainsRite);
                float dmg = o.Type.Single("Damage") + (chains && (cursed || RuhKaanKit.Measured.NetherChainsAlways) ? d.NetherChainsBonus : 0);
                d.Damage(ctx, o, c.Id, dmg, "landing");
                if (chains && RuhKaanKit.Measured.NetherChainsAlways) d.CurseOn(ctx, o, c, "NetherChains");
                d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
                d.Knockback(ctx, o, c, spec, q - p);
            }
        }
    }

    // ---------------------------------------------------------------- Nether Void (R, TravelBuff)
    /// <summary>TravelBuff leap (PreWaitTime 0.6, Duration 0.2). Bespoke landing: every enemy character within Radius of the landing pose
    /// gets Curse (BuffType).</summary>
    public sealed class NetherVoidScript : KitScript
    {
        readonly RuhKaanData d;
        public NetherVoidScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "NetherVoidTravelBuff" }; } }
        public override string Mechanism { get { return "TravelBuff leap; landing: Curse on enemies within Radius 1.6"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (!RuhKaanKit.Measured.VoidLandsAtDuration || o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            if (ctx.NowMillis - o.SpawnMillis >= (dur + o.Type.Single("PreWaitTime")) * 1000 - RuhKaanKit.Measured.LandSlackMs) Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!RuhKaanKit.Measured.VoidLandsAtDuration && !o.Get("landed", false) && reason != KitRemoveReason.Interrupted) Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            o.Scratch["landed"] = true;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters.ToList())
            {
                if (!RuhKaanData.Enemy(c, o.Team) || !d.IsCharacter(c)) continue;
                Vector2 q = c.Position; ctx.TryPosition(c.Id, out q);
                if (V2.Dist(q, p) > r + (RuhKaanKit.Measured.AreaAddsBody ? c.SpellCollisionRadius : 0)) continue;
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), d.Curse.Single("Duration"), "Curse");
            }
        }
    }

    // ---------------------------------------------------------------- Shadow Beast (ultimate): Fang of the Faceless, Shadow Claw
    /// <summary>AreaMelee hit list = Strikes. Per enemy: Damage + knockback (owner aim, KnockbackRules); Ruh Kaan heals Healing per hit.</summary>
    public sealed class FangScript : KitScript
    {
        readonly RuhKaanData d;
        public FangScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FangOfTheFaceless", "FangOfTheFacelessSecond" }; } }
        public override string Mechanism { get { return "AreaMelee hit list (Strikes); Damage, knockback 1/0.25 along the aim, owner heals Healing per hit"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!RuhKaanData.Enemy(target, o.Team)) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (RuhKaanKit.Measured.BeastHealsPerHit) d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "Fang");
            var dir = o.State.Vec("Direction"); if (V2.Len(dir) < 0.1f) dir = ctx.AimOf(o.Owner) ?? d.OwnerToTarget(ctx, o, target.Position);
            d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), dir);
        }
    }

    /// <summary>Projectile. Hit: Damage, pull toward Ruh Kaan, Ruh Kaan heals Healing.</summary>
    public sealed class ShadowClawScript : KitScript
    {
        readonly RuhKaanData d;
        public ShadowClawScript(RuhKaanData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShadowClaw" }; } }
        public override string Mechanism { get { return "Projectile; hit Damage, pull toward Ruh Kaan (KnockbackMinDist), owner heals Healing"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!RuhKaanData.Enemy(target, o.Team)) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (RuhKaanKit.Measured.BeastHealsPerHit) d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "ShadowClaw");
            RuhKaanKit.Pull(ctx, d, o, target, "pull");
        }
    }
}
