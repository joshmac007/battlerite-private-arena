// Pearl kit scripts on the data-driven host. NOTE: Pearl's retail folder is Characters\Inquisitor (champion type Inquisitor, 44962063).
// Only the bespoke residue lives here: flights (Projectile component), throws (Strikes Throw: BubbleBarrierThrow / UnstableBubbleThrow /
// Jaws create their area), Dive motion (Movement TravelBuff), channel ticks (HealingWaveChannel spawns HealingWave), buff timing and
// stat folds come from the family components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are
// switches in PearlKit.Measured, settled by PearlGate on the v409 replays (outputs/Data host - Pearl kit gate.json; Pearl has no v410
// recording, v409 gameplay data is identical, see Data host - v409 round trip.json).
//
// Install: PearlKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Pearl
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Inquisitor.</summary>
    public sealed class PearlData
    {
        public const string Folder = @"Characters\Inquisitor";
        public readonly RetailCatalog Cat;
        public readonly RetailType VolatileWaterCharged, TsunamiProjectile, BubbleShield, BubbleBarrierArea, OceanSageArea, UnstableBubbleArea, JawsArea,
            JawsSwallowed, HealingWave, HealingFountainWave, TastyFishObject, TastyFishBuff, TidalWaveTrance;
        public readonly int SoakingWetRite, RipplingWatersRite, SplashDamageRite, FountainRite, SpringWaterRite, OceanTideRite, RiptideRite, SeaBubbleRite,
            GushRite, TsunamiRite, TastyFishRite, WaterWalkRite, TerrorRite, OceanSageRite;
        public readonly float SoakingWetSilence, RipplingBonusDamage, RipplingBonusRange, SplashRadius, FountainRadius, SpringAreaHealing, SpringSelfHealing,
            SpringRadius, RiptideDamage, RiptideDuration, RiptideRadius, TsunamiRadiusModifier, WaterWalkDuration, WaterWalkFactor, TerrorDuration, TerrorSlow, TerrorRangeBonus;
        public readonly int RiptideBuff, WaterWalkBuff, TerrorBuff;
        // receiver-side healing reductions (other kits' buffs + rites)
        readonly int toxicBoltDebuff, weakeningToxicRite, sandsOfTimeBuff, dehydrationRite; readonly float weakeningToxicReduction, dehydrationReduction;

        /// <summary>Live Pearl barrier areas (BubbleBarrierArea / OceanSageWaterBarrierArea / UnstableBubbleArea), tracked by the barrier script's OnSpawn/OnRemoved.</summary>
        public readonly Dictionary<EntityId, KitObject> Barriers = new Dictionary<EntityId, KitObject>();

        public PearlData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            VolatileWaterCharged = T("VolatileWaterCharged"); TsunamiProjectile = T("TsunamiProjectile"); BubbleShield = T("BubbleShield");
            BubbleBarrierArea = T("BubbleBarrierArea"); OceanSageArea = T("OceanSageWaterBarrierArea"); UnstableBubbleArea = T("UnstableBubbleArea");
            JawsArea = T("JawsArea"); JawsSwallowed = T("JawsSwallowedDebuff"); HealingWave = T("HealingWave"); HealingFountainWave = T("HealingFountainWave");
            TastyFishObject = T("TastyFishObject"); TastyFishBuff = T("TastyFishBuff"); TidalWaveTrance = T("TidalWaveTrance");
            var sw = T("SoakingWetUpgrade"); SoakingWetRite = sw.Id; SoakingWetSilence = sw.Single("SoakingWetSilenceDuration");
            var rw = T("RipplingWatersUpgrade"); RipplingWatersRite = rw.Id; RipplingBonusDamage = rw.Single("BonusDamage"); RipplingBonusRange = rw.Single("BonusRange");
            var sd = T("SplashDamageUpgrade"); SplashDamageRite = sd.Id; SplashRadius = sd.Single("SplashDamageRadius");
            var fo = T("FountainUpgrade"); FountainRite = fo.Id; FountainRadius = fo.Single("FountainRadius");
            var sp = T("SpringWaterUpgrade"); SpringWaterRite = sp.Id; SpringAreaHealing = sp.Single("AreaHealing"); SpringSelfHealing = sp.Single("SelfHealing"); SpringRadius = sp.Single("Radius");
            OceanTideRite = T("OceanTideUpgrade").Id;
            var rt = T("RiptideUpgrade"); RiptideRite = rt.Id; RiptideDamage = rt.Single("Damage"); RiptideBuff = rt.TypeId("BuffType"); RiptideDuration = rt.Single("BuffDuration"); RiptideRadius = rt.Single("Radius");
            SeaBubbleRite = T("SeaBubbleUpgrade").Id; GushRite = T("GushUpgrade").Id;
            var ts = T("TsunamiUpgrade"); TsunamiRite = ts.Id; TsunamiRadiusModifier = ts.Single("RadiusModifier");
            TastyFishRite = T("TastyFishUpgrade").Id;
            var ww = T("WaterWalkNewUpgrade"); WaterWalkRite = ww.Id; WaterWalkBuff = ww.TypeId("BuffType"); WaterWalkDuration = ww.Single("BuffDuration"); WaterWalkFactor = ww.Single("BuffFactor");
            var td = T("TerrorOfTheDeepUpgrade"); TerrorRite = td.Id; TerrorBuff = td.TypeId("BuffType"); TerrorDuration = td.Single("BuffDuration"); TerrorSlow = td.Single("SlowFactor"); TerrorRangeBonus = td.Single("RangeBonus");
            OceanSageRite = T("OceanSageUpgrade").Id;
            var tb = cat.Find("ToxicBoltDebuff"); toxicBoltDebuff = tb != null ? tb.Id : 0;
            var wt = cat.Find("WeakeningToxicUpgrade"); weakeningToxicRite = wt != null ? wt.Id : 0; weakeningToxicReduction = wt != null ? wt.Single("WeakeningToxicHealingModifier") : 0;
            var sot = cat.Find("SandsOfTimeBuff"); sandsOfTimeBuff = sot != null ? sot.Id : 0;
            var dh = cat.Find("DehydrationNewUpgrade"); dehydrationRite = dh != null ? dh.Id : 0; dehydrationReduction = dh != null ? dh.Single("IncomingHealingReduction") : 0;
        }

        /// <summary>Champion or ArenaDummy (EnergyGain / debuffs apply to characters, not to Living objects).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy")); }
        /// <summary>True while <paramref name="id"/> holds a displacement buff (TravelBuff, Knockback, Dash family).</summary>
        public bool Displaced(IKitContext ctx, EntityId id)
        {
            foreach (var b in ctx.BuffsOn(id)) { RetailType bt; if (Cat.TryGet(b.TypeId, out bt) && (bt.Is("TravelBuff") || bt.Is("Knockback") || bt.Is("Dash"))) return true; }
            return false;
        }
        public bool IsChampion(CharacterView c) { RetailType t; return Cat.TryGet(c.TypeId, out t) && t.Is("Character"); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }
        public static Vector2 PoseOf(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }

        /// <summary>Measured: the owner's TastyFishBuff raises its outgoing damage by DamageFactor (Volatile Water 15 -> 18, charged 22 -> 26.4).</summary>
        public float DamageFactor(IKitContext ctx, EntityId owner)
        {
            if (!PearlKit.Measured.TastyFishDamage) return 1;
            foreach (var b in ctx.BuffsOn(owner)) if (b.TypeId == TastyFishBuff.Id) return 1 + TastyFishBuff.Single("DamageFactor");
            return 1;
        }
        /// <summary>Receiver healing reductions (measured, additive): buffs with a HealingReduction constant (Penitence 0.25), Lucie's
        /// ToxicBoltDebuff when its owner has WeakeningToxic (0.2), Oldur's SandsOfTimeBuff when its owner has Dehydration (0.25).</summary>
        public float ReceivedReduction(IKitContext ctx, EntityId target, bool constantBuffs = true)
        {
            if (!PearlKit.Measured.HealingReductions) return 0;
            float r = 0;
            foreach (var b in ctx.BuffsOn(target))
            {
                RetailType bt;
                if (b.TypeId == toxicBoltDebuff) { if (ctx.HasRite(b.Owner, weakeningToxicRite)) r += weakeningToxicReduction; }
                else if (b.TypeId == sandsOfTimeBuff) { if (ctx.HasRite(b.Owner, dehydrationRite)) r += dehydrationReduction; }
                else if (constantBuffs && Cat.TryGet(b.TypeId, out bt) && bt.HasConst("HealingReduction")) r += bt.Single("HealingReduction");
            }
            return r;
        }
        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            RetailType tt; int tid = ctx.TypeIdOf(target);
            bool character = tid == 0 || (Cat.TryGet(tid, out tt) && (tt.Is("Character") || tt.Name == "ArenaDummy"));
            // host (ApplyOwnModifiers off): HitModifiers applies TastyFishBuff DamageFactor
            if (PearlKit.ApplyOwnModifiers && (character || !PearlKit.Measured.TastyFishCharactersOnly)) amount *= DamageFactor(ctx, o.Owner);
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            // host (ApplyOwnModifiers off): HitModifiers applies HealingReduction-constant buffs (Penitence); the rite-keyed ones stay here
            amount *= Math.Max(0, 1 - ReceivedReduction(ctx, target, PearlKit.ApplyOwnModifiers));
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public static void Energy(IKitContext ctx, KitObject o, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id, Note = note });
        }
        public static void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration = 0, float amount = 0, string note = null)
        {
            if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public static void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir, float range = -1, float duration = -1)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Norm(dir); float r = range >= 0 ? range : s.Range;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = duration >= 0 ? duration : s.Duration,
                Position = target.Position + d * r, Direction = d, Amount = r, Cause = o.Id, AbilityType = o.AbilityType });
        }
        public static Vector2 ProjectilePos(KitObject o)
        {
            var p = o.Component as Projectile; if (p != null) return p.Position;
            return o.State.Vec("Position");
        }
        /// <summary>Centre of an area object (synced Position).</summary>
        public static Vector2 AreaPos(KitObject o) { return o.State.Vec("Position"); }
    }

    public static class PearlKit
    {
        public static PearlData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Off (default): the host applies the shared damage/heal modifier rule (Effects HitModifiers.Factor) to this kit's effects, so the kit
        /// leaves out the multipliers that rule covers. The kit gate runs scripts without the host and turns this on to keep its own multipliers.</summary>
        public static bool ApplyOwnModifiers = false;

        /// <summary>Measured switches (settled by PearlGate on the v409 replays; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>EnergyGain only for hits on characters (champions / dummies), not Living objects.</summary>
            public static bool EnergyOnCharactersOnly = true;
            /// <summary>HealingWave heals only the nearest ally within Radius (shared AOEProjectile rule, Nourish / HealingPotion); else every ally.</summary>
            public static bool WaveSingleTarget = true;
            /// <summary>HealingWave energy = floor(EnergyGain x effective heal / HealAmount) (Nourish rule); else EnergyGain per landing that heals.</summary>
            public static bool WaveEnergyScales = true;
            /// <summary>HealingWave also heals Pearl herself (AllowSelfCast True).</summary>
            public static bool WaveHealsSelf = true;
            /// <summary>HealingFountainWave gives EnergyGain too (measured false: Pearl's Energy does not rise on fountain heals).</summary>
            public static bool FountainEnergy = false;
            /// <summary>Fountain: every HealingWave landing spawns a HealingFountainWave at its TargetPosition aimed at the nearest other allied
            /// champion within FountainRadius (0 = nearest to the landing, 1 = nearest to Pearl).</summary>
            public static float FountainPick = 0;
            /// <summary>The fountain wave may target and heal Pearl (it skips the ally the HealingWave healed, not Pearl; measured: Pearl +2 / +1.6 with ToxicBolt).</summary>
            public static bool FountainToPearl = true;
            /// <summary>HealingFountainWave heals Pearl when she is the nearest ally (its AllowSelfCast False does not exclude her).</summary>
            public static bool FountainHealsSelf = true;
            /// <summary>SpringWater area heal tests distance &lt;= Radius + SpellCollisionRadius (else Radius only).</summary>
            public static bool SpringUsesCollisionRadius = true;
            /// <summary>Barrier Gravity for enemies touching a full-grown barrier is applied on the next tick (pre-move pose test in OnTick).</summary>
            public static bool GravityPreMove = true;
            /// <summary>Fountain only after a landing that healed someone (else every landing).</summary>
            public static bool FountainNeedsHeal = true;
            /// <summary>VolatileWaterCharged knockback distance: 0 = KnockbackRange; 1 = travel / KnockbackDistanceMultiplier floored at KnockbackRange beyond MinDistanceKnockback.</summary>
            public static float ChargedKnockbackMode = 0;
            /// <summary>RipplingWaters: a Volatile Water that passed through a Pearl barrier deals +BonusDamage.</summary>
            public static bool RipplingThroughBarrier = true;
            /// <summary>SplashDamage: a charged hit also damages other enemies within SplashDamageRadius of the hit target.</summary>
            public static bool SplashOthers = true;
            /// <summary>Unstable Bubble detonates on removal (Duration) on enemies within RadiusEnd (+SpellCollisionRadius).</summary>
            public static bool UnstablePopOnRemoval = true;
            /// <summary>Tidal Wave trigger also heals Pearl (Healing).</summary>
            public static bool TidalHealsSelf = true;
            /// <summary>Tsunami: the trigger fires a TsunamiProjectile at every enemy champion within PotentialAttackerRadius (from Pearl + SpawnOffset).</summary>
            public static bool TsunamiAtEveryEnemy = true;
            /// <summary>Tsunami targets enemy champions within the TsunamiProjectile Range (measured: 4.8-5.8 m fired, 7.5-10 m not); else PotentialAttackerRadius.</summary>
            public static bool TsunamiReachIsRange = true;
            /// <summary>Fountain target within FountainRadius + SpellCollisionRadius of the landing (measured 5.35 m fired).</summary>
            public static bool FountainUsesCollisionRadius = true;
            /// <summary>Barrier growth pushes test pre-move poses on the next tick (OnTick) instead of post-move poses (OnMoved).</summary>
            public static bool PushPreMove = false;
            /// <summary>Barrier pushes Living objects too (MirrorImage, RiteOf* objects); Gravity only on characters (champions, dummies).</summary>
            public static bool BarrierPushesObjects = true;
            /// <summary>Healing wave energy scale denominator is the heal after receiver reductions (ToxicBolt 5.6 heal still gives 2).</summary>
            public static bool EnergyScaleAfterReduction = true;
            /// <summary>Tsunami scales the trigger Radius by RadiusModifier.</summary>
            public static bool TsunamiShrinksRadius = true;
            /// <summary>Scaled energy rounding of EnergyGain x healed / HealAmount: 0 floor, 1 round half up, 2 ceil.</summary>
            public static float EnergyRounding = 1;
            /// <summary>TastyFishBuff DamageFactor raises the holder's damage.</summary>
            public static bool TastyFishDamage = true;
            /// <summary>A character under a displacement (TravelBuff such as Dive / FrogLeap, Knockback, Dash) cannot pick up a TastyFish.</summary>
            public static bool FishNotWhileDisplaced = true;
            /// <summary>The TastyFish damage factor only applies to hits on characters (RiteOf* objects take plain 15).</summary>
            public static bool TastyFishCharactersOnly = true;
            /// <summary>Receiver healing reductions (Penitence, WeakeningToxic, Dehydration).</summary>
            public static bool HealingReductions = true;
            /// <summary>Dive lands (SpringWater / Riptide / OceanTide) at age PreWaitTime + Duration (+ this many frames of look-ahead), not at the removal.</summary>
            public static float DiveLandFrames = 0;
            /// <summary>Barrier growth push (measured fit): factor = 1 - (1 - MinFactor) x (age - PushOffset) / SizeIncreaseTimer (>= MinFactor);
            /// distance = KnockbackRange x factor, Duration = KnockbackDuration x factor floored to 0.01 s. Offset 0.05 s fits 1.94/1.64/1.33/1.03 m
            /// at ages 34/68/102/135 ms (BubbleBarrier) and 1.40/1.18/0.96 m (OceanSage).</summary>
            public static float BarrierPushOffset = 0.05f;
            /// <summary>Barrier push Duration floored to 0.01 s (else unrounded).</summary>
            public static bool BarrierDurationFloor = true;
            /// <summary>Barrier pushes allies (Pearl included) too; Gravity only on enemies.</summary>
            public static bool BarrierPushesAllies = true;
            /// <summary>TastyFish pickup heal: Healing for another ally, Healing2 for Pearl herself (else Healing for all).</summary>
            public static bool FishSelfHealing2 = false;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(PearlKit).Assembly.GetTypes())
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
            Data = new PearlData(cat);
            Scripts.AddRange(new KitScript[] {
                new VolatileWaterScript(Data), new HealingWaveScript(Data), new BubbleShieldTargetScript(Data), new DiveScript(Data),
                new BarrierScript(Data), new TastyFishScript(Data), new TidalWaveScript(Data), new JawsAreaScript(Data), new JawsSwallowedScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Volatile Water (M1) / charged / Tsunami projectile
    /// <summary>Projectile flight. Enemy hit: Damage (+RipplingWaters BonusDamage after crossing a Pearl barrier) + EnergyGain (characters).
    /// Charged: DebuffType Silence DebuffDuration (SoakingWet: SoakingWetSilenceDuration), knockback along Direction, SplashDamage rite:
    /// Damage to other enemies within SplashDamageRadius.</summary>
    public sealed class VolatileWaterScript : KitScript
    {
        readonly PearlData d;
        public VolatileWaterScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "VolatileWaterHeavy", "VolatileWaterCharged", "TsunamiProjectile" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage(+RipplingWaters)+EnergyGain; charged: Silence (SoakingWet), knockback, SplashDamage"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (!PearlKit.Measured.RipplingThroughBarrier || o.Get("rippled", false) || d.Barriers.Count == 0) return;
            var p = PearlData.ProjectilePos(o);
            foreach (var b in d.Barriers.Values)
                if (b.Owner == o.Owner && b.Type.Id != d.UnstableBubbleArea.Id && V2.Dist(PearlData.AreaPos(b), p) <= b.Type.Single("RadiusEnd")) { o.Scratch["rippled"] = true; break; }
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ch = d.IsCharacter(target);
            float dmg = o.Type.Single("Damage");
            bool rippled = o.Get("rippled", false) && o.Type.HasConst("UpgradeRipplingWaters") && ctx.HasRite(o.Owner, d.RipplingWatersRite);
            if (rippled) dmg += d.RipplingBonusDamage;
            d.Damage(ctx, o, target.Id, dmg, rippled ? "Rippling" : null);
            if (ch || !PearlKit.Measured.EnergyOnCharactersOnly) PearlData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (o.Type.Id != d.VolatileWaterCharged.Id) return;
            if (ch)
            {
                float sil = ctx.HasRite(o.Owner, d.SoakingWetRite) ? d.SoakingWetSilence : o.Type.Single("DebuffDuration");
                PearlData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), sil, 0, "Silence");
            }
            PearlData.Knockback(ctx, o, target, KnockbackRules.For(o.Type), o.State.Vec("Direction"), KnockbackDistance(o));
            if (PearlKit.Measured.SplashOthers && ctx.HasRite(o.Owner, d.SplashDamageRite))
                foreach (var c in ctx.Characters)
                    if (c.Id != target.Id && PearlData.Enemy(c, o.Team) && V2.Dist(c.Position, target.Position) <= d.SplashRadius + c.SpellCollisionRadius)
                        d.Damage(ctx, o, c.Id, dmg, "Splash");
        }
        public static float KnockbackDistance(KitObject o)
        {
            float r = o.Type.Single("KnockbackRange");
            if (PearlKit.Measured.ChargedKnockbackMode == 0) return r;
            var p = o.Component as Projectile; float travel = p != null ? V2.Dist(p.Position, p.StartPosition) : 0;
            float min = o.Type.Single("MinDistanceKnockback"), mul = o.Type.Single("KnockbackDistanceMultiplier");
            return travel <= min ? r : Math.Max(r, travel / mul);
        }
    }

    // ---------------------------------------------------------------- Healing Wave (channel ticks spawn HealingWave AOEProjectiles)
    /// <summary>AOEProjectile; lands on the host's removal: ally (nearest, measured) within Radius (+SpellCollisionRadius) of TargetPosition
    /// gets HealAmount; owner EnergyGain scaled by the effective heal (Nourish rule). Fountain rite: the landing spawns a HealingFountainWave
    /// (HealAmount 2, AllowSelfCast False, no energy) at TargetPosition aimed at the nearest other allied champion within FountainRadius.</summary>
    public sealed class HealingWaveScript : KitScript
    {
        readonly PearlData d;
        public HealingWaveScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HealingWave", "HealingFountainWave" }; } }
        public override string Mechanism { get { return "AOEProjectile; landing: nearest ally in Radius of TargetPosition: HealAmount; EnergyGain x healed/HealAmount; Fountain spawns HealingFountainWave"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Removed || o.Get("done", false)) return;
            o.Scratch["done"] = true;
            bool fountain = o.Type.Id == d.HealingFountainWave.Id;
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            bool self = fountain ? PearlKit.Measured.FountainHealsSelf : o.Type.Bool("AllowSelfCast", true) && PearlKit.Measured.WaveHealsSelf;
            var hits = new List<CharacterView>(); CharacterView best = default(CharacterView); float bestD = float.MaxValue;
            foreach (var c in ctx.Characters)
            {
                if (!PearlData.Ally(c, o.Team) || (!self && c.Id == o.Owner)) continue;
                float dist = V2.Dist(PearlData.PoseOf(ctx, c), at);
                if (dist > r + c.SpellCollisionRadius) continue;
                hits.Add(c); if (dist < bestD) { bestD = dist; best = c; }
            }
            if (PearlKit.Measured.WaveSingleTarget && hits.Count > 0) { hits.Clear(); hits.Add(best); }
            float amount = o.Type.Single("HealAmount");
            bool energyDone = fountain && !PearlKit.Measured.FountainEnergy;
            foreach (var c in hits)
            {
                d.Heal(ctx, o, c.Id, amount, "wave");
                if (!d.IsCharacter(c) || energyDone) continue;
                if (!PearlKit.Measured.WaveEnergyScales) energyDone = true;
                float denom = PearlKit.Measured.EnergyScaleAfterReduction ? amount * Math.Max(0.01f, 1 - d.ReceivedReduction(ctx, c.Id)) : amount;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = o.Type.Single("EnergyGain"), Cause = o.Id,
                    Duration = PearlKit.Measured.WaveEnergyScales ? denom : 0, Note = PearlKit.Measured.WaveEnergyScales ? "ScaleByHealed" : null });
            }
            if (fountain || !ctx.HasRite(o.Owner, d.FountainRite) || (PearlKit.Measured.FountainNeedsHeal && hits.Count == 0)) return;
            Vector2 ownerPos; var from = PearlKit.Measured.FountainPick == 1 && ctx.TryPosition(o.Owner, out ownerPos) ? ownerPos : at;
            CharacterView pick = default(CharacterView); float pd = float.MaxValue;
            foreach (var c in ctx.Characters)
            {
                if (!PearlData.Ally(c, o.Team) || !d.IsChampion(c) || hits.Any(h => h.Id == c.Id) || (!PearlKit.Measured.FountainToPearl && c.Id == o.Owner)) continue;
                float dist = V2.Dist(PearlData.PoseOf(ctx, c), from);
                if (dist <= d.FountainRadius + (PearlKit.Measured.FountainUsesCollisionRadius ? c.SpellCollisionRadius : 0) && dist < pd) { pd = dist; pick = c; }
            }
            if (pd == float.MaxValue) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.HealingFountainWave.Id, Position = at, Target = pick.Id, Direction = V2.Norm(PearlData.PoseOf(ctx, pick) - at),
                Cause = o.Id, AbilityType = o.AbilityType, Note = "Fountain" }.With("TargetPosition", PearlData.PoseOf(ctx, pick)));
        }
    }

    // ---------------------------------------------------------------- Bubble Shield (SingleTarget)
    /// <summary>SingleTarget (server-only object): its Target gets ApplyBuffType (BubbleShield, ShieldAmount for Duration).</summary>
    public sealed class BubbleShieldTargetScript : KitScript
    {
        readonly PearlData d;
        public BubbleShieldTargetScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BubbleShieldSingleTarget" }; } }
        public override string Mechanism { get { return "SingleTarget: Target gets BubbleShield (ShieldAmount, Duration)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.Target.IsNone) return;
            int b = o.Type.TypeId("ApplyBuffType"); RetailType bt;
            PearlData.Buff(ctx, o, o.Target, b, d.Cat.TryGet(b, out bt) ? bt.Single("Duration") : 0, d.Cat.TryGet(b, out bt) ? bt.Single("ShieldAmount") : 0, "Shield");
        }
    }

    // ---------------------------------------------------------------- Dive (TravelBuff)
    /// <summary>TravelBuff on Pearl (Movement). Landing at age PreWaitTime + Duration (measured; the buff lives PostWaitTime longer):
    /// SpringWater heals allies within Radius (AreaHealing) and Pearl (SelfHealing); Riptide: Damage + Immobilize (BuffDuration) on enemies
    /// within Radius; OceanTide: an OceanSageWaterBarrierArea at the landing.</summary>
    public sealed class DiveScript : KitScript
    {
        readonly PearlData d;
        public DiveScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Dive" }; } }
        public override string Mechanism { get { return "TravelBuff; landing (PreWaitTime + Duration): SpringWater heals, Riptide damage+Immobilize, OceanTide barrier"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (o.Get("landed", false)) return;
            float land = (o.Type.Single("PreWaitTime") + o.State.Float("Duration", o.Type.Single("Duration"))) * 1000f - PearlKit.Measured.DiveLandFrames * ctx.FrameMillis;
            if (ctx.NowMillis - o.SpawnMillis < land - 0.5f) return;
            o.Scratch["landed"] = true;
            Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            if (ctx.HasRite(o.Owner, d.SpringWaterRite))
            {
                d.Heal(ctx, o, o.Owner, d.SpringSelfHealing, "SpringWaterSelf");
                foreach (var c in ctx.Characters)
                    if (c.Id != o.Owner && PearlData.Ally(c, o.Team) && d.IsCharacter(c) && V2.Dist(PearlData.PoseOf(ctx, c), p) <= d.SpringRadius + (PearlKit.Measured.SpringUsesCollisionRadius ? c.SpellCollisionRadius : 0))
                        d.Heal(ctx, o, c.Id, d.SpringAreaHealing, "SpringWater");
            }
            if (ctx.HasRite(o.Owner, d.RiptideRite))
                foreach (var c in ctx.Characters)
                    if (PearlData.Enemy(c, o.Team) && V2.Dist(PearlData.PoseOf(ctx, c), p) <= d.RiptideRadius + c.SpellCollisionRadius)
                    {
                        d.Damage(ctx, o, c.Id, d.RiptideDamage, "Riptide");
                        if (d.IsCharacter(c)) PearlData.Buff(ctx, o, c.Id, d.RiptideBuff, d.RiptideDuration, 0, "Riptide");
                    }
            if (ctx.HasRite(o.Owner, d.OceanTideRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.OceanSageArea.Id, Position = p, Cause = o.Id, AbilityType = o.AbilityType, Note = "OceanTide" });
        }
    }

    // ---------------------------------------------------------------- Bubble Barrier areas (BubbleBarrier, OceanSage / OceanTide / SeaBubble, Unstable Bubble)
    /// <summary>AreaObject created by BubbleBarrierThrow / UnstableBubbleThrow (Strikes Throw) or OceanTide / SeaBubble. Radius grows linearly from
    /// RadiusStart to RadiusEnd over SizeIncreaseTimer; while growing every character it touches (pose within radius + SpellCollisionRadius; allies
    /// and Pearl too) is pushed out from the centre once (KnockbackType, distance/duration scaled by the measured growth factor) and enemies get
    /// BuffType (Gravity, Duration 0) while inside (re-applied after leaving RadiusRemove). Tracked for RipplingWaters. TastyFish rite:
    /// BubbleBarrierArea / UnstableBubbleArea spawn a TastyFishObject at their centre. UnstableBubbleArea pops at Duration: Damage + push.</summary>
    public sealed class BarrierScript : KitScript
    {
        readonly PearlData d;
        public BarrierScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BubbleBarrierArea", "OceanSageWaterBarrierArea", "UnstableBubbleArea" }; } }
        public override string Mechanism { get { return "AreaObject growing RadiusStart->RadiusEnd over SizeIncreaseTimer; touched characters pushed out once (growth-scaled), enemies Gravity; TastyFish spawn; Unstable pop Damage"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            d.Barriers[o.Id] = o;
            if (o.Type.Id != d.OceanSageArea.Id && ctx.HasRite(o.Owner, d.TastyFishRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.TastyFishObject.Id, Position = PearlData.AreaPos(o), Cause = o.Id, AbilityType = o.AbilityType, Note = "TastyFish" });
        }
        public static float Radius(KitObject o, float age)
        {
            float a = o.Type.Single("RadiusStart"), b = o.Type.Single("RadiusEnd"), T = o.Type.Single("SizeIncreaseTimer");
            return T > 0 ? a + (b - a) * Math.Min(1f, Math.Max(0f, age / T)) : b;
        }
        public static float PushFactor(KitObject o, float age)
        {
            float T = o.Type.Single("SizeIncreaseTimer"), min = o.Type.Single("MinFactor");
            return T > 0 ? Math.Max(min, 1 - (1 - min) * (age - PearlKit.Measured.BarrierPushOffset) / T) : 1;
        }
        public override void OnMoved(IKitContext ctx, KitObject o) { if (!PearlKit.Measured.PushPreMove) Push(ctx, o, true); }
        void Push(IKitContext ctx, KitObject o, bool post)
        {
            float age = (ctx.NowMillis - o.SpawnMillis) / 1000f; if (age <= 0) return;
            var at = PearlData.AreaPos(o); float R = Radius(o, age), T = o.Type.Single("SizeIncreaseTimer");
            var pushed = o.Get<HashSet<EntityId>>("pushed", null); if (pushed == null) o.Scratch["pushed"] = pushed = new HashSet<EntityId>();
            var grav = o.Get<HashSet<EntityId>>("grav", null); if (grav == null) o.Scratch["grav"] = grav = new HashSet<EntityId>();
            var spec = KnockbackRules.For(o.Type); float rr = o.Type.Single("RadiusRemove");
            foreach (var c in ctx.Characters)
            {
                if (c.IsDead || c.Id == o.Id || !(d.IsCharacter(c) || PearlKit.Measured.BarrierPushesObjects)) continue;
                bool enemy = c.Team != o.Team;
                if (enemy && c.IsUnHitable) continue;
                var p = post ? PearlData.PoseOf(ctx, c) : c.Position; float dist = V2.Dist(p, at);
                bool inside = dist <= R + c.SpellCollisionRadius;
                if (age < T && inside && !pushed.Contains(c.Id) && (enemy || PearlKit.Measured.BarrierPushesAllies))
                {
                    pushed.Add(c.Id);
                    float f = PushFactor(o, age), dur = o.Type.Single("KnockbackDuration") * f;
                    if (PearlKit.Measured.BarrierDurationFloor) dur = (float)Math.Floor(dur * 100 + 1e-3) / 100f;
                    var dir = dist > 1e-3f ? p - at : (ctx.AimOf(o.Owner) ?? new Vector2(0, 1));
                    PearlData.Knockback(ctx, o, c, spec, dir, o.Type.Single("KnockbackRange") * f, dur);
                }
                if (!enemy || !d.IsCharacter(c)) continue;
                bool pushedNow = pushed.Contains(c.Id) && age < T;
                if (PearlKit.Measured.GravityPreMove && !pushedNow) continue;   // edge contacts: OnTick
                Gravity(ctx, o, c, inside, dist, grav, rr);
            }
        }
        void Gravity(IKitContext ctx, KitObject o, CharacterView c, bool inside, float dist, HashSet<EntityId> grav, float rr)
        {
            if (inside && !grav.Contains(c.Id)) { grav.Add(c.Id); PearlData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), 0, 0, "Gravity"); }
            else if (grav.Contains(c.Id) && dist > rr + c.SpellCollisionRadius) grav.Remove(c.Id);
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (PearlKit.Measured.PushPreMove) Push(ctx, o, false);
            if (!PearlKit.Measured.GravityPreMove) return;
            float age = (ctx.NowMillis - o.SpawnMillis) / 1000f; if (age <= 0) return;
            var grav = o.Get<HashSet<EntityId>>("grav", null); if (grav == null) o.Scratch["grav"] = grav = new HashSet<EntityId>();
            var at = PearlData.AreaPos(o); float R = Radius(o, age), rr = o.Type.Single("RadiusRemove");
            foreach (var c in ctx.Characters)
            {
                if (c.IsDead || !d.IsCharacter(c) || c.Team == o.Team || c.IsUnHitable) continue;
                float dist = V2.Dist(c.Position, at);
                Gravity(ctx, o, c, dist <= R + c.SpellCollisionRadius, dist, grav, rr);
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            d.Barriers.Remove(o.Id);
            if (o.Type.Id != d.UnstableBubbleArea.Id || !PearlKit.Measured.UnstablePopOnRemoval || reason == KitRemoveReason.Removed) return;
            var at = PearlData.AreaPos(o); float r = o.Type.Single("RadiusEnd");
            var spec = KnockbackRules.For(o.Type);
            foreach (var c in ctx.Characters)
            {
                if (!PearlData.Enemy(c, o.Team)) continue;
                var p = PearlData.PoseOf(ctx, c);
                if (V2.Dist(p, at) > r + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                PearlData.Knockback(ctx, o, c, spec, p - at);
            }
        }
    }

    // ---------------------------------------------------------------- Tasty Fish (rite object)
    /// <summary>TastyFishObject (AreaObject, Duration 10): the first allied champion touching it (pre-move pose within its SpellCollisionRadius + the fish state Radius 0.6)
    /// picks it up: BuffType (TastyFishBuff, DamageFactor 0.2, Duration 4) + Healing (Healing2 when Pearl picks it, measured).</summary>
    public sealed class TastyFishScript : KitScript
    {
        readonly PearlData d;
        public TastyFishScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TastyFishObject" }; } }
        public override string Mechanism { get { return "pickup: first allied champion touching it gets TastyFishBuff + Healing (Healing2 for Pearl)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("picked", false) || ctx.NowMillis <= o.SpawnMillis) return;
            var at = PearlData.AreaPos(o); CharacterView pick = default(CharacterView); float best = float.MaxValue;
            float fr = o.State.Float("Radius", 0.6f);   // synced state Radius (default 0.6)
            foreach (var c in ctx.Characters)
            {
                if (!PearlData.Ally(c, o.Team) || !d.IsChampion(c) || (PearlKit.Measured.FishNotWhileDisplaced && d.Displaced(ctx, c.Id))) continue;
                float dist = V2.Dist(c.Position, at);   // pre-move pose (measured: dPre <= SpellCollisionRadius + 0.6)
                if (dist <= c.SpellCollisionRadius + fr && dist < best) { best = dist; pick = c; }
            }
            if (best == float.MaxValue) return;
            o.Scratch["picked"] = true;
            PearlData.Buff(ctx, o, pick.Id, o.Type.TypeId("BuffType"), 0, 0, "TastyFish");
            d.Heal(ctx, o, pick.Id, PearlKit.Measured.FishSelfHealing2 && pick.Id == o.Owner ? o.Type.Single("Healing2") : o.Type.Single("Healing"), "TastyFish");
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = pick.Id, Cause = o.Id, Note = KitRemoveReason.Consumed });
        }
    }

    // ---------------------------------------------------------------- Tidal Wave (counter)
    /// <summary>Trance (DirectHitCounter). Trigger (a negated hit; removal Triggered): enemies within Radius (Tsunami: x RadiusModifier) of Pearl:
    /// Damage + knockback (KnockbackRange, Influence) away from Pearl; EnergyGain once; Pearl heals Healing; Tsunami: a TsunamiProjectile from Pearl
    /// (+SpawnOffset) at every enemy champion within PotentialAttackerRadius.</summary>
    public sealed class TidalWaveScript : KitScript
    {
        readonly PearlData d;
        public TidalWaveScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TidalWaveTrance" }; } }
        public override string Mechanism { get { return "Trance; trigger: enemies in Radius: Damage + knockback; EnergyGain; self Healing; Tsunami projectiles"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit)
        {
            if (o.Get("triggered", false)) return;
            o.Scratch["triggered"] = true;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = o.Id, Cause = o.Id, Note = KitRemoveReason.Triggered });
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Blocked && reason != KitRemoveReason.Triggered) return;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            bool tsunami = ctx.HasRite(o.Owner, d.TsunamiRite);
            float r = o.Type.Single("Radius") * (tsunami && PearlKit.Measured.TsunamiShrinksRadius ? d.TsunamiRadiusModifier : 1);
            var spec = KnockbackRules.For(o.Type); bool any = false;
            foreach (var c in ctx.Characters)
            {
                if (!PearlData.Enemy(c, o.Team)) continue;
                var cp = PearlData.PoseOf(ctx, c);
                if (V2.Dist(cp, p) > r + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                PearlData.Knockback(ctx, o, c, spec, cp - p);
                if (d.IsCharacter(c)) any = true;
            }
            if (any) PearlData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (PearlKit.Measured.TidalHealsSelf) d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "Tidal");
            if (!tsunami || !PearlKit.Measured.TsunamiAtEveryEnemy) return;
            float reach = PearlKit.Measured.TsunamiReachIsRange ? d.TsunamiProjectile.Single("Range") : o.Type.Single("PotentialAttackerRadius"), off = (float)d.TsunamiProjectile.Vector2("SpawnOffset").Y;
            foreach (var c in ctx.Characters)
            {
                if (!PearlData.Enemy(c, o.Team) || !d.IsChampion(c)) continue;
                var cp = PearlData.PoseOf(ctx, c); if (V2.Dist(cp, p) > reach) continue;
                var dir = V2.Norm(cp - p);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.TsunamiProjectile.Id, Position = p + dir * off, Direction = dir, Target = c.Id, Cause = o.Id, AbilityType = o.AbilityType, Note = "Tsunami d=" + V2.Dist(cp, p).ToString("0.0") });
            }
        }
    }

    // ---------------------------------------------------------------- Jaws of the Deep (ultimate)
    /// <summary>JawsArea (created by the Jaws throw): spawn swallows enemies within the throw Radius (BuffType JawsSwallowedDebuff).</summary>
    public sealed class JawsAreaScript : KitScript
    {
        readonly PearlData d;
        public JawsAreaScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "JawsArea" }; } }
        public override string Mechanism { get { return "AreaObject; spawn: enemies within Jaws Radius get JawsSwallowedDebuff"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var at = PearlData.AreaPos(o); var jaws = d.Cat.Find("Jaws"); float r = jaws != null ? jaws.Single("Radius") : 2.6f;
            foreach (var c in ctx.Characters)
                if (PearlData.Enemy(c, o.Team) && V2.Dist(c.Position, at) <= r + c.SpellCollisionRadius)
                    PearlData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), 0, 0, "Swallowed");
        }
    }

    /// <summary>JawsSwallowedDebuff (TravelBuff on the victim): landing deals Damage to the holder; TerrorOfTheDeep: Slow (SlowFactor, BuffDuration).</summary>
    public sealed class JawsSwallowedScript : KitScript
    {
        readonly PearlData d;
        public JawsSwallowedScript(PearlData d) { this.d = d; }
        public override string[] Types { get { return new[] { "JawsSwallowedDebuff" }; } }
        public override string Mechanism { get { return "TravelBuff on the victim; landing: Damage; TerrorOfTheDeep Slow"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Removed) return;
            d.Damage(ctx, o, o.Target, o.Type.Single("Damage"), "Jaws");
            if (ctx.HasRite(o.Owner, d.TerrorRite)) PearlData.Buff(ctx, o, o.Target, d.TerrorBuff, d.TerrorDuration, d.TerrorSlow, "Slow");
        }
    }
}
