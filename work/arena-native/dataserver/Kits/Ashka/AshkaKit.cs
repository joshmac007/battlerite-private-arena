// Ashka (retail folder Characters\Igniter) kit scripts on the data-driven host. Only the bespoke residue lives here; flight,
// throws, travel motion, buff timing and stat folds come from the family components. Every number is a retail constant read
// from Gameplay.go.bin by name (types resolved through RetailCatalog); measured rules are marked "measured" with the gate that
// settles them (outputs/Data host - Ashka kit gate.json).
//
// Install: AshkaKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Ashka
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name.</summary>
    public sealed class AshkaData
    {
        public readonly RetailCatalog Cat;
        public readonly int Ignite, Knockback, Stun, FlyingStun, FireWardBuff, BlazeNewBuff, BlazeBuff, BurningFeetBuff, EmberFireBuff, RagingFireBuff;
        public readonly int MagmaRite, FireWardRite, BlazeNewRite, BlazeRite, BurningFeetRite, MoltenCoreRite, KnockoutRite, PummelRite,
            InfernoRite, EmberFireRite, CombustionRite, ConflagrationRite, RagingFireRite;
        public readonly float FireWardShield, EmberFireShield, EmberFireDuration, MagmaBonusDamage, InfernoDamage, PummelReduction,
            CombustionAreaDamage, CombustionBonus, CombustionRadius, KnockoutWallStun, RagingFireDuration;
        public readonly int KnockoutKnockback, KnockoutWallBuff, MoltenFistAbility;

        public AshkaData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(@"Characters\Igniter", StringComparison.Ordinal)) ?? cat.Find(n);
            Ignite = T("Ignite").Id; Knockback = 39; FireWardBuff = T("FireWardBuff").Id; BlazeNewBuff = T("BlazeNewBuff").Id; BlazeBuff = T("BlazeBuff").Id;
            BurningFeetBuff = T("BurningFeetBuff").Id; EmberFireBuff = T("EmberFireBuff").Id; RagingFireBuff = T("RagingFireBuff").Id;
            var magma = T("MagmaNewUpgrade"); MagmaRite = magma.Id; MagmaBonusDamage = magma.Single("BonusDamage");
            var ward = T("FireWardUpgrade"); FireWardRite = ward.Id; FireWardShield = ward.Single("FireWardShieldAmount");
            BlazeNewRite = T("BlazeNewUpgrade").Id; BlazeRite = T("BlazeUpgrade").Id; BurningFeetRite = T("BurningFeetUpgrade").Id;
            MoltenCoreRite = T("MoltenCoreUpgrade").Id;
            var ko = T("KnockoutNewUpgrade"); KnockoutRite = ko.Id; KnockoutKnockback = ko.TypeId("KnockoutKnockbackType");
            KnockoutWallBuff = ko.TypeId("KnockoutWallCollisionBuffType"); KnockoutWallStun = ko.Single("KnockoutWallCollisionBuffDuration");
            var pm = T("PummelUpgrade"); PummelRite = pm.Id; PummelReduction = pm.Single("CooldownReductionOnHit"); MoltenFistAbility = pm.TypeId("AbilityType");
            var inf = T("InfernoUpgrade"); InfernoRite = inf.Id; InfernoDamage = inf.Single("InfernoDamage");
            var ember = T("EmberFireNewUpgrade"); EmberFireRite = ember.Id; EmberFireShield = ember.Single("ShieldValue"); EmberFireDuration = ember.Single("ShieldDuration");
            var comb = T("CombustionUpgrade"); CombustionRite = comb.Id; CombustionAreaDamage = comb.Single("AreaDamage"); CombustionBonus = comb.Single("SearingHeatBonusDamage"); CombustionRadius = comb.Single("SearingHeatRadius");
            ConflagrationRite = T("ConflagrationUpgrade").Id;
            var rf = T("RagingFireUpgrade"); RagingFireRite = rf.Id; RagingFireDuration = rf.Single("RagingFireDuration");
            Stun = T("Volcano").TypeId("BuffType"); FlyingStun = T("InfernalDisplacement").TypeId("BuffType2");
        }

        public bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
    }

    public static class AshkaKit
    {
        public static AshkaData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by AshkaGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Fireball ReapplyBuff: re-apply Ignite only when the target already carries one (any owner).</summary>
            public static bool ReapplyOnlyIfIgnited = true;
            /// <summary>Magma: Fireball/Fire Storm hits on an ignited target deal BonusDamage more.</summary>
            public static bool MagmaBonusOnIgnitedHit = false;
            /// <summary>Ticks of a buff or channel are not evaluated on its spawn tick (first TickOnImpact tick lands at spawn+1).</summary>
            public static bool ChannelSkipsSpawnTick = true;
            /// <summary>Ignite's first (impact) tick lands on its spawn tick (measured false: spawn+1; mixed-cause damage ticks 3/3 vs 1/91).</summary>
            public static bool IgniteTicksOnSpawnTick = false;
            /// <summary>Magma (MagmaNewUpgrade.BonusDamage) adds to the impact tick of an Ignite that did not replace a live one (WasReapplied false);
            /// measured: fresh first ticks deal 4 = 2 + 2 with Magma, reapplied first ticks 2.</summary>
            public static bool MagmaBonusOnImpactTick = true;
            /// <summary>Projectile knockbacks push from the projectile's position at the hit toward the target (else along the flight Direction).</summary>
            public static bool PushFromHitPoint = false;
            /// <summary>FireWallLine: a target is (re)ignited when touching it and its last application by this line is at least MinimumReapplyDuration old.</summary>
            public static bool WallUsesReapplyGate = true;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new AshkaData(cat);
            Scripts.AddRange(new KitScript[] {
                new FireballScript(Data), new HeavyFireballScript(Data), new FireStormChannelScript(Data), new FireStormProjectileScript(Data),
                new SearingFlightScript(Data), new MoltenFistScript(Data), new FireWallLineScript(Data), new VolcanoScript(Data),
                new InfernalDisplacementScript(Data), new InfernalLineAreaScript(Data), new IgniteScript(Data), new ShieldBuffScript(Data),
                new EmpowerBuffScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    static class Ticks
    {
        /// <summary>Retail Ticks component (Effects B7): TickOnImpact k*D/(n-1) (first at age 0) else (k+1)*D/n; a tick fires on the world tick
        /// where age + frame >= its time (the component looks ahead one frame). Shared implementation: KitApi KitTicks.</summary>
        public static int Due(KitObject o, IKitContext ctx, float duration, int count, bool onImpact, bool skipSpawnTick)
        {
            return KitTicks.Due(o, ctx, duration, count, onImpact, skipSpawnTick);
        }
    }

    // ---------------------------------------------------------------- Fireball (and FireballSecond, ShapeShiftFireball)
    /// <summary>Generic Projectile flight. Bespoke: ReapplyBuff (Ignite) is refreshed only on an already ignited target;
    /// Magma BonusDamage on ignited targets; ShapeShiftFireball heals allies (Healing).</summary>
    public sealed class FireballScript : KitScript
    {
        readonly AshkaData d;
        public FireballScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Fireball", "FireballSecond", "ShapeShiftFireball" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit: Damage+EnergyGain, ReapplyBuff=Ignite refreshed only if the target is already ignited, Magma +BonusDamage vs ignited"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            var v = HitVocabulary.From(o.Type);
            if (target.Team == o.Team)
            {
                if (v.Healing > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target.Id, Amount = v.Healing, Cause = o.Id });
                return;
            }
            int reapply = o.Type.TypeId("ReapplyBuff");
            bool ignited = d.HasLiveBuff(ctx, target.Id, d.Ignite);
            float bonus = AshkaKit.Measured.MagmaBonusOnIgnitedHit && ignited && ctx.HasRite(o.Owner, d.MagmaRite) ? d.MagmaBonusDamage : 0;
            v.Emit(ctx, o, target, o.State.Vec("Direction"), buff: false, extraDamage: bonus);
            if (reapply != 0 && (ignited || !AshkaKit.Measured.ReapplyOnlyIfIgnited))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target.Id, TypeId = reapply, Cause = o.Id, AbilityType = o.AbilityType, Note = "ReapplyBuff" });
        }
    }

    // ---------------------------------------------------------------- empowered Fireballs (BlazeBuff consumers)
    /// <summary>Generic Projectile flight. Bespoke: casting consumes the owner's BlazeBuff (constant BlazeBuff); hit = vocabulary
    /// (Damage, EnergyGain, BuffType Ignite always, KnockbackType along the flight direction).</summary>
    public sealed class HeavyFireballScript : KitScript
    {
        readonly AshkaData d;
        public HeavyFireballScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BlazeFireballProjectileHeavy", "IFireProjectileHeavy", "RagingFireProjectileHeavy" }; } }
        public override string Mechanism { get { return "Projectile component flight; spawn consumes the owner's BlazeBuff constant type; hit = data vocabulary (Ignite, knockback along Direction)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            int blaze = o.Type.TypeId("BlazeBuff");
            if (blaze != 0 && d.HasLiveBuff(ctx, o.Owner, blaze))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = blaze, Cause = o.Id, Note = "consumed" });
        }
        internal static Vector2 Push(KitObject o, CharacterView target, Vector2 at)
        {
            var v = target.Position - at;
            return AshkaKit.Measured.PushFromHitPoint && V2.Len(v) > 0.01f ? v : o.State.Vec("Direction");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ignited = d.HasLiveBuff(ctx, target.Id, d.Ignite);
            float bonus = AshkaKit.Measured.MagmaBonusOnIgnitedHit && ignited && ctx.HasRite(o.Owner, d.MagmaRite) ? d.MagmaBonusDamage : 0;
            HitVocabulary.From(o.Type).Emit(ctx, o, target, Push(o, target, at), extraDamage: bonus);
        }
    }

    // ---------------------------------------------------------------- Fire Storm channel (+ Heat / Wildfire variants)
    /// <summary>Channel buff on Ashka. Bespoke: each Ticks event (TickOnImpact, k*Duration/(TickCount-1)) fires ProjectileType from the
    /// owner + SpawnOffset along the current aim; removed on the last tick (DestroyAfterTicks).</summary>
    public sealed class FireStormChannelScript : KitScript
    {
        readonly AshkaData d;
        public FireStormChannelScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FireStormChannel", "FireStormWildfireChannel", "FireStormHeatChannel", "FireStormHeatWildfireChannel" }; } }
        public override string Mechanism { get { return "Channel buff; Ticks (TickOnImpact) each fire ProjectileType at owner+SpawnOffset along the aim; LastTick removal"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            int n = o.Type.Int("TickCount");
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), AshkaKit.Measured.ChannelSkipsSpawnTick);
            var proj = o.Type.TypeRef("ProjectileType");
            Vector2 pos; ctx.TryPosition(o.Owner, out pos);
            var aim = ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            for (int i = 0; i < fire; i++)
            {
                var def = ProjectileDef.For(proj);
                var start = pos + aim * def.SpawnOffset.Y + V2.Right(aim) * def.SpawnOffset.X;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = proj.Id, Position = start, Direction = aim, Amount = def.SyncedRange, Cause = o.Id, AbilityType = o.AbilityType });
            }
            if (o.Get("ticks", 0) >= n && o.Type.Bool("DestroyAfterTicks", true)) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "LastTick" }); }
        }
    }

    /// <summary>Generic Projectile flight; hit = vocabulary (Damage, EnergyGain, Ignite always, Knockback 1 m / 0.11 s along Direction).
    /// Combustion (no v410 evidence): ignited target takes SearingHeatBonusDamage and enemies within SearingHeatRadius take AreaDamage.</summary>
    public sealed class FireStormProjectileScript : KitScript
    {
        readonly AshkaData d;
        public FireStormProjectileScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FireStormProjectile" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit = data vocabulary; Magma bonus vs ignited; Combustion area (unverified)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ignited = d.HasLiveBuff(ctx, target.Id, d.Ignite);
            float bonus = AshkaKit.Measured.MagmaBonusOnIgnitedHit && ignited && ctx.HasRite(o.Owner, d.MagmaRite) ? d.MagmaBonusDamage : 0;
            bool comb = ignited && ctx.HasRite(o.Owner, d.CombustionRite);
            HitVocabulary.From(o.Type).Emit(ctx, o, target, HeavyFireballScript.Push(o, target, at), extraDamage: bonus + (comb ? d.CombustionBonus : 0));
            if (comb)
                foreach (var c in ctx.Characters)
                    if (c.Id != target.Id && AshkaData.Enemy(c, o.Team) && V2.Dist(c.Position, target.Position) <= d.CombustionRadius + c.SpellCollisionRadius)
                        ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = d.CombustionAreaDamage, Cause = o.Id, Note = "Combustion (unverified)" });
        }
    }

    // ---------------------------------------------------------------- Searing Flight (SearingDisplacement / SearingFireTravelSpell)
    /// <summary>TravelBuff motion is the Movement component (CalculateTargetOnSpawn False: retarget at PreWait end, MinRange/MaxRange,
    /// UseDistanceFraction duration). Bespoke: landing hit (Radius, Damage, EnergyGain) and the rite hooks on landing
    /// (Fire Ward shield buff, Blaze/BlazeNew/BurningFeet empower buffs); SearingFire grants its BuffType to the caster.</summary>
    public sealed class SearingFlightScript : KitScript
    {
        readonly AshkaData d;
        public SearingFlightScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SearingDisplacement", "SearingFireTravelSpell" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement: PreWait retarget, distance-fraction duration); landing: Radius hit Damage+EnergyGain; rites FireWard/BlazeNew/Blaze/BurningFeet on landing"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Replaced" || reason == "Interrupted") return;
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            float r = o.Type.Single("Radius");
            var v = HitVocabulary.From(o.Type); int selfBuff = v.BuffType; v.BuffType = 0;
            foreach (var c in ctx.Characters)
                if (AshkaData.Enemy(c, o.Team) && V2.Dist(c.Position, at) <= r + c.SpellCollisionRadius)
                    v.Emit(ctx, o, c, c.Position - at);
            if (selfBuff != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = selfBuff, Cause = o.Id, AbilityType = o.AbilityType });
            var rites = new[] { new KeyValuePair<int, int>(d.FireWardRite, d.FireWardBuff), new KeyValuePair<int, int>(d.BlazeNewRite, d.BlazeNewBuff),
                new KeyValuePair<int, int>(d.BlazeRite, d.BlazeBuff), new KeyValuePair<int, int>(d.BurningFeetRite, d.BurningFeetBuff) };
            foreach (var kv in rites)
                if (ctx.HasRite(o.Owner, kv.Key))
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = kv.Value, Cause = o.Id, AbilityType = o.AbilityType, Note = "rite" });
        }
    }

    // ---------------------------------------------------------------- Molten Fist
    /// <summary>Dash motion is the Movement component (fixed Range, PositionCurve); the host reports the first enemy contact
    /// (Displacement.FindContact, object Radius vs SpellCollisionRadius). Bespoke on contact: dash removed (DashHit), MoltenFistLaunch
    /// rebound TravelBuff on the dasher, KnockbackType on the enemy along the dash (KnockbackRange/Duration), SlowType (SlowFactor/
    /// SlowDuration), EnergyGain; rites MoltenCore (BlazeBuff), Knockout (KnockoutKnockbackType), Pummel (cooldown reduction).</summary>
    public sealed class MoltenFistScript : KitScript
    {
        readonly AshkaData d;
        public MoltenFistScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MoltenFist", "MoltenFistMachPunch" }; } }
        public override string Mechanism { get { return "Dash (Movement); first enemy contact: remove (DashHit), LaunchSpell rebound on the dasher, Knockback+Slow+EnergyGain on the enemy; MoltenCore/Knockout/Pummel"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (o.Get("found", false)) return;
            o.Scratch["found"] = true; o.State["FoundTarget"] = true;
            var v = HitVocabulary.From(o.Type);
            var dir = o.State.Vec("Direction");
            if (V2.Len(dir) < 1e-3f) { Vector2 p; if (ctx.TryPosition(o.Owner, out p)) dir = o.State.Vec("TargetPosition") - p; }
            if (ctx.HasRite(o.Owner, d.KnockoutRite)) v.KnockbackType = d.KnockoutKnockback;
            v.Emit(ctx, o, target, dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "DashHit" });
            int launch = o.Type.TypeId("LaunchSpell");
            if (launch != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = o.Owner, TypeId = launch, Direction = V2.Norm(dir), Amount = o.Type.Single("MaxRangeLaunch"), Cause = o.Id, AbilityType = o.AbilityType, Note = "rebound" });
            int blaze = d.Cat.Get(d.MoltenCoreRite).TypeId("BlazeBuff");
            if (ctx.HasRite(o.Owner, d.MoltenCoreRite)) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = blaze, Cause = o.Id, AbilityType = o.AbilityType, Note = "MoltenCore" });
            if (ctx.HasRite(o.Owner, d.PummelRite)) ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Target = o.Owner, TypeId = d.MoltenFistAbility, Amount = d.PummelReduction, Note = "Pummel" });
        }
    }

    // ---------------------------------------------------------------- Fire Wall line
    /// <summary>FireWall (Throw) lands as a line (StrikeRules LineFollowUp registered by the Strikes library). FireWallLine: an AreaObject
    /// segment Position01-Position02 with Radius; bespoke: touching enemies get BuffType (Ignite), at most once per MinimumReapplyDuration
    /// per target. Conflagration (projectiles crossing the wall) has no v410 evidence and is not modeled.</summary>
    public sealed class FireWallLineScript : KitScript
    {
        readonly AshkaData d;
        public FireWallLineScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FireWallLine" }; } }
        public override string Mechanism { get { return "AreaObject line P01-P02 (Radius); enemies touching it get Ignite, re-applied no sooner than MinimumReapplyDuration"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            var a = o.State.Vec("Position"); var mid = o.State.Vec("StartPosition");
            var b = new Vector2(2 * mid.X - a.X, 2 * mid.Y - a.Y);
            float r = o.State.Float("Radius", 0.4f), gap = o.Type.Single("MinimumReapplyDuration");
            int buff = o.Type.TypeId("BuffType");
            var last = o.Get<Dictionary<EntityId, int>>("last", null); if (last == null) o.Scratch["last"] = last = new Dictionary<EntityId, int>();
            foreach (var c in ctx.Characters)
            {
                if (!AshkaData.Enemy(c, o.Team) || !RetailGeometry.ThickLine(c.Position, c.SpellCollisionRadius, a, b, r, false)) continue;
                int t; if (AshkaKit.Measured.WallUsesReapplyGate && last.TryGetValue(c.Id, out t) && ctx.NowMillis - t < gap * 1000 - 0.5f) continue;
                last[c.Id] = ctx.NowMillis;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = buff, Cause = o.Id, AbilityType = o.AbilityType, Note = "wall" });
            }
        }
    }

    // ---------------------------------------------------------------- Flamestrike (Volcano / VolcanoEruption)
    /// <summary>Throw component landing (TimeUntilHit 1 s). Hit = vocabulary (Damage, EnergyGain, BuffType Stun for StunDuration) on enemies
    /// within Radius; rites Inferno (+InfernoDamage, InfernoDebuff) and EmberFire (ally shield) have no v410 evidence.</summary>
    public sealed class VolcanoScript : KitScript
    {
        readonly AshkaData d;
        public VolcanoScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Volcano", "VolcanoEruption" }; } }
        public override string Mechanism { get { return "Throw landing; enemies within Radius: Damage+EnergyGain+Stun(StunDuration); Inferno/EmberFire rite hooks"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            var v = HitVocabulary.From(o.Type);
            bool inferno = ctx.HasRite(o.Owner, d.InfernoRite), ember = ctx.HasRite(o.Owner, d.EmberFireRite);
            foreach (var c in ctx.Characters)
            {
                if (c.IsDead || V2.Dist(c.Position, at) > r + c.SpellCollisionRadius) continue;
                if (c.Team != o.Team && !c.IsUnHitable)
                {
                    v.Emit(ctx, o, c, c.Position - at, extraDamage: inferno ? d.InfernoDamage : 0);
                    if (inferno) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = d.Ignite, Cause = o.Id, Note = "Inferno" });
                }
                else if (c.Team == o.Team && ember)
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = d.EmberFireBuff, Amount = d.EmberFireShield, Duration = d.EmberFireDuration, Cause = o.Id, Note = "EmberFire" });
            }
        }
    }

    // ---------------------------------------------------------------- Infernal Displacement (ultimate)
    /// <summary>TravelBuff (CalculateTargetOnSpawn, MinRange=MaxRange 10, Duration 0.8). Bespoke: spawns its AreaSpell trail at the start;
    /// enemies within Radius of the flight path are hit once (HitList): Damage, BuffType2 FlyingStun (StunDuration), BuffType Ignite;
    /// RagingFire rite grants RagingFireBuff on arrival (no v410 evidence).</summary>
    public sealed class InfernalDisplacementScript : KitScript
    {
        readonly AshkaData d;
        public InfernalDisplacementScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "InfernalDisplacement" }; } }
        public override string Mechanism { get { return "TravelBuff; spawn AreaSpell trail at start; path Radius hit once per target: Damage, FlyingStun, Ignite; RagingFire on arrival"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            o.Scratch["last"] = p;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = o.Type.TypeId("AreaSpell"), Position = p, Direction = o.State.Vec("Direction"), Cause = o.Id, AbilityType = o.AbilityType, Note = "trail" });
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var a = o.Get("last", p); o.Scratch["last"] = p;
            var hit = o.Get<HashSet<EntityId>>("hit", null); if (hit == null) o.Scratch["hit"] = hit = new HashSet<EntityId>();
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!AshkaData.Enemy(c, o.Team) || hit.Contains(c.Id) || !RetailGeometry.ThickLine(c.Position, c.SpellCollisionRadius, a, p, r, false)) continue;
                hit.Add(c.Id);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = o.Type.Single("Damage"), Cause = o.Id, AbilityType = o.AbilityType });
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = o.Type.TypeId("BuffType2"), Duration = o.Type.Single("StunDuration"), Cause = o.Id, AbilityType = o.AbilityType });
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = o.Type.TypeId("BuffType"), Cause = o.Id, AbilityType = o.AbilityType });
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (ctx.HasRite(o.Owner, d.RagingFireRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = d.RagingFireBuff, Duration = d.RagingFireDuration, Cause = o.Id, Note = "RagingFire" });
        }
    }

    /// <summary>AreaObject line StartPosition-Position (Radius); Ticks (TickOnImpact False: (k+1)*Duration/TickCount) deal DamagePerTick to
    /// enemies inside and apply BuffType (Ignite) no sooner than MinimumReapplyDuration per target; LastTick removal.</summary>
    public sealed class InfernalLineAreaScript : KitScript
    {
        readonly AshkaData d;
        public InfernalLineAreaScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "InfernalDisplacementLineArea" }; } }
        public override string Mechanism { get { return "AreaObject trail line; Ticks deal DamagePerTick + Ignite (MinimumReapplyDuration) to enemies inside; LastTick removal"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount"); float dur = o.Type.Single("Duration");
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            if (fire <= 0) return;
            var a = o.State.Vec("StartPosition"); var b = o.State.Vec("Position");
            float r = o.State.Float("Radius", 1.6f);
            foreach (var c in ctx.Characters)
            {
                if (!AshkaData.Enemy(c, o.Team) || !RetailGeometry.ThickLine(c.Position, c.SpellCollisionRadius, a, b, r, false)) continue;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = o.Type.Single("DamagePerTick") * fire, Cause = o.Id, AbilityType = o.AbilityType });
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = o.Type.TypeId("BuffType"), Cause = o.Id, AbilityType = o.AbilityType });
            }
            if (o.Get("ticks", 0) >= n) ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "LastTick" });
        }
    }

    // ---------------------------------------------------------------- buffs
    /// <summary>Ticks (TickOnImpact: 0, D/3, 2D/3, D for Duration 4.5, TickCount 4; first tick on spawn+1) deal Damage per tick (Effects B8);
    /// Magma adds BonusDamage to the impact tick (measured);
    /// DestroyAfterTicks. WasReapplied is server-only bookkeeping of the replacement (Effects B4) and has no wire effect.
    /// Magma's MagmaSlowFactor is a MovementSpeed modification handled by the Effects fold (rites gate predicts the constant).</summary>
    public sealed class IgniteScript : KitScript
    {
        readonly AshkaData d;
        public IgniteScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Ignite" }; } }
        public override string Mechanism { get { return "Ticks DoT: Damage per TickOnImpact tick (first on spawn+1); WasReapplied = replaced a live Ignite; Magma BonusDamage on the impact tick of a fresh Ignite"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            // WasReapplied (server-only state): this instance replaced a live Ignite on the target (Effects B4 replacement).
            o.State["WasReapplied"] = ctx.BuffsOn(o.Target).Any(b => b.TypeId == o.Type.Id && b.Id != o.Id);
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            int n = o.Type.Int("TickCount");
            int before = o.Get("ticks", 0);
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), !AshkaKit.Measured.IgniteTicksOnSpawnTick);
            float bonus = AshkaKit.Measured.MagmaBonusOnImpactTick && before == 0 && fire > 0 && !o.State.Bool("WasReapplied") && o.Type.Bool("TickOnImpact") && ctx.HasRite(o.Owner, d.MagmaRite) ? d.MagmaBonusDamage : 0;
            if (fire > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = o.Target, Amount = o.Type.Single("Damage") * fire + bonus, Cause = o.Id, AbilityType = o.AbilityType, Note = bonus > 0 ? "tick+Magma" : "tick" });
            if (o.Get("ticks", 0) >= n && !o.Get("done", false)) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "TicksDone" }); }
        }
    }

    /// <summary>FireWardBuff / EmberFireBuff: the buff's Modification is a Shield grant whose amount lives on the rite
    /// (FireWardShieldAmount, ShieldValue); the shield is granted on spawn and the rest removed with the buff.</summary>
    public sealed class ShieldBuffScript : KitScript
    {
        readonly AshkaData d;
        public ShieldBuffScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FireWardBuff", "EmberFireBuff" }; } }
        public override string Mechanism { get { return "Buff Modification = Shield +rite amount (FireWardShieldAmount / ShieldValue) on spawn, removed with the buff"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            float amt = o.Type.Id == d.FireWardBuff ? d.FireWardShield : d.EmberFireShield;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Target, Amount = amt, Duration = o.State.Float("Duration", o.Type.Single("Duration")), Cause = o.Id });
        }
    }

    /// <summary>BlazeBuff / BlazeNewBuff / BurningFeetBuff (EmpoweredAbility) and SearingFireBuff / RagingFireBuff (Ability1): slot 1 becomes
    /// the empowered ability while the buff lives; the heavy projectile's spawn consumes it (HeavyFireballScript). Haste is the Effects fold.</summary>
    public sealed class EmpowerBuffScript : KitScript
    {
        readonly AshkaData d;
        public EmpowerBuffScript(AshkaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BlazeBuff", "BlazeNewBuff", "BurningFeetBuff", "SearingFireBuff", "RagingFireBuff" }; } }
        public override string Mechanism { get { return "Slot 1 swapped to EmpoweredAbility/Ability1 while live, restored on removal; consumed by the empowered cast"; } }
        static int Ability(RetailType t) { int a = t.TypeId("EmpoweredAbility"); return a != 0 ? a : t.TypeId("Ability1"); }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        { ctx.Emit(new KitEffect { Kind = KitEffectKind.SwapAbility, Target = o.Target, TypeId = Ability(o.Type), Amount = 0, Cause = o.Id }); }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        { ctx.Emit(new KitEffect { Kind = KitEffectKind.SwapAbility, Target = o.Target, TypeId = 0, Amount = 0, Cause = o.Id, Note = reason }); }
    }
}
