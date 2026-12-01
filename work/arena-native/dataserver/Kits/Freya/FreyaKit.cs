// Freya kit scripts on the data-driven host. NOTE: Freya's retail folder is Characters\Ravener (champion type Ravener,
// 1606711539); Characters\Stormcaller holds a different (Arcane/Chaos) kit. Only the bespoke residue lives here: flight
// (Projectile), melee hit lists (Strikes Melee), travel motion (Movement TravelBuff), knockback targets (KnockbackRules incl. the
// BashCombo SpringBuff/ShockVaultBuff owner-buff variants and the StormMace Static variant), buff timing and stat folds come from
// the family components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are marked
// "measured" with the gate that settles them (outputs/Data host - Freya kit gate.json, replay 261124-055058).
//
// Install: FreyaKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Freya
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Ravener.</summary>
    public sealed class FreyaData
    {
        public const string Folder = @"Characters\Ravener";
        public readonly RetailCatalog Cat;
        public readonly RetailType Static, SpringBuff, ShockVaultBuff, ShieldBuff, StormMace, ElectricShield, LightningSpeedBuff, TempestBuff;
        public readonly int ThunderClapAbility, StormMaceAbility, GradualSlow;
        public readonly int ElectricConductionRite, LightningRodRite, ThunderstruckRite, PositiveChargeRite, HammerTimeRite, ThunderBoltRite,
            TempestRite, TorrentRite, SurgeRite, DischargeRite, StaticHammersRite, LightningSpeedRite, ThunderingSpringRite, OverchargeRite;
        public readonly float ConductionShield, ConductionDuration, LightningRodDuration, PositiveChargeFactor, HammerTimeReduction,
            ThunderstruckDuration, ThunderBoltDamage, ThunderBoltDuration, TorrentDamage, SurgeShield, SurgeShieldStatic, SurgeEnergy,
            DischargeDamage, ThunderingSpringDuration, OverchargeDuration, OverchargeRadius, OverchargeShield;
        public readonly int ThunderstruckBuff, HammerTimeSlot;
        public readonly double[] LightningRodShields;
        /// <summary>Stacks of live Static buffs by buff entity id (seeded from the synced Stacks on spawn by StaticScript).</summary>
        public readonly Dictionary<EntityId, int> StaticStacks = new Dictionary<EntityId, int>();

        public FreyaData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Static = T("Static"); SpringBuff = T("SpringBuff"); ShockVaultBuff = T("ShockVaultBuff"); ShieldBuff = T("ElectricShieldSecondary");
            StormMace = T("StormMace"); ElectricShield = T("ElectricShield"); LightningSpeedBuff = T("LightningSpeedBuff"); TempestBuff = T("TempestBuff");
            ThunderClapAbility = T("ThunderClapAbility").Id; StormMaceAbility = T("StormMaceAbility").Id; GradualSlow = ElectricShield.TypeId("BuffType2");
            var ec = T("ElectricConductionUpgrade"); ElectricConductionRite = ec.Id; ConductionShield = ec.Single("ElectricConductionShieldAmount"); ConductionDuration = ec.Single("ElectricConductionDuration");
            var lr = T("LightningRodUpgrade"); LightningRodRite = lr.Id; LightningRodDuration = lr.Single("LightningRodDuration"); LightningRodShields = lr.FloatList("LightningRodShieldAmount");
            var ts = T("ThunderstruckUpgrade"); ThunderstruckRite = ts.Id; ThunderstruckBuff = ts.TypeId("ThunderstruckBuffType"); ThunderstruckDuration = ts.Single("ThunderstruckDuration");
            var pc = T("PositiveChargeUpgrade"); PositiveChargeRite = pc.Id; PositiveChargeFactor = pc.Single("BonusDamageFactor");
            var ht = T("HammerTimeUpgrade"); HammerTimeRite = ht.Id; HammerTimeReduction = ht.Single("CooldownReduction"); HammerTimeSlot = ht.Int("HammerTimeAbilitySlot");
            var tb = T("ThunderBoltUpgrade"); ThunderBoltRite = tb.Id; ThunderBoltDamage = tb.Single("BonusDamage"); ThunderBoltDuration = tb.Single("BonusDuration");
            TempestRite = T("TempestUpgrade").Id;
            var to = T("TorrentUpgrade"); TorrentRite = to.Id; TorrentDamage = to.Single("TorrentBonusDamage");
            var su = T("SurgeUpgrade"); SurgeRite = su.Id; SurgeShield = su.Single("BonusShield"); SurgeShieldStatic = su.Single("BonusShieldStatic"); SurgeEnergy = su.Single("SurgeEnergyReturn");
            var di = T("DischargeUpgrade"); DischargeRite = di.Id; DischargeDamage = di.Single("BonusDamage");
            StaticHammersRite = T("StaticHammersUpgrade").Id; LightningSpeedRite = T("LightningSpeedUpgrade").Id;
            var tsp = T("ThunderingSpringUpgrade"); ThunderingSpringRite = tsp.Id; ThunderingSpringDuration = tsp.Single("BonusDuration");
            var oc = T("OverchargeUpgrade"); OverchargeRite = oc.Id; OverchargeDuration = oc.Single("OverchargeDuration"); OverchargeRadius = oc.Single("OverchargeRadius"); OverchargeShield = oc.Single("OverchargeShieldAmount");
        }

        /// <summary>Measured: EnergyGain and PositiveCharge apply to hits on characters (champions, ArenaDummy), not to objects with Health
        /// (RiteOfBonesObject: Bash deals plain Damage, no energy).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }

        /// <summary>Live Static on the target (any owner; MaxPerOwnerOnTarget 1, one Freya per team in v410).</summary>
        public KitBuffView? StaticOn(IKitContext ctx, EntityId target)
        {
            foreach (var b in ctx.BuffsOn(target)) if (b.TypeId == Static.Id) return b;
            return null;
        }

        /// <summary>PositiveCharge (measured): Freya's damage is multiplied by 1 + BonusDamageFactor while her ElectricShieldSecondary lives.</summary>
        public float Dmg(IKitContext ctx, EntityId owner, float amount)
        {
            if (amount > 0 && ctx.HasRite(owner, PositiveChargeRite) && HasLiveBuff(ctx, owner, ShieldBuff.Id)) amount *= 1 + PositiveChargeFactor;
            return amount;
        }

        public void Damage(IKitContext ctx, KitObject o, CharacterView target, float amount, string note = null)
        {
            if (amount <= 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target.Id, Amount = IsCharacter(target) ? Dmg(ctx, o.Owner, amount) : amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }

        public void Energy(IKitContext ctx, KitObject o, float amount, CharacterView? target = null)
        {
            if (target.HasValue && !IsCharacter(target.Value)) return;
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id });
        }

        /// <summary>Static application (measured): a new Static replaces the live one and carries Stacks = live Stacks + 1
        /// (Amount = Stacks; the host writes it to the synced Stacks state). Duration = Static.Duration.</summary>
        public void ApplyStatic(IKitContext ctx, KitObject o, EntityId target)
        {
            int stacks = 1;
            var live = StaticOn(ctx, target);
            if (live.HasValue) { int s; stacks = (StaticStacks.TryGetValue(live.Value.Id, out s) ? s : 1) + 1; int max = Static.Int("MaxStacks"); if (max > 0) stacks = Math.Min(stacks, max); }
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = Static.Id, Amount = stacks, Cause = o.Id, AbilityType = o.AbilityType, Note = "Static" });
        }

        public void ConsumeStatic(IKitContext ctx, KitObject o, EntityId target)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = Static.Id, Cause = o.Id, Note = "consumed" });
        }

        /// <summary>ElectricShieldSecondary on <paramref name="target"/> with a shield amount owned by the applier.</summary>
        public void ShieldBuffOn(IKitContext ctx, KitObject o, EntityId target, float amount, float duration, string note, bool buff = true)
        {
            if (buff) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = ShieldBuff.Id, Duration = duration, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = target, Amount = amount, Duration = duration > 0 ? duration : ShieldBuff.Single("Duration"), Cause = o.Id, Note = note });
        }

        /// <summary>Knockback by KnockbackRules (variants included). <paramref name="dir"/> is the push direction the host would use.</summary>
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = s.Duration,
                Position = target.Position + d * s.Range, Direction = d, Amount = s.Range, Cause = o.Id, AbilityType = o.AbilityType, Note = s.Condition });
        }

        public Vector2 OwnerToTarget(IKitContext ctx, KitObject o, CharacterView target)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            var v = target.Position - p; return V2.Len(v) > 1e-3f ? v : ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
        }
    }

    public static class FreyaKit
    {
        public static FreyaData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears the per-target ledgers so state never leaks between matches/drills that reuse entity ids. Replay gates never call it.</summary>
        public static void Reset() { if (Data != null) Data.StaticStacks.Clear(); }

        /// <summary>Measured switches (settled by FreyaGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Bash family: the owner's SpringBuff/ShockVaultBuff is consumed only when the swing hits an enemy (else it lives on).</summary>
            public static bool EmpowerConsumedOnlyOnHit = true;
            /// <summary>Bash family on a Static target deals Static.BonusDamage (2) more (measured: 12 = 10 + 2, 13.8 = 12 x 1.15). Static is not consumed.</summary>
            public static bool BashStaticBonus = true;
            /// <summary>Melee knockbacks push along the owner AimDirection (KnockbackRules PushFrom.OwnerAim) instead of owner -> target.</summary>
            public static bool MeleePushAlongAim = true;
            /// <summary>ElectricShield pull distance/duration from the post-move gap (OnMoved) instead of the pre-move gap at the trigger.</summary>
            public static bool PullFromPostMovePoses = true;
            /// <summary>ThunderClap lands when age >= Duration at this tick's clock (no one-frame look-ahead).</summary>
            public static bool ClapLookAhead = false;
            /// <summary>LightningStrikeLeap hits on its removal tick (PreWait + Duration + PostWait), not at PreWait + Duration.</summary>
            public static bool UltimateHitsOnRemoval = true;
            /// <summary>ElectricShield trigger re-applies Static (with stacks) on the attacker.</summary>
            public static bool ShieldTriggerAppliesStatic = true;
            /// <summary>ChargedStrike: ShieldAmountStatic is added for a Static target (else only ShieldAmount once per cast).</summary>
            public static bool ChargedStrikeStaticShield = true;
            /// <summary>ElectricShield pull (measured on 13 v410 pulls): distance = PullFraction x gap (|TP-P0|/gap median 0.698), Duration = PullBase + PullPerMetre x gap (13/13 within 5 ms; = 0.045 + 0.1285 x pulled distance), both capped by KnockbackRange 6 / KnockbackDuration 0.7.</summary>
            public static float PullFraction = 0.7f, PullBase = 0.045f, PullPerMetre = 0.09f;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new FreyaData(cat);
            Scripts.AddRange(new KitScript[] {
                new BashScript(Data), new ChargedStrikeScript(Data), new StormMaceScript(Data), new StormMaceKnockbackScript(Data),
                new ThunderClapScript(Data), new ThunderSlamScript(Data), new LightningStrikeLeapScript(Data), new SpringScript(Data),
                new ElectricShieldScript(Data), new StaticScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Bash combo (Bash, BashSecond, BashCombo, BashComboSecond, BashComboThird)
    /// <summary>Melee hit list = Strikes Melee component. Bespoke: empowerment by the owner's SpringBuff / ShockVaultBuff (constants
    /// SpringBuff, ShockVaultBuff): +buff.BonusDamage, the buff's knockback (KnockbackRules owner-buff variant), ShockVaultBuff also applies
    /// its BuffType (GradualSlow, BuffDuration) and BuffType2 (Static); the buff is consumed. ElectricConduction rite: consuming grants
    /// ElectricShieldSecondary + ElectricConductionShieldAmount. BashComboThird's own knockback (IsFinalComboStrike) is data.
    /// Discharge / StaticHammers / LightningSpeed (no v410 evidence): Discharge +BonusDamage on the final strike vs Static.</summary>
    public sealed class BashScript : KitScript
    {
        readonly FreyaData d;
        public BashScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Bash", "BashSecond", "BashCombo", "BashComboSecond", "BashComboThird" }; } }
        public override string Mechanism { get { return "Melee hit list (Strikes); hit Damage+EnergyGain; owner SpringBuff/ShockVaultBuff: +BonusDamage, buff knockback, ShockVault slow+Static, consumed; ElectricConduction shield"; } }

        RetailType Empower(IKitContext ctx, KitObject o)
        {
            foreach (var n in new[] { "ShockVaultBuff", "SpringBuff" })
            {
                var b = o.Type.TypeRef(n);
                if (b != null && d.HasLiveBuff(ctx, o.Owner, b.Id)) return b;
            }
            return null;
        }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var e = Empower(ctx, o);
            o.Scratch["empower"] = e;
            if (e != null && !FreyaKit.Measured.EmpowerConsumedOnlyOnHit) Consume(ctx, o, e);
        }
        void Consume(IKitContext ctx, KitObject o, RetailType e)
        {
            if (o.Get("consumed", false)) return;
            o.Scratch["consumed"] = true;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = e.Id, Cause = o.Id, Note = "consumed" });
            if (ctx.HasRite(o.Owner, d.ElectricConductionRite))
                d.ShieldBuffOn(ctx, o, o.Owner, d.ConductionShield, d.ConductionDuration, "ElectricConduction");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var e = o.Get<RetailType>("empower", null);
            var st = d.StaticOn(ctx, target.Id);
            float dmg = o.Type.Single("Damage");
            if (e != null && !o.Get("consumed", false)) dmg += e.Single("BonusDamage");
            if (FreyaKit.Measured.BashStaticBonus && st.HasValue) dmg += d.Static.Single("BonusDamage");
            if (o.Type.Bool("IsFinalComboStrike") && st.HasValue && ctx.HasRite(o.Owner, d.DischargeRite)) dmg += d.DischargeDamage;
            d.Damage(ctx, o, target, dmg);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            bool emp = e != null && !o.Get("consumed", false);
            var spec = KnockbackRules.ForHit(o.Type, b => emp && b.Id == e.Id, null);
            if (spec != null) d.Knockback(ctx, o, target, spec, FreyaKit.Measured.MeleePushAlongAim && ctx.AimOf(o.Owner).HasValue ? ctx.AimOf(o.Owner).Value : d.OwnerToTarget(ctx, o, target));
            if (emp)
            {
                int slow = e.TypeId("BuffType"), stat = e.TypeId("BuffType2");
                if (slow != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target.Id, TypeId = slow, Duration = e.Single("BuffDuration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "ShockVault" });
                if (stat == d.Static.Id) d.ApplyStatic(ctx, o, target.Id);
                Consume(ctx, o, e);
            }
        }
    }

    // ---------------------------------------------------------------- Charged Strike (EX Bash)
    /// <summary>AreaMelee (Angle 170, Radius 2.7) hit list = Strikes. Bespoke (measured): every enemy hit takes Damage and adds ShieldAmount
    /// to the owner's shield, a Static target adds ShieldAmountStatic more and its Static is consumed; one ElectricShieldSecondary (BuffType)
    /// carries the sum (2 targets, 2 Static = 56). Surge (no v410 evidence): +BonusShield/BonusShieldStatic per target, SurgeEnergyReturn.</summary>
    public sealed class ChargedStrikeScript : KitScript
    {
        readonly FreyaData d;
        public ChargedStrikeScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ChargedStrike" }; } }
        public override string Mechanism { get { return "AreaMelee hit list (Strikes); per enemy: Damage, owner shield +ShieldAmount (+ShieldAmountStatic and Static consumed vs Static); one ElectricShieldSecondary"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool surge = ctx.HasRite(o.Owner, d.SurgeRite);
            bool st = d.StaticOn(ctx, target.Id).HasValue;
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            float shield = o.Type.Single("ShieldAmount") + (surge ? d.SurgeShield : 0);
            if (FreyaKit.Measured.ChargedStrikeStaticShield && st) { shield += o.Type.Single("ShieldAmountStatic") + (surge ? d.SurgeShieldStatic : 0); d.ConsumeStatic(ctx, o, target.Id); }
            bool first = !o.Get("shielded", false); o.Scratch["shielded"] = true;
            d.ShieldBuffOn(ctx, o, o.Owner, shield, 0, "ChargedStrike", first);
            if (surge && first) d.Energy(ctx, o, d.SurgeEnergy);
        }
    }

    // ---------------------------------------------------------------- Storm Mace
    /// <summary>Projectile component flight. Bespoke Static interaction: on a Static target the Static is consumed and the knockback is
    /// the KnockbackRules Static variant (KnockbackTypeStatic StormMaceKnockback, RangeStatic 4.8, DurationStatic 0.4); otherwise the base
    /// knockback (0.5 / 0.15) and Static is applied (BuffType). Damage + EnergyGain always; ThunderBolt +BonusDamage vs Static;
    /// Tempest grants TempestBuff (no v410 evidence).</summary>
    public sealed class StormMaceScript : KitScript
    {
        readonly FreyaData d;
        public StormMaceScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "StormMace" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage+EnergyGain; Static target: consume Static, StormMaceKnockback 4.8/0.4 (variant); else knockback 0.5/0.15 + apply Static"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool st = d.StaticOn(ctx, target.Id).HasValue;
            d.Damage(ctx, o, target, o.Type.Single("Damage") + (st && ctx.HasRite(o.Owner, d.ThunderBoltRite) ? d.ThunderBoltDamage : 0));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            var spec = KnockbackRules.ForHit(o.Type, null, b => st && b.Id == d.Static.Id);
            d.Knockback(ctx, o, target, spec, o.State.Vec("Direction"));
            if (st) d.ConsumeStatic(ctx, o, target.Id); else d.ApplyStatic(ctx, o, target.Id);
            if (ctx.HasRite(o.Owner, d.TempestRite)) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = d.TempestBuff.Id, Cause = o.Id, Note = "Tempest (unverified)" });
        }
    }

    /// <summary>KnockbackWallEffect: Movement moves it and detects the wall. Bespoke: on a wall stop the target gets StormMace.WallCollisionBuffType
    /// (Incapacitate) for WallCollisionBuffDuration (+ThunderBolt BonusDuration) on the removal tick.</summary>
    public sealed class StormMaceKnockbackScript : KitScript
    {
        readonly FreyaData d;
        public StormMaceKnockbackScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "StormMaceKnockback" }; } }
        public override string Mechanism { get { return "KnockbackWallEffect (Movement); removal by wall: Incapacitate WallCollisionBuffDuration (+ThunderBolt)"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != "Wall") return;
            float dur = d.StormMace.Single("WallCollisionBuffDuration") + (ctx.HasRite(o.Owner, d.ThunderBoltRite) ? d.ThunderBoltDuration : 0);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Target, TypeId = d.StormMace.TypeId("WallCollisionBuffType"), Duration = dur, Cause = o.Id, AbilityType = o.AbilityType, Note = "wall" });
        }
    }

    // ---------------------------------------------------------------- Thunderclap (ThunderClap, RollingThunderClap)
    /// <summary>TravelBuff hop (Movement; MaxRange 0 = in place, RollingThunderClap MaxRange 1.75). Bespoke landing at age >= Duration
    /// (measured, no look-ahead): enemies within Radius of the owner: Damage (+BonusDamage vs Static, +Torrent), EnergyGain each, knockback
    /// owner->target (KnockbackRules), Static re-applied with stacks; LightningRod: ElectricShieldSecondary + sum of LightningRodShieldAmount[i].</summary>
    public class ThunderClapScript : KitScript
    {
        protected readonly FreyaData d;
        public ThunderClapScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ThunderClap", "RollingThunderClap" }; } }
        public override string Mechanism { get { return "TravelBuff hop; landing at Duration: Radius hit Damage(+BonusDamage vs Static)+EnergyGain, knockback, Static stacks; LightningRod shield per hit"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            int age = ctx.NowMillis - o.SpawnMillis + (FreyaKit.Measured.ClapLookAhead ? ctx.FrameMillis : 0);
            if (age < dur * 1000 - 0.5f) return;
            o.Scratch["landed"] = true;
            Land(ctx, o);
        }
        protected virtual bool InArea(KitObject o, Vector2 owner, CharacterView c) { return V2.Dist(c.Position, owner) <= o.Type.Single("Radius") + c.SpellCollisionRadius; }
        protected void Land(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            int hits = 0;
            var spec = KnockbackRules.For(o.Type);
            foreach (var c in ctx.Characters)
            {
                if (!FreyaData.Enemy(c, o.Team) || !InArea(o, p, c)) continue;
                bool st = d.StaticOn(ctx, c.Id).HasValue;
                d.Damage(ctx, o, c, o.Type.Single("Damage") + (st ? o.Type.Single("BonusDamage") : 0) + (ctx.HasRite(o.Owner, d.TorrentRite) ? d.TorrentDamage : 0));
                d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
                d.Knockback(ctx, o, c, spec, d.OwnerToTarget(ctx, o, c));
                d.ApplyStatic(ctx, o, c.Id);
                int slow = o.Type.TypeId("BuffTypeSlow");
                if (slow != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = slow, Duration = o.Type.Single("BuffDuration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "slow" });
                hits++;
            }
            if (hits > 0 && ctx.HasRite(o.Owner, d.LightningRodRite))
            {
                float sh = 0; var l = d.LightningRodShields;
                for (int i = 0; i < hits; i++) sh += (float)l[Math.Min(i, l.Length - 1)];
                d.ShieldBuffOn(ctx, o, o.Owner, sh, d.LightningRodDuration, "LightningRod");
            }
        }
    }

    /// <summary>ThunderSlam (EX Thunderclap): the same landing, area = Radius around the owner plus the line owner -> owner + Direction*SlamRange
    /// with SlamRadius; adds BuffTypeSlow (GradualSlow, BuffDuration). 2 v410 casts, no enemy inside.</summary>
    public sealed class ThunderSlamScript : ThunderClapScript
    {
        public ThunderSlamScript(FreyaData d) : base(d) { }
        public override string[] Types { get { return new[] { "ThunderSlam" }; } }
        public override string Mechanism { get { return "TravelBuff hop; landing: Radius + forward line SlamRange/SlamRadius: Damage(+BonusDamage vs Static), slow, knockback, Static"; } }
        protected override bool InArea(KitObject o, Vector2 owner, CharacterView c)
        {
            if (base.InArea(o, owner, c)) return true;
            var dir = V2.Norm(o.State.Vec("Direction"));
            return RetailGeometry.ThickLine(c.Position, c.SpellCollisionRadius, owner, owner + dir * o.Type.Single("SlamRange"), o.Type.Single("SlamRadius"), false);
        }
    }

    // ---------------------------------------------------------------- Lightning Strike (ultimate)
    /// <summary>TravelBuff leap (Movement: PreWait 0.1, Duration 0.3, PostWait 0.6). Bespoke landing on the removal tick (measured): enemies
    /// within Radius 3: Damage 45 (+BonusDamage 15 vs Static), knockback owner->target (1 / 0.2), Static re-applied with stacks;
    /// Thunderstruck: ThunderstruckBuffType (Stun) for ThunderstruckDuration.</summary>
    public sealed class LightningStrikeLeapScript : KitScript
    {
        readonly FreyaData d;
        public LightningStrikeLeapScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "LightningStrikeLeap" }; } }
        public override string Mechanism { get { return "TravelBuff leap; landing (removal tick): Radius hit Damage(+BonusDamage vs Static), knockback, Static stacks; Thunderstruck stun"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (FreyaKit.Measured.UltimateHitsOnRemoval || o.Get("landed", false)) return;
            float at = o.Type.Single("PreWaitTime") + o.State.Float("Duration", o.Type.Single("Duration"));
            if (ctx.NowMillis - o.SpawnMillis < at * 1000 - 0.5f) return;
            o.Scratch["landed"] = true; Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!FreyaKit.Measured.UltimateHitsOnRemoval || reason == "Interrupted" || reason == "Replaced") return;
            Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var spec = KnockbackRules.For(o.Type);
            bool ts = ctx.HasRite(o.Owner, d.ThunderstruckRite);
            foreach (var c in ctx.Characters)
            {
                if (!FreyaData.Enemy(c, o.Team) || V2.Dist(c.Position, p) > o.Type.Single("Radius") + c.SpellCollisionRadius) continue;
                bool st = d.StaticOn(ctx, c.Id).HasValue;
                d.Damage(ctx, o, c, o.Type.Single("Damage") + (st ? o.Type.Single("BonusDamage") : 0));
                d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
                d.Knockback(ctx, o, c, spec, c.Position - p);
                d.ApplyStatic(ctx, o, c.Id);
                if (ts) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = d.ThunderstruckBuff, Duration = d.ThunderstruckDuration, Cause = o.Id, AbilityType = o.AbilityType, Note = "Thunderstruck" });
            }
        }
    }

    // ---------------------------------------------------------------- Spring / Shock Vault
    /// <summary>TravelBuff leap (Movement). Bespoke: on landing (removal, not interrupted) the owner gets HasteType (SpringBuff /
    /// ShockVaultBuff) for HasteDuration (+ThunderingSpring BonusDuration); the haste ramp (MaxHaste, decaying) is the Effects fold;
    /// LightningSpeed adds LightningSpeedBuff (no v410 evidence). The buff is consumed by the Bash script.</summary>
    public sealed class SpringScript : KitScript
    {
        readonly FreyaData d;
        public SpringScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Spring", "SpringExtended", "ShockVault" }; } }
        public override string Mechanism { get { return "TravelBuff leap; landing: HasteType (SpringBuff/ShockVaultBuff) on the owner for HasteDuration; LightningSpeed rite buff"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted" || reason == "Replaced") return;
            int haste = o.Type.TypeId("HasteType");
            float dur = o.Type.Single("HasteDuration") + (o.Type.Name == "SpringExtended" && ctx.HasRite(o.Owner, d.ThunderingSpringRite) ? d.ThunderingSpringDuration : 0);
            if (haste != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = haste, Duration = dur, Cause = o.Id, AbilityType = o.AbilityType, Note = "landing" });
            if (ctx.HasRite(o.Owner, d.LightningSpeedRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = d.LightningSpeedBuff.Id, Cause = o.Id, AbilityType = o.AbilityType, Note = "LightningSpeed (unverified)" });
        }
    }

    // ---------------------------------------------------------------- Electric Shield
    /// <summary>BuffLinkEffect / Trance on an ally (or Freya) for Duration. The host negates enemy hits on the protected target and reports each
    /// one through OnHit(attacker). Bespoke: the first hit per attacker triggers (repeats are only negated): protected target gets
    /// ElectricShieldSecondary + ShieldAmount[n-1] (n = distinct attackers so far), owner gains EnergyGain, the attacker is pulled toward the
    /// protected target (measured: PullFraction of the gap, Duration PullBase + PullPerMetre x gap, KnockbackRules marks it bespoke), gets
    /// BuffType2 (GradualSlow, BuffDuration) and Static; HammerTime: first trigger reduces slot HammerTimeAbilitySlot (Thunderclap) cooldown.</summary>
    public sealed class ElectricShieldScript : KitScript
    {
        readonly FreyaData d;
        public ElectricShieldScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ElectricShield" }; } }
        public override string Mechanism { get { return "Trance shield; first negated hit per attacker: ESS ShieldAmount[n-1] on the protected, EnergyGain, pull + GradualSlow + Static on the attacker; HammerTime cooldown"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit) { OnHit(ctx, o, attacker, hit.At); }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView attacker, Vector2 at)
        {
            if (attacker.Team == o.Team) return;
            var seen = o.Get<HashSet<EntityId>>("attackers", null); if (seen == null) o.Scratch["attackers"] = seen = new HashSet<EntityId>();
            if (!seen.Add(attacker.Id)) return;
            var amounts = o.Type.FloatList("ShieldAmount");
            float sh = amounts.Length == 0 ? 0 : (float)amounts[Math.Min(seen.Count, amounts.Length) - 1];
            var prot = o.Target.IsNone ? o.Owner : o.Target;
            d.ShieldBuffOn(ctx, o, prot, sh, 0, "ElectricShield");
            d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (seen.Count == 1 && ctx.HasRite(o.Owner, d.HammerTimeRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Target = o.Owner, TypeId = d.ThunderClapAbility, Amount = d.HammerTimeReduction, Note = "HammerTime" });
            if (attacker.IsDead) return;   // measured: retaliation lands on a dashing (IsUnHitable) MoltenFist attacker too
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = attacker.Id, TypeId = o.Type.TypeId("BuffType2"), Duration = o.Type.Single("BuffDuration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "slow" });
            if (FreyaKit.Measured.ShieldTriggerAppliesStatic) d.ApplyStatic(ctx, o, attacker.Id);
            if (FreyaKit.Measured.PullFromPostMovePoses) { var pend = o.Get<List<EntityId>>("pull", null); if (pend == null) o.Scratch["pull"] = pend = new List<EntityId>(); pend.Add(attacker.Id); }
            else { Vector2 c; if (ctx.TryPosition(prot, out c)) Pull(ctx, o, attacker.Id, attacker.Position, c); }
        }
        /// <summary>The pull is sized from this tick's post-move poses (measured: the Duration rule fits 16/16 on post-move gaps).</summary>
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            var pend = o.Get<List<EntityId>>("pull", null); if (pend == null || pend.Count == 0) return;
            var prot = o.Target.IsNone ? o.Owner : o.Target;
            Vector2 c, a;
            foreach (var id in pend) if (ctx.TryPosition(prot, out c) && ctx.TryPosition(id, out a)) Pull(ctx, o, id, a, c);
            pend.Clear();
        }
        void Pull(IKitContext ctx, KitObject o, EntityId attacker, Vector2 from, Vector2 to)
        {
            var gap = to - from; float g = V2.Len(gap);
            float dist = Math.Min(o.Type.Single("KnockbackRange"), g * FreyaKit.Measured.PullFraction), dur = Math.Min(o.Type.Single("KnockbackDuration"), FreyaKit.Measured.PullBase + g * FreyaKit.Measured.PullPerMetre);
            var dir = g > 1e-3f ? gap / g : new Vector2(1, 0);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = attacker, TypeId = o.Type.TypeId("KnockbackType"), Duration = dur,
                Position = from + dir * dist, Direction = dir, Amount = dist, Cause = o.Id, AbilityType = o.AbilityType, Note = "pull" });
        }
    }

    // ---------------------------------------------------------------- Static
    /// <summary>Static debuff (Duration 3, MaxPerOwnerOnTarget 1). Its gameplay is read by the appliers (bonus damage, StormMace variant,
    /// ChargedStrike shield). Bespoke bookkeeping only: Stacks (synced) is mirrored for the next application (live Stacks + 1).</summary>
    public sealed class StaticScript : KitScript
    {
        readonly FreyaData d;
        public StaticScript(FreyaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Static" }; } }
        public override string Mechanism { get { return "Debuff read by the appliers; Stacks mirrored (re-application = live Stacks + 1)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { d.StaticStacks[o.Id] = Math.Max(1, o.State.Int("Stacks", 1)); }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { d.StaticStacks.Remove(o.Id); }
    }
}
