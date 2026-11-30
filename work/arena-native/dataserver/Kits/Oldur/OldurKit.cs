// Oldur kit scripts on the data-driven host. NOTE: Oldur's retail folder is Characters\Herald (champion type Herald, 1908945514).
// No v410 recording has a Herald; evidence is the v409 replays (gameplay identical to v410, only SharedSeason* types differ), gated by
// Kits/Oldur/OldurGate.cs (outputs/Data host - Oldur kit gate.json). Only the bespoke residue lives here: flights (Projectile), throw
// flight times (Strikes Throw), travel motion (Movement TravelBuff/Dash), knockback specs (KnockbackRules) and buff timing come from
// the family components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are in OldurKit.Measured.
//
// Install: OldurKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Oldur
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Herald.</summary>
    public sealed class OldurData
    {
        public const string Folder = @"Characters\Herald";
        public readonly RetailCatalog Cat;
        public readonly RetailType SandsOfTimeBuff, RejuvenateBuff, SandStormBuff, StoneGlassDebuff, SandsOfTime, ChronoBolt;
        public readonly int GradualSlow, Petrify, Stun;
        public readonly int SharedFateRite, DehydrationRite, RewindRite, RenewRite, RecreateRite, ChronoShiftRite, SandStormRite, TimeWalkerRite,
            DrainRite, StolenPowerRite, SandTombRite, SandStruckRite, EarthBombRite, ReversalRite, EternalDunesRite, TemporalStrikeRite, PassageOfTimeRite;
        public readonly float RenewFactor, RenewMax, DehydrationReduction,SharedFateDamage, SharedFateRadius, EarthBombDamage, PassageOfTimeDamage, PassageOfTimeDuration, SandTombDuration, RecreateShield, RecreateDuration;
        public readonly int SandTombDebuff, PassageOfTimeBuff, RecreateBuff;

        public OldurData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            SandsOfTimeBuff = T("SandsOfTimeBuff"); RejuvenateBuff = T("RejuvenateBuff"); SandStormBuff = T("SandStormBuff"); StoneGlassDebuff = T("StoneGlassDebuff");
            SandsOfTime = T("SandsOfTime"); ChronoBolt = T("ChronoBolt");
            GradualSlow = T("Quicksand").TypeId("BuffType"); Petrify = StoneGlassDebuff.TypeId("BuffType"); Stun = T("TimeTravelFly").TypeId("BuffType");
            var sf = T("SharedFateUpgrade"); SharedFateRite = sf.Id; SharedFateDamage = sf.Single("BonusDamage"); SharedFateRadius = sf.Single("SharedFateRadius");
            var dh = T("DehydrationNewUpgrade"); DehydrationRite = dh.Id; DehydrationReduction = dh.Single("IncomingHealingReduction"); RewindRite = T("RewindUpgrade").Id;
            var rn = T("RenewUpgrade"); RenewRite = rn.Id; RenewFactor = rn.Single("HealFactor"); RenewMax = rn.Single("MaxHealing");
            var rc = T("RecreateUpgrade"); RecreateRite = rc.Id; RecreateShield = rc.Single("RecreateShieldAmount"); RecreateDuration = rc.Single("RecreateDuration"); RecreateBuff = rc.TypeId("RecreateBuffType");
            ChronoShiftRite = T("ChronoShiftUpgrade").Id; SandStormRite = T("SandStormNewUpgrade").Id; TimeWalkerRite = T("TimeWalkerNewUpgrade").Id;
            DrainRite = T("DrainNewUpgrade").Id; StolenPowerRite = T("StolenPowerUpgrade").Id;
            var st = T("SandTombUpgrade"); SandTombRite = st.Id; SandTombDebuff = st.TypeId("SandTombDebuff"); SandTombDuration = st.Single("SandTombDuration");
            SandStruckRite = T("SandStruckUpgrade").Id;
            var eb = T("EarthBombUpgrade"); EarthBombRite = eb.Id; EarthBombDamage = eb.Single("BonusDamage");
            ReversalRite = T("ReversalUpgrade").Id; EternalDunesRite = T("EternalDunesUpgrade").Id; TemporalStrikeRite = T("TemporalStrikeUpgrade").Id;
            var pt = T("PassageOfTimeNewUpgrade"); PassageOfTimeRite = pt.Id; PassageOfTimeDamage = pt.Single("BonusDamage"); PassageOfTimeDuration = pt.Single("BuffDuration"); PassageOfTimeBuff = pt.TypeId("BuffType");
        }

        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }
        public bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        /// <summary>Live buff of <paramref name="typeId"/> on target applied by <paramref name="owner"/> (MaxPerOwnerOnTarget 1 buffs).</summary>
        public bool HasOwnBuff(IKitContext ctx, EntityId target, int typeId, EntityId owner) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId && b.Owner == owner); }
        /// <summary>Dehydration (measured): heals on a character holding a SandsOfTimeBuff whose owner has the rite are reduced by IncomingHealingReduction.</summary>
        public float HealFactor(IKitContext ctx, EntityId target)
        {
            foreach (var b in ctx.BuffsOn(target)) if (b.TypeId == SandsOfTimeBuff.Id && ctx.HasRite(b.Owner, DehydrationRite)) return 1 - DehydrationReduction;
            return 1;
        }
        /// <summary>Champions and ArenaDummy count as characters (energy); other objects with Health (rite objects) do not.</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy")); }

        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            amount *= HealFactor(ctx, target);
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id });
        }
        /// <summary>Energy that scales with the heal actually done (measured: Rejuvenating Sands / Shifting Sands give EnergyGain x effective heal /
        /// nominal heal; 0 on a full-health ally). Note "ScaleByHealed" (Poloma convention): Amount = EnergyGain, Duration = nominal heal,
        /// Subject = healed character; the host scales by the effective heal of this object on Subject this tick. ":cap" = the per-object total is
        /// capped at Amount (once per cast).</summary>
        public void EnergyForHeal(IKitContext ctx, KitObject o, EntityId healed, float energy, float nominalHeal, bool capPerCast)
        {
            if (energy > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = energy, Duration = nominalHeal, Subject = healed, Cause = o.Id, Note = capPerCast ? "ScaleByHealed:cap" : "ScaleByHealed" });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration, string note = null)
        {
            if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Consume(IKitContext ctx, KitObject o, EntityId target, int type, string note = "consumed")
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = type, Cause = o.Id, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, EntityId target, Vector2 targetPos, KnockbackSpec s, Vector2 dir, string note = null)
        {
            if (s == null || s.Type == null || s.Range <= 0) return;
            var d = V2.Len(dir) > 1e-4f ? V2.Norm(dir) : new Vector2(1, 0);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target, TypeId = s.Type.Id, Duration = s.Duration,
                Position = targetPos + d * s.Range, Direction = d, Amount = s.Range, Cause = o.Id, AbilityType = o.AbilityType, Note = note ?? s.Condition });
        }
        /// <summary>Plain knockback from the source's own constants (KnockbackType/Range/Duration).</summary>
        public void Knockback(IKitContext ctx, KitObject o, EntityId target, Vector2 targetPos, RetailType src, Vector2 dir, string note = null)
        {
            float r = src.Single("KnockbackRange"); int kt = src.TypeId("KnockbackType");
            if (r <= 0 || kt == 0) return;
            var d = V2.Len(dir) > 1e-4f ? V2.Norm(dir) : new Vector2(1, 0);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target, TypeId = kt, Duration = src.Single("KnockbackDuration"),
                Position = targetPos + d * r, Direction = d, Amount = r, Cause = o.Id, AbilityType = o.AbilityType, Note = note ?? src.Name });
        }
        /// <summary>Post-move pose when the host has it (OnRemoved / OnMoved), else the tick's pre-move pose.</summary>
        public static Vector2 Pose(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }
    }

    public static class OldurKit
    {
        public static OldurData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by OldurGate on the v409 replays; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Sands of Time debuff detonates (Damage) when it ends by Duration.</summary>
            public static bool BombOnExpiry = true;
            /// <summary>A consumption of the Sands of Time debuff (Chrono Bolt, Quicksand, Temporal Strike) detonates it at once.</summary>
            public static bool BombOnConsume = true;
            /// <summary>Area hits use the target's SpellCollisionRadius (edge contact) instead of centre-in-radius.</summary>
            public static bool AreaAddsTargetRadius = true;
            /// <summary>Rejuvenating Sands grants its EnergyGain once per cast (not per ally healed); only when it heals someone.</summary>
            public static bool RejuvEnergyOncePerCast = true;
            /// <summary>Time Travel stuns on its removal tick (PreWait + Duration + PostWait), not at PreWait + Duration.</summary>
            public static bool TimeTravelHitsOnRemoval = false;
            /// <summary>Temporal Strike melee lands after ImpactDelay (ticks counted on the world clock).</summary>
            public static bool TemporalImpactAtDelay = true;
            /// <summary>A Sands of Time hit on a target that already holds this owner's SandsOfTimeBuff spawns no new buff (MaxPerOwnerOnTarget 1, kept).</summary>
            public static bool BombNotRefreshedBySameOwner = true;
            /// <summary>Quicksand recast (Sand Struck) deals this fraction of Damage and EnergyGain (measured 9 of 18, 2.5 of 5 per target).</summary>
            public static float RecastFactor = 0.5f;
            /// <summary>Shifting Sands only detonates (consumes) Sands of Time on enemies it passes; its Damage 8 / Slow are not applied (measured).</summary>
            public static bool ShiftingSandsOnlyDetonates = true;
            /// <summary>Stone Glass strikes on the first tick after its spawn, centred at Position + Direction x Offset.</summary>
            public static bool StoneGlassNextTick = true;
            /// <summary>Shifting Sands contact: owner post-move pose within Radius (+ target SpellCollisionRadius when set); Sweep also tests the segment from the previous pose.</summary>
            public static bool ShiftingSandsAddsTargetRadius = false, ShiftingSandsSweep = false;
            /// <summary>Renew: Rejuvenate end heal + min(MaxHealing, HealFactor x BonusHealing). Off: the gate cannot reproduce BonusHealing from Health rises (RejuvenateBuff heal 132/273 off vs 85/273 on), rule open.</summary>
            public static bool RenewBonus = false;
            /// <summary>Knockback directions: Stone Glass along the cast Direction (else centre -> target); Temporal Strike owner -> target (else Direction).</summary>
            public static bool StoneGlassPushAlongAim = true, TemporalPushFromOwner = true;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new OldurData(cat);
            Scripts.AddRange(new KitScript[] {
                new SandsOfTimeScript(Data), new SandsOfTimeBuffScript(Data), new RejuvenatingSandsScript(Data), new RejuvenateBuffScript(Data),
                new QuicksandScript(Data), new ShiftingSandsScript(Data), new StoneGlassScript(Data), new StoneGlassDebuffScript(Data),
                new TemporalStrikeScript(Data), new TimeTravelFlyScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Sands of Time / Chrono Bolt (projectiles)
    /// <summary>Projectile flight = Projectile component. Bespoke on an enemy hit: Damage (+SandStorm BonusDamage when the shot carries the
    /// SandStorm state), EnergyGain, BuffType (SandsOfTimeBuff) on the target; Chrono Bolt (EX) consumes the target's SandsOfTimeBuff
    /// (BuffTypeConsume) and knocks back along its Direction (KnockbackRange/Duration). SandStorm shots also knock back (SandStormBuff
    /// KnockbackRange/Duration) and snare (SnareType, SnareDuration); the owner's SandStormBuff is spent by the shot.</summary>
    public sealed class SandsOfTimeScript : KitScript
    {
        readonly OldurData d;
        public SandsOfTimeScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SandsOfTime", "ChronoBolt" }; } }
        public override string Mechanism { get { return "Projectile flight; enemy hit: Damage(+SandStorm)+EnergyGain, SandsOfTimeBuff (M1) / consume it + knockback (Chrono Bolt); SandStorm knockback + snare"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool storm = o.State.Bool("SandStorm");
            float dmg = o.Type.Single("Damage") + (storm ? d.SandStormBuff.Single("BonusDamage") : 0);
            d.Damage(ctx, o, target.Id, dmg);
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            var dir = o.State.Vec("Direction");
            int consume = o.Type.TypeId("BuffTypeConsume");
            if (consume != 0 && d.HasLiveBuff(ctx, target.Id, consume)) d.Consume(ctx, o, target.Id, consume);
            int buff = o.Type.TypeId("BuffType");
            if (buff == d.SandsOfTimeBuff.Id && !(OldurKit.Measured.BombNotRefreshedBySameOwner && d.HasOwnBuff(ctx, target.Id, buff, o.Owner))) d.Buff(ctx, o, target.Id, buff, 0, "SandsOfTime");
            if (o.Type.Single("KnockbackRange") > 0) d.Knockback(ctx, o, target.Id, target.Position, o.Type, dir);
            if (storm)
            {
                d.Knockback(ctx, o, target.Id, target.Position, d.SandStormBuff, dir, "SandStorm");
                d.Buff(ctx, o, target.Id, d.SandStormBuff.TypeId("SnareType"), d.SandStormBuff.Single("SnareDuration"), "SandStorm snare");
            }
        }
    }

    /// <summary>Sands of Time debuff (Duration 3.5): detonates for its Damage when it ends by Duration (measured) or is consumed (measured);
    /// EarthBomb (UpgradeTimeBurst) +BonusDamage; SharedFate: enemies within SharedFateRadius of the holder take Damage + BonusDamage too.</summary>
    public sealed class SandsOfTimeBuffScript : KitScript
    {
        readonly OldurData d;
        public SandsOfTimeBuffScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SandsOfTimeBuff" }; } }
        public override string Mechanism { get { return "Debuff; on Duration end or consumption: Damage (+EarthBomb) on the holder, SharedFate splash"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            bool expiry = reason == KitRemoveReason.Duration;
            bool consumed = reason == "Consumed";
            if (!(expiry && OldurKit.Measured.BombOnExpiry) && !(consumed && OldurKit.Measured.BombOnConsume)) return;
            bool shared = ctx.HasRite(o.Owner, d.SharedFateRite);
            float dmg = o.Type.Single("Damage") + (shared ? d.SharedFateDamage : 0);
            d.Damage(ctx, o, o.Target, dmg, expiry ? "bomb" : "bomb(consumed)");
            if (shared)
            {
                Vector2 hp; if (!ctx.TryPosition(o.Target, out hp)) return;
                foreach (var c in ctx.Characters)
                {
                    if (c.Id == o.Target || !OldurData.Enemy(c, o.Team)) continue;
                    if (V2.Dist(OldurData.Pose(ctx, c), hp) > d.SharedFateRadius + c.SpellCollisionRadius) continue;
                    d.Damage(ctx, o, c.Id, dmg, "SharedFate");
                }
            }
        }
    }

    // ---------------------------------------------------------------- Rejuvenating Sands
    /// <summary>AOEProjectile: lands on its removal tick at TargetPosition. Bespoke: allies (Oldur included) within Radius: Heal HealAmount
    /// and BuffType (RejuvenateBuff; not re-applied while one lives, measured); EnergyGain once per cast when it heals someone (measured).</summary>
    public sealed class RejuvenatingSandsScript : KitScript
    {
        readonly OldurData d;
        public RejuvenatingSandsScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RejuvenatingSands" }; } }
        public override string Mechanism { get { return "AOEProjectile; landing: allies within Radius healed HealAmount + RejuvenateBuff; EnergyGain"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius"); int n = 0;
            foreach (var c in ctx.Characters)
            {
                if (!OldurData.Ally(c, o.Team) || c.TypeId != 0 && !d.IsCharacter(c)) continue;
                if (V2.Dist(OldurData.Pose(ctx, c), at) > r + (OldurKit.Measured.AreaAddsTargetRadius ? c.SpellCollisionRadius : 0)) continue;
                d.Heal(ctx, o, c.Id, o.Type.Single("HealAmount"), "Rejuvenating");
                int b = o.Type.TypeId("BuffType");
                if (!d.HasOwnBuff(ctx, c.Id, b, o.Owner)) d.Buff(ctx, o, c.Id, b, 0, "Rejuvenate");
                n++;
                d.EnergyForHeal(ctx, o, c.Id, o.Type.Single("EnergyGain"), o.Type.Single("HealAmount"), OldurKit.Measured.RejuvEnergyOncePerCast);
            }
        }
    }

    /// <summary>RejuvenateBuff: heals its Healing when it ends by Duration (measured: no per-tick healing).</summary>
    public sealed class RejuvenateBuffScript : KitScript
    {
        readonly OldurData d;
        public RejuvenateBuffScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RejuvenateBuff" }; } }
        public override string Mechanism { get { return "Buff; on Duration end: Heal Healing on the holder"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Duration) return;
            float heal = o.Type.Single("Healing");
            // Renew (measured): + min(MaxHealing, HealFactor x healing the holder received while the buff lived); the host accumulates the
            // received healing in the buff's BonusHealing state (retail state of RejuvenateBuff, sync None)
            if (OldurKit.Measured.RenewBonus && ctx.HasRite(o.Owner, d.RenewRite)) heal += Math.Min(d.RenewMax, d.RenewFactor * o.State.Float("BonusHealing"));
            d.Heal(ctx, o, o.Target, heal, "Rejuvenate end");
        }
    }

    // ---------------------------------------------------------------- Quicksand / Quicksand recast (Sand Struck)
    /// <summary>Throw (Strikes Throw flight, TimeUntilHit 0.95): lands on its removal tick at TargetPosition. Bespoke: enemies within Radius
    /// take Damage, EnergyGain, BuffType (GradualSlow, BuffDuration); a live SandsOfTimeBuff is consumed (BuffTypeConsume) and detonates;
    /// recast (BuffType2) applies SandsOfTimeBuff. SandTomb: SandTombDebuff (Immobilize) for SandTombDuration on a Sands of Time target.</summary>
    public sealed class QuicksandScript : KitScript
    {
        readonly OldurData d;
        public QuicksandScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Quicksand", "QuicksandRecast" }; } }
        public override string Mechanism { get { return "Throw landing: Radius enemies Damage+EnergyGain, GradualSlow; consume SandsOfTimeBuff (detonate); recast applies SandsOfTimeBuff"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius"); int n = 0;
            foreach (var c in ctx.Characters)
            {
                if (!OldurData.Enemy(c, o.Team)) continue;
                if (V2.Dist(OldurData.Pose(ctx, c), at) > r + (OldurKit.Measured.AreaAddsTargetRadius ? c.SpellCollisionRadius : 0)) continue;
                float f = o.Type.Name == "QuicksandRecast" ? OldurKit.Measured.RecastFactor : 1;
                d.Damage(ctx, o, c.Id, o.Type.Single("Damage") * f);
                if (d.IsCharacter(c)) { d.Energy(ctx, o, o.Type.Single("EnergyGain") * f); }
                int consume = o.Type.TypeId("BuffTypeConsume"), b2 = o.Type.TypeId("BuffType2");
                // measured: the recast (BuffType2 = SandsOfTimeBuff) applies a bomb and consumes nothing; the first cast consumes (detonates)
                if (b2 == 0 && consume != 0 && d.HasLiveBuff(ctx, c.Id, consume)) d.Consume(ctx, o, c.Id, consume);
                if (ctx.HasRite(o.Owner, d.SandTombRite)) d.Buff(ctx, o, c.Id, d.SandTombDebuff, d.SandTombDuration, "SandTomb");
                else d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "slow");
                if (b2 != 0 && !d.HasOwnBuff(ctx, c.Id, b2, o.Owner)) d.Buff(ctx, o, c.Id, b2, 0, "recast bomb");
                n++;
            }
        }
    }

    // ---------------------------------------------------------------- Shifting Sands
    /// <summary>TravelBuff (Movement). Bespoke: every character touched along the path once (TargetList): enemies Damage + EnergyGain,
    /// Slow (BuffType, SlowFactor, SlowDuration); allies Healing. Tested on the swept path of the owner each tick (OnMoved).</summary>
    public sealed class ShiftingSandsScript : KitScript
    {
        readonly OldurData d;
        public ShiftingSandsScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShiftingSands" }; } }
        public override string Mechanism { get { return "TravelBuff; touched once along the path: enemies Damage+EnergyGain+Slow, allies Healing"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var prev = o.Get<object>("prev", null) is Vector2 ? (Vector2)o.Scratch["prev"] : p;
            o.Scratch["prev"] = p;
            var seen = o.Get<HashSet<EntityId>>("seen", null); if (seen == null) o.Scratch["seen"] = seen = new HashSet<EntityId>();
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (c.Id == o.Owner || c.IsDead || seen.Contains(c.Id)) continue;
                var cp = OldurData.Pose(ctx, c);
                float cr = OldurKit.Measured.ShiftingSandsAddsTargetRadius ? c.SpellCollisionRadius : 0;
                bool touch = V2.Dist(cp, p) <= r + cr || OldurKit.Measured.ShiftingSandsSweep && RetailGeometry.ThickLine(cp, cr, prev, p, r, false);
                if (!touch) continue;
                if (c.Team != o.Team)
                {
                    if (c.IsUnHitable) continue;
                    seen.Add(c.Id);
                    if (OldurKit.Measured.ShiftingSandsOnlyDetonates)
                    {
                        int bomb = o.Type.TypeId("TimeBombBuff");
                        if (bomb != 0 && d.HasLiveBuff(ctx, c.Id, bomb)) d.Consume(ctx, o, c.Id, bomb, "detonated");
                        continue;
                    }
                    d.Damage(ctx, o, c.Id, o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.PassageOfTimeRite) ? d.PassageOfTimeDamage : 0));
                    if (d.IsCharacter(c)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                    if (ctx.HasRite(o.Owner, d.PassageOfTimeRite)) d.Buff(ctx, o, c.Id, d.PassageOfTimeBuff, d.PassageOfTimeDuration, "PassageOfTime");
                    else ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = o.Type.TypeId("BuffType"), Duration = o.Type.Single("SlowDuration"), Amount = o.Type.Single("SlowFactor"), Cause = o.Id, AbilityType = o.AbilityType, Note = "Slow" });
                }
                else
                {
                    seen.Add(c.Id);
                    d.Heal(ctx, o, c.Id, o.Type.Single("Healing"), "ShiftingSands");
                    d.EnergyForHeal(ctx, o, c.Id, o.Type.Single("EnergyGain"), o.Type.Single("Healing"), false);
                }
            }
        }
    }

    // ---------------------------------------------------------------- Stone Glass
    /// <summary>PBAoE (Position = owner + Direction x Offset, Radius): enemies get knocked back away from the centre (KnockbackRange/Duration)
    /// and StoneGlassDebuff (BuffDuration). The debuff petrifies at its end (StoneGlassDebuffScript).</summary>
    public sealed class StoneGlassScript : KitScript
    {
        readonly OldurData d;
        public StoneGlassScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "StoneGlass" }; } }
        public override string Mechanism { get { return "PBAoE at Position: enemies knockback (from the centre) + StoneGlassDebuff"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { if (!OldurKit.Measured.StoneGlassNextTick) Strike(ctx, o); }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (!OldurKit.Measured.StoneGlassNextTick || ctx.NowMillis <= o.SpawnMillis || o.Get("struck", false)) return;
            o.Scratch["struck"] = true; Strike(ctx, o);
        }
        void Strike(IKitContext ctx, KitObject o)
        {
            var at = o.State.Vec("Position");
            if (OldurKit.Measured.StoneGlassNextTick) at = at + V2.Norm(o.State.Vec("Direction")) * o.Type.Single("Offset");
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!OldurData.Enemy(c, o.Team)) continue;
                if (V2.Dist(c.Position, at) > r + (OldurKit.Measured.AreaAddsTargetRadius ? c.SpellCollisionRadius : 0)) continue;
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "StoneGlass");
                d.Knockback(ctx, o, c.Id, c.Position, o.Type, OldurKit.Measured.StoneGlassPushAlongAim ? o.State.Vec("Direction") : c.Position - at);
            }
        }
    }

    /// <summary>StoneGlassDebuff: at its Duration end the holder is petrified (BuffType Petrify for BuffDuration 2.7).</summary>
    public sealed class StoneGlassDebuffScript : KitScript
    {
        readonly OldurData d;
        public StoneGlassDebuffScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "StoneGlassDebuff" }; } }
        public override string Mechanism { get { return "Debuff; on Duration end: Petrify BuffDuration"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Duration) return;
            d.Buff(ctx, o, o.Target, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "Petrify");
        }
    }

    // ---------------------------------------------------------------- Temporal Strike
    /// <summary>TemporalStrikeDash (Movement Dash) then TemporalStrikeMeleeChannel: after ImpactDelay the channel strikes the half-disc
    /// Radius at owner + Direction x Offset: enemies Damage, knockback along Direction, BuffType (SandsOfTimeBuff), DebuffType (GradualSlow,
    /// DebuffDuration).</summary>
    public sealed class TemporalStrikeScript : KitScript
    {
        readonly OldurData d;
        public TemporalStrikeScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TemporalStrikeMeleeChannel" }; } }
        public override string Mechanism { get { return "Channel; at ImpactDelay: Radius around owner+Direction*Offset: Damage, knockback, SandsOfTimeBuff, GradualSlow"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("struck", false)) return;
            float at = OldurKit.Measured.TemporalImpactAtDelay ? o.Type.Single("ImpactDelay") : 0;
            if (ctx.NowMillis - o.SpawnMillis < at * 1000 - 0.5f) return;
            o.Scratch["struck"] = true;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var dir = V2.Norm(o.State.Vec("Direction"));
            var centre = p + dir * o.Type.Single("Offset"); float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!OldurData.Enemy(c, o.Team)) continue;
                if (V2.Dist(c.Position, centre) > r + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                d.Knockback(ctx, o, c.Id, c.Position, o.Type, OldurKit.Measured.TemporalPushFromOwner ? c.Position - p : dir);
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), 0, "SandsOfTime");
                d.Buff(ctx, o, c.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "slow");
            }
        }
    }

    // ---------------------------------------------------------------- Time Travel (ultimate)
    /// <summary>TravelBuff (Movement: PreWait 1.5, Duration 0.5, PostWait 0.1). Bespoke landing (measured: removal tick): enemies within
    /// Radius of the owner get BuffType (Stun) for BuffDuration.</summary>
    public sealed class TimeTravelFlyScript : KitScript
    {
        readonly OldurData d;
        public TimeTravelFlyScript(OldurData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TimeTravelFly" }; } }
        public override string Mechanism { get { return "TravelBuff; landing: Radius enemies Stun BuffDuration"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (OldurKit.Measured.TimeTravelHitsOnRemoval || o.Get("landed", false)) return;
            float at = o.Type.Single("PreWaitTime") + o.State.Float("Duration", o.Type.Single("Duration"));
            if (ctx.NowMillis - o.SpawnMillis < at * 1000 - 0.5f) return;
            o.Scratch["landed"] = true; Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!OldurKit.Measured.TimeTravelHitsOnRemoval || reason == KitRemoveReason.Interrupted) return;
            Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!OldurData.Enemy(c, o.Team)) continue;
                if (V2.Dist(OldurData.Pose(ctx, c), p) > r + c.SpellCollisionRadius) continue;
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "Stun");
            }
        }
    }
}
