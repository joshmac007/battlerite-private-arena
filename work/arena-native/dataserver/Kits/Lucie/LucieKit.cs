// Lucie (retail folder Characters\Alchemist) kit scripts on the data-driven host. Only the bespoke residue lives here; projectile
// flight (ToxicBolt, PanicFlask, PetrifyDart, DeadlyInjectionProjectile), throw landing (ClarityPotion*, CripplingGooThrow), the
// CripplingGoo follow-up spawn (Strikes T9), dash motion (Roll), buff timing and speed folds come from the family components. Every number
// is a retail constant read from Gameplay.go.bin by name; measured rules are marked "measured" with the gate that settles them
// (outputs/Data host - Lucie kit gate.json, LucieGate.exe on the v410 recording 261124-055058, the only one with an Alchemist).
//
// Install: LucieKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Lucie
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name.</summary>
    public sealed class LucieData
    {
        public readonly RetailCatalog Cat;
        public readonly int HealingPotionBuff, ToxicBoltDebuff, Barrier, CripplingGooDebuff, CripplingGooSlow, SwiftRollBuff, Knockback = 39, Slow = 37;
        public readonly int StimulantRite, CompanionRite, PotencyRite, WeakeningRite, VampiricRite, AlacrityRite, BlastShieldRite, SiegeRite,
            AdhesiveRite, ToxicReactionRite, ChaosRite, HysteriaRite, DeadlyBrewRite, StickyGooRite, SwiftRollRite, DynamicSolutionRite, FullyStockedRite;
        public readonly float StimulantFactor, CompanionBonus, PotencyDamage, PotencyHealing, WeakeningDamage, VampiricHealing, SiegeShield, SiegeDuration,
            BlastDamage, BlastRadius, BlastKnockRange, BlastKnockDuration, AdhesiveSlowDuration, AdhesiveSlowFactor, ToxicReactionDamage,
            ChaosAreaDamage, ChaosDuration, ChaosRadius, HysteriaReduction, DeadlyBrewDamage, StickyGooFactor, DynamicRadiusBonus, FullyStockedRadius;
        public readonly int BlastKnockType, AdhesiveBuff, ToxicReactionBuff, HysteriaAbility;
        public readonly float GooDuration;

        public LucieData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(@"Characters\Alchemist", StringComparison.Ordinal)) ?? cat.Find(n);
            HealingPotionBuff = T("HealingPotionBuff").Id; ToxicBoltDebuff = T("ToxicBoltDebuff").Id; Barrier = T("Barrier").Id;
            CripplingGooDebuff = T("CripplingGooDebuff").Id; CripplingGooSlow = T("CripplingGooSlow").Id; GooDuration = T("CripplingGoo").Single("Duration"); SwiftRollBuff = T("SwiftRollBuff").Id;
            var st = T("StimulantUpgrade"); StimulantRite = st.Id; StimulantFactor = st.Single("StimulantDamageFactor");
            var cp = T("CompanionPotionUpgrade"); CompanionRite = cp.Id; CompanionBonus = cp.Single("CompanionPotionBonusHeal");
            var po = T("PotencyUpgrade"); PotencyRite = po.Id; PotencyDamage = po.Single("PotencyDamage"); PotencyHealing = po.Single("PotencyHealing");
            var we = T("WeakeningToxicUpgrade"); WeakeningRite = we.Id; WeakeningDamage = we.Single("WeakeningToxicDamageModifier");
            var va = T("VampiricToxicUpgrade"); VampiricRite = va.Id; VampiricHealing = va.Single("VampiricToxicHealing");
            AlacrityRite = T("AlacrityUpgrade").Id;
            var bs = T("BlastShieldUpgrade"); BlastShieldRite = bs.Id; BlastDamage = bs.Single("BlastShieldDamage"); BlastRadius = bs.Single("BlastShieldRadius");
            BlastKnockType = bs.TypeId("BlastShieldKnockbackType"); BlastKnockRange = bs.Single("BlastShieldKnockbackRange"); BlastKnockDuration = bs.Single("BlastShieldKnockbackDuration");
            var sb = T("SiegeBarrier"); SiegeRite = sb.Id; SiegeShield = sb.Single("ShieldValue"); SiegeDuration = sb.Single("Duration");
            var ad = T("AdhesiveComponentUpgrade"); AdhesiveRite = ad.Id; AdhesiveBuff = ad.TypeId("AdhesiveComponentBuffType"); AdhesiveSlowDuration = ad.Single("AdhesiveComponentSlowDuration"); AdhesiveSlowFactor = ad.Single("AdhesiveComponentSlowFactor");
            var tr = T("ToxicReaction"); ToxicReactionRite = tr.Id; ToxicReactionBuff = tr.TypeId("BuffType"); ToxicReactionDamage = tr.Single("Damage");
            var ch = T("ChaosUpgrade"); ChaosRite = ch.Id; ChaosAreaDamage = ch.Single("ChaosAreaDamage"); ChaosDuration = ch.Single("ChaosDuration"); ChaosRadius = ch.Single("ChaosRadius");
            var hy = T("HysteriaUpgrade"); HysteriaRite = hy.Id; HysteriaReduction = hy.Single("HysteriaOnHitCooldownReduction"); HysteriaAbility = hy.TypeId("HysteriaAbility");
            var db = T("DeadlyBrewUpgrade"); DeadlyBrewRite = db.Id; DeadlyBrewDamage = db.Single("Damage");
            var sg = T("StickyGooUpgrade"); StickyGooRite = sg.Id; StickyGooFactor = sg.Single("StickyGooSlowFactor");
            SwiftRollRite = T("SwiftRollUpgrade").Id;
            var ds = T("DynamicSolutionUpgrade"); DynamicSolutionRite = ds.Id; DynamicRadiusBonus = ds.Single("DynamicSolutionRadiusBonus");
            var fs = T("FullyStockedUpgrade"); FullyStockedRite = fs.Id; FullyStockedRadius = fs.Single("RadiusModifier");
        }

        /// <summary>Champion (Character template) as opposed to Living objects (RiteOfBonesObject, totems); AreaObjectCollisionFilter 96 /
        /// buff applications skip objects (measured: ToxicBolt hits on objects apply no debuff and give no energy).</summary>
        public bool IsChampion(CharacterView c) { RetailType t; return c.TypeId != 0 && Cat.TryGet(c.TypeId, out t) && t.Is("Character"); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead && !c.IsUnHitable; }

        /// <summary>Outgoing damage factor of a champion from Lucie buffs on it (measured): HealingPotionBuff from a Stimulant owner multiplies the
        /// target's damage by 1 + StimulantDamageFactor (Goo ticks 7.47 = 6.67*1.12, ToxicBolt 13.44 = 12*1.12); ToxicBoltDebuff from a
        /// WeakeningToxic owner by 1 - WeakeningToxicDamageModifier. In MatchSim this belongs to the DamageResolver's modification fold.</summary>
        public float DamageFactor(IKitContext ctx, EntityId champion)
        {
            if (!LucieKit.Measured.ScriptAppliesOutgoingModifiers) return 1f;
            float f = 1f;
            foreach (var b in ctx.BuffsOn(champion))
            {
                if (b.TypeId == HealingPotionBuff && ctx.HasRite(b.Owner, StimulantRite)) f *= 1 + StimulantFactor;
                else if (b.TypeId == ToxicBoltDebuff && ctx.HasRite(b.Owner, WeakeningRite)) f *= 1 - WeakeningDamage;
            }
            return f;
        }
        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount <= 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount * DamageFactor(ctx, o.Owner), Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public static void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration = 0, string note = null, float amount = 0)
        { if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Knock(IKitContext ctx, KitObject o, CharacterView target, Vector2 push, int type, float range, float duration)
        {
            var d = V2.Norm(push);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = type, Duration = duration, Position = target.Position + d * range,
                Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType });
        }
        public static void End(IKitContext ctx, KitObject o, string note)
        {
            if (o.Get("done", false)) return;
            o.Scratch["done"] = true;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Cause = o.Id, Note = note });
        }
    }

    public static class LucieKit
    {
        public static LucieData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by LucieGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>HealingPotion (AOEProjectile) lands on the first tick with age >= max(LifeTime, PotionMinFlight) (measured 0.1 s;
            /// TeamArenaPotion uses the same floor). Replaces ProjectileRules' "0-2 ticks after LifeTime" exception.</summary>
            public static float PotionMinFlight = 0.1f;
            /// <summary>Land on |TargetPosition - StartPosition| / Speed instead of the synced (0.01-rounded) LifeTime.</summary>
            public static bool PotionExactLifeTime = true;
            /// <summary>Ticks look ahead by the frame before the spawn (TeamArena: the periodic clock starts at the previous step) instead of
            /// the current frame (Ashka kit rule).</summary>
            public static bool TicksLookAheadPreviousFrame = false;
            /// <summary>HealingPotion EnergyGain scales with the effective heal: floor(EnergyGain * healed / amount) (TeamArenaPotion rule).</summary>
            public static bool PotionEnergyScalesWithHeal = true;
            /// <summary>HealingPotionBuff Healing is the total over TickCount ticks (2 per tick), not per tick.</summary>
            public static bool BuffHealingIsTotal = true;
            /// <summary>Scripts multiply their damage by the owner's Stimulant/Weakening factor (see LucieData.DamageFactor).</summary>
            public static bool ScriptAppliesOutgoingModifiers = true;
            /// <summary>CripplingGoo occupancy radius: synced Radius (3.5) if false (measured: removals 3/3 vs 3/4), InnerRadius (3) if true.</summary>
            public static bool GooUsesInnerRadius = false;
            /// <summary>CripplingGoo occupancy adds the target's SpellCollisionRadius.</summary>
            public static bool GooAddsBodyRadius = false;
            /// <summary>CripplingGoo first applies its debuffs on spawn+1 (debuffs spawn the tick after the area, 4/4).</summary>
            public static bool GooSkipsSpawnTick = true;
            /// <summary>A goo debuff check counts the target as inside when the area saw it inside at any tick since the previous check
            /// (the area refreshes the debuff every tick; the debuff only reads it every TickDuration), else only at the check tick.</summary>
            public static bool GooDebuffUsesLastSeen = true;
            /// <summary>HealingPotion recipient: 0 = nearest ally centre to TargetPosition, 1 = nearest edge (distance - SpellCollisionRadius),
            /// 2 = the owner when inside, else nearest centre.</summary>
            public static float PotionTargetRule = 0;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new LucieData(cat);
            Scripts.AddRange(new KitScript[] {
                new ToxicBoltScript(Data), new ToxicBoltDebuffScript(Data), new HealingPotionScript(Data), new HealingPotionBuffScript(Data),
                new PanicFlaskScript(Data), new PetrifyDartScript(Data), new DeadlyInjectionScript(Data), new DeadlyInjectionBuffScript(Data),
                new ClarityPotionScript(Data), new CripplingGooThrowScript(Data), new CripplingGooScript(Data), new CripplingGooDebuffScript(Data),
                new BarrierScript(Data), new RollScript(Data), new SwiftRollBuffScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    static class Ticks
    {
        static int curNow = -1, prevNow = -1;
        /// <summary>Tracks the previous world clock (IKitContext exposes only now and the next frame).</summary>
        static void Clock(IKitContext ctx) { if (ctx.NowMillis != curNow) { prevNow = curNow; curNow = ctx.NowMillis; } }
        /// <summary>Retail Ticks component (Effects B7, copied from the Ashka kit): TickOnImpact k*D/(n-1) else (k+1)*D/n; a tick fires on the
        /// world tick where age + frame >= its time (one-frame look-ahead).</summary>
        public static int Due(KitObject o, IKitContext ctx, float duration, int count, bool onImpact, bool skipSpawnTick)
        {
            if (count <= 0) return 0;
            if (skipSpawnTick && ctx.NowMillis <= o.SpawnMillis) return 0;
            Clock(ctx);
            if (!o.Scratch.ContainsKey("prevFrame")) o.Scratch["prevFrame"] = ctx.NowMillis == o.SpawnMillis && prevNow > 0 ? ctx.NowMillis - prevNow : ctx.FrameMillis;
            int ahead = LucieKit.Measured.TicksLookAheadPreviousFrame ? o.Get("prevFrame", ctx.FrameMillis) : ctx.FrameMillis;
            return KitTicks.Due(o, ctx, duration, count, onImpact, false, ahead);   // shared implementation (KitApi)
        }
    }

    // ---------------------------------------------------------------- Toxic Bolt
    /// <summary>Generic Projectile flight. Hit: Damage + EnergyGain (vocabulary) and ToxicVialDebuffType (ToxicBoltDebuff) on the enemy.</summary>
    public sealed class ToxicBoltScript : KitScript
    {
        readonly LucieData d;
        public ToxicBoltScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ToxicBolt" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit: Damage+EnergyGain, ToxicVialDebuffType on the enemy (outgoing Stimulant factor)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var v = HitVocabulary.From(o.Type);
            d.Damage(ctx, o, target.Id, v.Damage);
            if (!d.IsChampion(target)) return;   // measured: hits on Living objects (RiteOfBonesObject) deal damage only (5/5 no debuff, no energy)
            if (v.EnergyGain > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = v.EnergyGain, Cause = o.Id });
            LucieData.Buff(ctx, o, target.Id, o.Type.TypeId("ToxicVialDebuffType"));
        }
    }

    /// <summary>Ticks (TickOnImpact False: (k+1)*D/n, D 6, TickCount 3) deal Damage per tick; VampiricToxic heals the owner VampiricToxicHealing per
    /// tick; DestroyAfterTicks (LastTick). WeakeningToxic is a modification on the target (damage dealt / healing received), see DamageFactor.</summary>
    public sealed class ToxicBoltDebuffScript : KitScript
    {
        readonly LucieData d;
        public ToxicBoltDebuffScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ToxicBoltDebuff" }; } }
        public override string Mechanism { get { return "Ticks DoT ((k+1)*D/n): Damage per tick; VampiricToxic owner heal per tick; LastTick removal"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); int n = o.Type.Int("TickCount");
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            for (int i = 0; i < fire; i++)
            {
                d.Damage(ctx, o, o.Target, o.Type.Single("Damage"), "tick");
                if (ctx.HasRite(o.Owner, d.VampiricRite)) LucieData.Heal(ctx, o, o.Owner, d.VampiricHealing, "VampiricToxic");
            }
            if (o.Get("ticks", 0) >= n) LucieData.End(ctx, o, "LastTick");
        }
    }

    // ---------------------------------------------------------------- Healing Potion
    /// <summary>AOEProjectile (LifeTime = |Target-Start|/Speed). Bespoke: lands on the first tick with age >= max(LifeTime, 0.1) (measured), heals the
    /// nearest living ally (owner included) within Radius + SpellCollisionRadius of TargetPosition by HealAmount (+CompanionPotionBonusHeal
    /// for an ally other than the owner), owner energy floor(EnergyGain * healed / amount), HealingPotionBuffType on that ally.</summary>
    public sealed class HealingPotionScript : KitScript
    {
        readonly LucieData d;
        public HealingPotionScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HealingPotion" }; } }
        public override string Mechanism { get { return "AOEProjectile; lands at max(LifeTime,0.1 s); nearest ally in Radius: HealAmount (+Companion), energy scaled by effective heal, HealingPotionBuff"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            // LifeTime is synced at 0.01 s precision; the server lands on the unrounded |Target - Start| / Speed (measured: 4 one-tick-early
            // landings with the synced value, LifeTime 0.13 vs 3.797 m / 28 = 0.1356 s).
            float speed = o.Type.Single("Speed"), exact = speed > 0 ? V2.Dist(o.State.Vec("StartPosition"), o.State.Vec("TargetPosition")) / speed : 0;
            float life = Math.Max(LucieKit.Measured.PotionExactLifeTime && speed > 0 ? exact : o.State.Float("LifeTime", 0), LucieKit.Measured.PotionMinFlight);
            if (ctx.NowMillis - o.SpawnMillis < life * 1000f - 0.5f) return;
            Land(ctx, o);
        }
        /// <summary>A host that ends the AOEProjectile itself at its LifeTime (MatchSim removes it in the projectile step, before OnMoved runs)
        /// still lands the potion: removal by flight end (Duration/RangeEnd/Landed) before the script landed = landing now.</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (o.Get("done", false)) return;
            if (reason == KitRemoveReason.Duration || reason == KitRemoveReason.RangeEnd || reason == KitRemoveReason.Landed || reason == KitRemoveReason.Expired) Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            CharacterView best = default(CharacterView); float bestD = float.MaxValue; bool found = false;
            foreach (var c in ctx.Characters)
            {
                if (!LucieData.Ally(c, o.Team)) continue;
                Vector2 p; if (!ctx.TryPosition(c.Id, out p)) p = c.Position;
                float dist = V2.Dist(p, at);
                if (dist > r + c.SpellCollisionRadius) continue;
                float key = LucieKit.Measured.PotionTargetRule == 1 ? dist - c.SpellCollisionRadius : LucieKit.Measured.PotionTargetRule == 2 && c.Id == o.Owner ? -1 : dist;
                if (key < bestD) { bestD = key; best = c; found = true; }
            }
            if (found)
            {
                float amount = o.Type.Single("HealAmount") + (best.Id != o.Owner && ctx.HasRite(o.Owner, d.CompanionRite) ? d.CompanionBonus : 0);
                LucieData.Heal(ctx, o, best.Id, amount, "potion");
                float eg = o.Type.Single("EnergyGain");
                if (eg > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = eg, Cause = o.Id,
                    Duration = LucieKit.Measured.PotionEnergyScalesWithHeal ? amount : 0, Note = LucieKit.Measured.PotionEnergyScalesWithHeal ? "ScaleByHealed" : null });
                LucieData.Buff(ctx, o, best.Id, o.Type.TypeId("HealingPotionBuffType"));
            }
            LucieData.End(ctx, o, "Landed");
        }
    }

    /// <summary>Ticks (TickOnImpact False, 3 ticks over Duration 4): heals Healing/TickCount per tick (measured: Healing is the total); LastTick.
    /// Stimulant (owner rite) raises the target's outgoing damage while it lives (LucieData.DamageFactor).</summary>
    public sealed class HealingPotionBuffScript : KitScript
    {
        readonly LucieData d;
        public HealingPotionBuffScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HealingPotionBuff" }; } }
        public override string Mechanism { get { return "Ticks HoT ((k+1)*D/n): Healing/TickCount per tick; LastTick removal; Stimulant outgoing damage factor while live"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); int n = o.Type.Int("TickCount");
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            float per = o.Type.Single("Healing") / (LucieKit.Measured.BuffHealingIsTotal ? Math.Max(1, n) : 1);
            for (int i = 0; i < fire; i++) LucieData.Heal(ctx, o, o.Target, per, "tick");
            if (o.Get("ticks", 0) >= n) LucieData.End(ctx, o, "LastTick");
        }
    }

    // ---------------------------------------------------------------- Panic Flask / Petrify Dart (EX) / Deadly Injection (EX)
    /// <summary>Generic Projectile flight. Hit: Damage + EnergyGain, BuffType (Panic) for PanicDuration; rites DeadlyBrew (+Damage), Chaos
    /// (ChaosAreaDamage + Panic ChaosDuration to other enemies within ChaosRadius), Hysteria (cooldown reduction on hit) are unverified (not
    /// equipped in v410). Panic's haste (HasteFactor) and DamageBreak are the Effects BuffSystem's.</summary>
    public sealed class PanicFlaskScript : KitScript
    {
        readonly LucieData d;
        public PanicFlaskScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PanicFlask" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit: Damage+EnergyGain, Panic (PanicDuration); DeadlyBrew/Chaos/Hysteria hooks (unverified)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var v = HitVocabulary.From(o.Type);
            d.Damage(ctx, o, target.Id, v.Damage + (ctx.HasRite(o.Owner, d.DeadlyBrewRite) ? d.DeadlyBrewDamage : 0));
            if (!d.IsChampion(target)) return;
            if (v.EnergyGain > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = v.EnergyGain, Cause = o.Id });
            LucieData.Buff(ctx, o, target.Id, v.BuffType, o.Type.Single("PanicDuration"));
            if (ctx.HasRite(o.Owner, d.ChaosRite))
                foreach (var c in ctx.Characters)
                    if (c.Id != target.Id && LucieData.Enemy(c, o.Team) && V2.Dist(c.Position, target.Position) <= d.ChaosRadius + c.SpellCollisionRadius)
                    { d.Damage(ctx, o, c.Id, d.ChaosAreaDamage, "Chaos (unverified)"); LucieData.Buff(ctx, o, c.Id, v.BuffType, d.ChaosDuration, "Chaos (unverified)"); }
            if (ctx.HasRite(o.Owner, d.HysteriaRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Target = o.Owner, TypeId = d.HysteriaAbility, Amount = d.HysteriaReduction, Note = "Hysteria (unverified)" });
        }
    }

    /// <summary>EX Petrify Dart (no v410 evidence): generic Projectile flight; hit: enemies within HitRadius of the hit point get BuffType for
    /// DebuffDuration; Hysteria cooldown hook.</summary>
    public sealed class PetrifyDartScript : KitScript
    {
        readonly LucieData d;
        public PetrifyDartScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PetrifyDart" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit: BuffType (DebuffDuration) on enemies within HitRadius of the hit (unverified)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            float r = o.Type.Single("HitRadius"); int buff = o.Type.TypeId("BuffType");
            foreach (var c in ctx.Characters)
                if (LucieData.Enemy(c, o.Team) && (c.Id == target.Id || V2.Dist(c.Position, at) <= r + c.SpellCollisionRadius))
                    LucieData.Buff(ctx, o, c.Id, buff, o.Type.Single("DebuffDuration"), "unverified");
            if (ctx.HasRite(o.Owner, d.HysteriaRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Target = o.Owner, TypeId = d.HysteriaAbility, Amount = d.HysteriaReduction, Note = "Hysteria (unverified)" });
        }
    }

    /// <summary>EX Deadly Injection (no v410 evidence): generic Projectile flight; hit: HitBuffType (DeadlyInjectionBuff) for the projectile's Duration.</summary>
    public sealed class DeadlyInjectionScript : KitScript
    {
        readonly LucieData d;
        public DeadlyInjectionScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DeadlyInjectionProjectile" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit: HitBuffType for Duration (unverified)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            LucieData.Buff(ctx, o, target.Id, o.Type.TypeId("HitBuffType"), o.Type.Single("Duration"), "unverified");
        }
    }

    /// <summary>DeadlyInjectionBuff (no v410 evidence): slow (SlowFactor, Effects fold) while live; on expiry Damage to the target and enemies within
    /// Radius of it (assumed from the constants Damage 24 / Radius 2.2).</summary>
    public sealed class DeadlyInjectionBuffScript : KitScript
    {
        readonly LucieData d;
        public DeadlyInjectionBuffScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DeadlyInjectionBuff" }; } }
        public override string Mechanism { get { return "Debuff; expiry: Damage within Radius of the target (unverified)"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted") return;
            Vector2 at; if (!ctx.TryPosition(o.Target, out at)) return;
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
                if (LucieData.Enemy(c, o.Team) && (c.Id == o.Target || V2.Dist(c.Position, at) <= r + c.SpellCollisionRadius))
                    d.Damage(ctx, o, c.Id, o.Type.Single("Damage"), "unverified");
        }
    }

    // ---------------------------------------------------------------- Clarity Potion (and FullyStocked / DynamicSolution variants)
    /// <summary>Throw landing (Strikes, TimeUntilHit 0.55). Bespoke on landing at TargetPosition within Radius (+ DynamicSolution/FullyStocked rite
    /// radius modifiers) + SpellCollisionRadius: enemies lose dispellable non-debuff buffs and get KnockbackType (KnockbackRange/Duration) pushed
    /// from the centre; allies (owner included) lose dispellable debuffs. Potency: PotencyDamage to an enemy / PotencyHealing to an ally that lost
    /// at least one buff. AdhesiveComponent (Slow) and ToxicReaction (ToxicBoltDebuff + Damage) on enemies: unverified.</summary>
    public sealed class ClarityPotionScript : KitScript
    {
        readonly LucieData d;
        public ClarityPotionScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ClarityPotion", "ClarityPotionFullyStocked", "ClarityPotionDynamicSolution", "ClarityPotionDynamicFullyStocked" }; } }
        public override string Mechanism { get { return "Throw landing; Radius: enemies dispelled (buffs) + Knockback from centre, allies dispelled (debuffs); Potency damage/heal when something was removed"; } }
        bool Dispellable(RetailType b, bool enemy, int level)
        {
            if (b == null || !b.Bool("CanBeDispelled")) return false;
            if (b.Int("Level", 1) > level) return false;
            return b.Bool("IsDebuff") != enemy;
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            if (ctx.HasRite(o.Owner, d.DynamicSolutionRite)) r *= 1 + d.DynamicRadiusBonus;
            if (ctx.HasRite(o.Owner, d.FullyStockedRite)) r *= 1 - d.FullyStockedRadius;
            int level = o.Type.Int("DispelLevel", 4);
            bool potency = ctx.HasRite(o.Owner, d.PotencyRite);
            var kb = HitVocabulary.From(o.Type);
            var fallback = o.State.Vec("TargetPosition") - o.State.Vec("StartPosition");
            foreach (var c in ctx.Characters)
            {
                if (c.IsDead || c.IsUnHitable) continue;
                Vector2 p; if (!ctx.TryPosition(c.Id, out p)) p = c.Position;
                if (V2.Dist(p, at) > r + c.SpellCollisionRadius) continue;
                bool enemy = c.Team != o.Team; int removed = 0;
                foreach (var b in ctx.BuffsOn(c.Id).ToList())
                {
                    RetailType bt; if (!d.Cat.TryGet(b.TypeId, out bt) || !Dispellable(bt, enemy, level)) continue;
                    removed++;
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = c.Id, TypeId = b.TypeId, Cause = o.Id, Note = "dispel" });
                }
                if (enemy)
                {
                    if (potency && removed > 0) d.Damage(ctx, o, c.Id, d.PotencyDamage, "Potency");
                    var push = p - at; if (V2.Len(push) < 1e-3f) push = fallback;
                    if (kb.KnockbackType != 0) LucieData.Knock(ctx, o, new CharacterView { Id = c.Id, Team = c.Team, Position = p, SpellCollisionRadius = c.SpellCollisionRadius }, push, kb.KnockbackType, kb.KnockbackRange, kb.KnockbackDuration);
                    if (ctx.HasRite(o.Owner, d.AdhesiveRite)) LucieData.Buff(ctx, o, c.Id, d.AdhesiveBuff, d.AdhesiveSlowDuration, "Slow", d.AdhesiveSlowFactor);
                    if (ctx.HasRite(o.Owner, d.ToxicReactionRite)) { LucieData.Buff(ctx, o, c.Id, d.ToxicReactionBuff, 0, "ToxicReaction (unverified)"); d.Damage(ctx, o, c.Id, d.ToxicReactionDamage, "ToxicReaction (unverified)"); }
                }
                else if (potency && removed > 0) LucieData.Heal(ctx, o, c.Id, d.PotencyHealing, "Potency");
            }
        }
    }

    // ---------------------------------------------------------------- Crippling Goo (ultimate)
    /// <summary>Throw landing (Strikes, TimeUntilHit 0.75; SpellToCreate CripplingGoo spawned by Strikes T9). Bespoke on landing: enemies within Radius
    /// (+ SpellCollisionRadius) take ImpactDamage and BuffType (GradualSlow) for ImpactSlowDuration.</summary>
    public sealed class CripplingGooThrowScript : KitScript
    {
        readonly LucieData d;
        public CripplingGooThrowScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CripplingGooThrow" }; } }
        public override string Mechanism { get { return "Throw landing; Radius: ImpactDamage + GradualSlow (ImpactSlowDuration); area spawn is Strikes T9"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!LucieData.Enemy(c, o.Team)) continue;
                Vector2 p; if (!ctx.TryPosition(c.Id, out p)) p = c.Position;
                if (V2.Dist(p, at) > r + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c.Id, o.Type.Single("ImpactDamage"), "impact");
                LucieData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("ImpactSlowDuration"));
            }
        }
    }

    /// <summary>A live goo area as the debuff scripts see it (kit-level registry; Goo is server-only state on the debuffs).</summary>
    public sealed class GooArea { public EntityId Id, Owner; public int Team; public Vector2 Center; public float Radius; public bool Live = true; public int SpawnMillis; }

    /// <summary>AreaObject (Duration 6, DestroyAfterDuration: removal is Strikes A3). Bespoke: every tick from spawn+1 enemies inside (InnerRadius,
    /// measured) without this goo's debuff get BuffType (CripplingGooDebuff) and BuffSlow (CripplingGooSlow, SlowFactor; StickyGoo
    /// StickyGooSlowFactor).</summary>
    public sealed class CripplingGooScript : KitScript
    {
        readonly LucieData d;
        internal static readonly Dictionary<EntityId, GooArea> Live = new Dictionary<EntityId, GooArea>();
        public CripplingGooScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CripplingGoo" }; } }
        public override string Mechanism { get { return "AreaObject; each tick from spawn+1: enemies inside InnerRadius without its debuff get CripplingGooDebuff + CripplingGooSlow"; } }
        internal static float RadiusOf(KitObject o) { return LucieKit.Measured.GooUsesInnerRadius ? o.State.Float("InnerRadius", 3f) : o.State.Float("Radius", 3.5f); }
        internal static bool Inside(GooArea g, CharacterView c, Vector2 p) { return V2.Dist(p, g.Center) <= g.Radius + (LucieKit.Measured.GooAddsBodyRadius ? c.SpellCollisionRadius : 0); }
        static int lastWorldMillis = int.MinValue; static WeakReference lastWorld;
        /// <summary>A new match (another IKitContext instance: one per MatchSim / gate replay, or a world clock that runs backwards; entity ids
        /// repeat across matches): forget the previous match's goos and goo debuffs.</summary>
        internal static void World(IKitContext ctx)
        {
            bool other = lastWorld != null && !ReferenceEquals(lastWorld.Target, ctx);
            if (other || ctx.NowMillis < lastWorldMillis) { Live.Clear(); CripplingGooDebuffScript.ResetWorld(); }
            if (lastWorld == null || other) lastWorld = new WeakReference(ctx);
            lastWorldMillis = ctx.NowMillis;
        }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        { World(ctx); Live[o.Id] = new GooArea { Id = o.Id, Owner = o.Owner, Team = o.Team, Center = o.State.Vec("Position"), Radius = RadiusOf(o), SpawnMillis = o.SpawnMillis }; }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            GooArea g; if (!Live.TryGetValue(o.Id, out g)) return;
            if (LucieKit.Measured.GooSkipsSpawnTick && ctx.NowMillis <= o.SpawnMillis) return;
            var mine = o.Get<HashSet<EntityId>>("in", null); if (mine == null) o.Scratch["in"] = mine = new HashSet<EntityId>();
            foreach (var c in ctx.Characters)
            {
                if (!LucieData.Enemy(c, o.Team) || !d.IsChampion(c) || !Inside(g, c, c.Position)) continue;
                CripplingGooDebuffScript.SeenInside(c.Id, o.Owner, ctx.NowMillis);
                if (ctx.BuffsOn(c.Id).Any(b => b.TypeId == d.CripplingGooDebuff && b.Owner == o.Owner) || CripplingGooDebuffScript.Pending(c.Id, o.Owner)) continue;
                CripplingGooDebuffScript.MarkPending(c.Id, o.Owner, ctx.NowMillis);
                LucieData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"));
                float slow = ctx.HasRite(o.Owner, d.StickyGooRite) ? d.StickyGooFactor : o.Type.Single("SlowFactor");
                LucieData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffSlow"), 0, null, slow);
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { GooArea g; if (Live.TryGetValue(o.Id, out g)) { g.Live = false; Live.Remove(o.Id); } }
    }

    /// <summary>CripplingGooDebuff / CripplingGooSlow (DestroyAfterDuration False, TickDuration 0.5): at NextTick = previous check + TickDuration (first on the spawn
    /// tick, no look-ahead, so checks drift onto 15-tick cadences) the debuff checks its goo: target inside a live goo of the owner -> the Debuff deals
    /// Damage * TickDuration / CripplingGoo.Duration (80*0.5/6 = 6.67, measured), else both buffs are removed.</summary>
    public sealed class CripplingGooDebuffScript : KitScript
    {
        readonly LucieData d;
        static readonly Dictionary<KeyValuePair<EntityId, EntityId>, int> pending = new Dictionary<KeyValuePair<EntityId, EntityId>, int>();
        internal static bool Pending(EntityId target, EntityId owner) { return pending.ContainsKey(new KeyValuePair<EntityId, EntityId>(target, owner)); }
        internal static void MarkPending(EntityId target, EntityId owner, int ms) { pending[new KeyValuePair<EntityId, EntityId>(target, owner)] = ms; }
        static readonly Dictionary<KeyValuePair<EntityId, EntityId>, int> lastSeen = new Dictionary<KeyValuePair<EntityId, EntityId>, int>();
        internal static void SeenInside(EntityId target, EntityId owner, int ms) { lastSeen[new KeyValuePair<EntityId, EntityId>(target, owner)] = ms; }
        internal static void ResetWorld() { pending.Clear(); lastSeen.Clear(); }
        public CripplingGooDebuffScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CripplingGooDebuff", "CripplingGooSlow" }; } }
        public override string Mechanism { get { return "Goo debuffs: every TickDuration from spawn: inside a live goo -> Damage*TickDuration/goo Duration (Debuff), else removed (both)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { if (o.Type.Id == d.CripplingGooDebuff) pending.Remove(new KeyValuePair<EntityId, EntityId>(o.Target, o.Owner)); }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float step = o.Type.Single("TickDuration", 0.5f);
            int k = o.Get("k", 0);
            if (ctx.NowMillis < o.Get("next", o.SpawnMillis) - 0.5f) return;
            o.Scratch["k"] = k + 1; o.Scratch["next"] = ctx.NowMillis + (int)Math.Round(step * 1000f);   // NextTick = check time + TickDuration (drifts with the tick clock)
            int prevCheck = o.Get("prevCheck", o.SpawnMillis); o.Scratch["prevCheck"] = ctx.NowMillis;
            var view = ctx.Characters.FirstOrDefault(c => c.Id == o.Target);
            bool inside;
            if (LucieKit.Measured.GooDebuffUsesLastSeen)
            {
                int seen; inside = k == 0 || (lastSeen.TryGetValue(new KeyValuePair<EntityId, EntityId>(o.Target, o.Owner), out seen) && seen > prevCheck);
            }
            else
            {
                Vector2 p; bool known = ctx.TryPosition(o.Target, out p);
                inside = known && CripplingGooScript.Live.Values.Any(g => g.Owner == o.Owner && CripplingGooScript.Inside(g, view, p));
            }
            if (!inside || view.IsDead) { LucieData.End(ctx, o, "LeftGoo"); return; }
            if (o.Type.Id == d.CripplingGooDebuff)
            {
                d.Damage(ctx, o, o.Target, o.Type.Single("Damage") * step / d.GooDuration, "goo tick");
            }
        }
    }

    // ---------------------------------------------------------------- Barrier
    /// <summary>Buff applied by BarrierSingleTarget (Cast pipeline, ApplyBuffType). Bespoke: Shield = ShieldAmount (+SiegeBarrier ShieldValue) granted
    /// on spawn; BlastShield: enemies within BlastShieldRadius of the target take BlastShieldDamage and BlastShieldKnockbackType pushed away.
    /// Alacrity haste is the Effects fold; removal on shield break (-194620140) or Duration is the BuffSystem's.</summary>
    public sealed class BarrierScript : KitScript
    {
        readonly LucieData d;
        public BarrierScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Barrier" }; } }
        public override string Mechanism { get { return "Buff Modification = Shield ShieldAmount (+SiegeBarrier) on spawn; BlastShield area damage + knockback (unverified)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            bool siege = ctx.HasRite(o.Owner, d.SiegeRite);
            float amt = o.Type.Single("ShieldAmount") + (siege ? d.SiegeShield : 0);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Target, Amount = amt, Duration = o.State.Float("Duration", o.Type.Single("Duration")), Cause = o.Id });
            if (!ctx.HasRite(o.Owner, d.BlastShieldRite)) return;
            Vector2 at; if (!ctx.TryPosition(o.Target, out at)) return;
            foreach (var c in ctx.Characters)
            {
                if (!LucieData.Enemy(c, o.Team) || V2.Dist(c.Position, at) > d.BlastRadius + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c.Id, d.BlastDamage, "BlastShield (unverified)");
                LucieData.Knock(ctx, o, c, c.Position - at, d.BlastKnockType, d.BlastKnockRange, d.BlastKnockDuration);
            }
        }
    }

    // ---------------------------------------------------------------- Roll / Swift Roll
    /// <summary>Dash motion is the Movement component (Range 5, Duration 0.4, IsPiercing: no contact stop). Bespoke: SwiftRoll rite grants
    /// SwiftRollBuff on the owner at the dash start (unverified, not equipped in v410).</summary>
    public sealed class RollScript : KitScript
    {
        readonly LucieData d;
        public RollScript(LucieData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Roll" }; } }
        public override string Mechanism { get { return "Dash (Movement, piercing); SwiftRoll rite: SwiftRollBuff on the owner at start (unverified)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        { if (ctx.HasRite(o.Owner, d.SwiftRollRite)) LucieData.Buff(ctx, o, o.Owner, d.SwiftRollBuff, 0, "SwiftRoll (unverified)"); }
    }

    /// <summary>SwiftRollBuff: HasteFactor haste is the Effects fold (Modification). No bespoke residue; registered so the table names it.</summary>
    public sealed class SwiftRollBuffScript : KitScript
    {
        public SwiftRollBuffScript(LucieData d) { }
        public override string[] Types { get { return new[] { "SwiftRollBuff" }; } }
        public override string Mechanism { get { return "Haste Modification (Effects fold); no script residue"; } }
    }
}
