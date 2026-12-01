// Jamila kit scripts on the data-driven host. NOTE: Jamila's retail folder is Characters\Stalker (champion type Stalker, 1661996559 = ledger id).
// Only the bespoke residue lives here: melee hit lists (Strikes Melee), flights (Projectile component; ShadowStar bounces are new entities with
// FiredFrom), dash motion (Movement Dash; the host reports body contacts), buff timing and stat folds come from the family components. Every
// number is a retail constant read from Gameplay.go.bin by name; measured rules are switches in JamilaKit.Measured, settled by JamilaGate on the
// v409 replays (Jamila has no v410 recording; v409 gameplay data is identical, see Data host - v409 round trip.json).
//
// Install: JamilaKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Jamila
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Stalker.</summary>
    public sealed class JamilaData
    {
        public const string Folder = @"Characters\Stalker";
        public readonly RetailCatalog Cat;
        public readonly RetailType ShadowStar, TasteOfBloodReturn, BloodKunaiReturn, HookShotDash, PhantomCutBuff, ShadowStalkStealth, ShadowStalkImmaterial;
        public readonly int GoingForTheThroatRite, DeadlyStarRite, CrimsonBlurRite, ShroudOfShadowsRite, TasteOfBloodRite, DrawingBloodRite, CrippleRite,
            BurdeningWoundsRite, PhantomBladesRite, MomentumStrikeRite, PowerHookRite, AgileShadowRite, BladeSwirlRite, QuickStrikeRite, PushOffRite;
        public readonly float GftBonusDamage, GftBonusDuration, BurdeningBonusDuration, PhantomBladesBonus, DrawingBloodHealing, CrippleDuration, CrippleBonusDuration,
            MomentumBonusDamage, MomentumDuration, MomentumMinDuration, MomentumMaxDuration, PowerHookMin, PowerHookMax, CrimsonBlurDuration, CrimsonBlurFactor,
            ShroudDuration, AgileShadowBonus, DeadlyStarBonus, DeadlyBlowHeal, BladeSwirlDamage, BladeSwirlDebuffDuration, BladeSwirlRadius;
        public readonly int CrippleDebuff, MomentumDebuff, CrimsonBlurBuff, ShroudBuff, BladeSwirlDebuff, BladeSwirlSpell;
        public readonly double[] DeadlyStarDamage, TasteOfBloodHealing;
        /// <summary>Shadow Star bounce chain: (owner, target) -> hit index of the star that hit it (FiredFrom of the next bounce / LastTargetHit of
        /// a Taste of Blood return names that target).</summary>
        readonly Dictionary<long, int> starHits = new Dictionary<long, int>();

        public JamilaData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            ShadowStar = T("ShadowStar"); TasteOfBloodReturn = T("TasteOfBloodReturnProjectile"); BloodKunaiReturn = T("BloodKunaiReturnProjectile");
            HookShotDash = T("HookShotDash"); PhantomCutBuff = T("PhantomCutBuff"); ShadowStalkStealth = T("ShadowStalkStealth"); ShadowStalkImmaterial = T("ShadowStalkImmaterialBuff");
            var gft = T("GoingForTheThroatUpgrade"); GoingForTheThroatRite = gft.Id; GftBonusDamage = gft.Single("BonusDamage"); GftBonusDuration = gft.Single("BonusDuration");
            var ds = T("DeadlyStarUpgrade"); DeadlyStarRite = ds.Id; DeadlyStarDamage = ds.FloatList("DeadlyStarDamageList"); DeadlyStarBonus = ds.Single("BonusDamage");
            var cb = T("CrimsonBlurUpgrade"); CrimsonBlurRite = cb.Id; CrimsonBlurBuff = cb.TypeId("BuffType"); CrimsonBlurDuration = cb.Single("BuffDuration"); CrimsonBlurFactor = cb.Single("HasteFactor");
            var sh = T("ShroudOfShadowsUpgrade"); ShroudOfShadowsRite = sh.Id; ShroudBuff = sh.TypeId("BuffType"); ShroudDuration = sh.Single("Duration");
            var tb = T("TasteOfBloodUpgrade"); TasteOfBloodRite = tb.Id; TasteOfBloodHealing = tb.FloatList("HealingList");
            var db = T("DrawingBloodUpgrade"); DrawingBloodRite = db.Id; DrawingBloodHealing = db.Single("Healing"); DeadlyBlowHeal = T("DeadlyBlow").Single("Healing");
            var cr = T("CrippleUpgrade"); CrippleRite = cr.Id; CrippleDebuff = cr.TypeId("DebuffType"); CrippleDuration = cr.Single("DebuffDuration"); CrippleBonusDuration = cr.Single("BonusDuration");
            var bw = T("BurdeningWoundsUpgrade"); BurdeningWoundsRite = bw.Id; BurdeningBonusDuration = bw.Single("BonusDuration");
            var pb = T("PhantomBladesUpgrade"); PhantomBladesRite = pb.Id; PhantomBladesBonus = pb.Single("BonusDamage");
            var ms = T("MomentumStrikeUpgrade"); MomentumStrikeRite = ms.Id; MomentumBonusDamage = ms.Single("BonusDamage"); MomentumDebuff = ms.TypeId("DebuffType");
            MomentumDuration = ms.Single("DebuffDuration"); MomentumMinDuration = ms.Single("MinDuration"); MomentumMaxDuration = ms.Single("MaxDuration");
            var ph = T("PowerHookUpgrade"); PowerHookRite = ph.Id; PowerHookMin = ph.Single("MinDamage"); PowerHookMax = ph.Single("MaxDamage");
            var ag = T("AgileShadowUpgrade"); AgileShadowRite = ag.Id; AgileShadowBonus = ag.Single("BonusDuration");
            var bs = T("BladeSwirlUpgrade"); BladeSwirlRite = bs.Id; BladeSwirlDamage = bs.Single("Damage"); BladeSwirlDebuff = bs.TypeId("DebuffType"); BladeSwirlDebuffDuration = bs.Single("DebuffDuration");
            BladeSwirlRadius = bs.Single("Radius"); BladeSwirlSpell = bs.TypeId("SpellType");
            QuickStrikeRite = T("QuickStrikeUpgrade").Id; PushOffRite = T("PushOffUpgrade").Id;
        }

        static long Key(EntityId owner, EntityId target) { return ((long)owner.GetHashCode() << 32) ^ (uint)target.GetHashCode(); }
        public void RecordStarHit(EntityId owner, EntityId target, int index) { starHits[Key(owner, target)] = index; }
        public int StarHitIndex(EntityId owner, EntityId target) { int i; return starHits.TryGetValue(Key(owner, target), out i) ? i : -1; }

        /// <summary>Champion or ArenaDummy (EnergyGain and debuffs apply to characters, not to Living objects such as RiteOfMap objects).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy")); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static Vector2 PoseOf(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }

        public static void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public static void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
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
        public static void Knockback(IKitContext ctx, KitObject o, CharacterView target, int type, Vector2 dir, float range, float duration, string note = null)
        {
            if (type == 0) return; var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = type, Duration = duration, Position = target.Position + d * range,
                Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public static Vector2 ProjectilePos(KitObject o) { var p = o.Component as Projectile; return p != null ? p.Position : o.State.Vec("Position"); }

        /// <summary>Shared enemy-hit vocabulary: Damage (+bonus) and EnergyGain (characters only, measured EnergyOnCharactersOnly).</summary>
        public void Strike(IKitContext ctx, KitObject o, CharacterView target, float damage, float energy, string note = null)
        {
            Damage(ctx, o, target.Id, damage, note);
            if (IsCharacter(target) || !JamilaKit.Measured.EnergyOnCharactersOnly) Energy(ctx, o, energy, note);
        }
    }

    public static class JamilaKit
    {
        public static JamilaData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by JamilaGate on the v409 replays; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>EnergyGain only for hits on characters (champions / dummies), not Living objects.</summary>
            public static bool EnergyOnCharactersOnly = true;
            /// <summary>Hook Shot: Damage + EnergyGain land with the projectile hit (else with the HookShotDash end on TargetHit).</summary>
            public static bool HookDamageOnProjectile = true;
            /// <summary>Hook Shot: the HookShotDash end also deals its own Damage + EnergyGain (melee strike at the end).</summary>
            public static bool HookDashStrikes = true;
            /// <summary>The Hook Shot dash-end strike fires on the tick whose next frame reaches Duration (Ticks-style look-ahead).</summary>
            public static bool HookStrikeLookAhead = false;
            /// <summary>... else on the first tick whose age reaches Duration - HookStrikeEpsilonMs (measured 10 ms: Duration 0.21 fires at 6 ticks / 204 ms,
            /// 0.16 at 5 ticks / 170 ms).</summary>
            public static float HookStrikeEpsilonMs = 10f;
            /// <summary>The dash-end strike lands earlier when Jamila reaches StrikeRange (+ both collision radii) of TargetHit (post-move).</summary>
            public static bool HookStrikeOnReach = true;
            /// <summary>Elusive Strike damage scales MinDamage..MaxDamage with the synced Duration (charge) between MinDuration and the type Duration.</summary>
            public static bool ElusiveDamageByCharge = true;
            /// <summary>Phantom Cut (ShadowStrike debuff) deals its Damage (+Phantom Blades) to the holder when it runs out (Duration removal).</summary>
            public static bool PhantomCutDamageOnExpiry = true;
            /// <summary>Taste of Blood: the return projectile heals Jamila HealingList[bounce index] when it reaches her (removal).</summary>
            public static bool TasteOfBloodHealsOnReturn = true;
            /// <summary>Taste of Blood: the return is sent once, from the last hit of the chain (no further bounce), healing HealingList[hits - 1]
            /// (else from every hit).</summary>
            public static bool TasteOfBloodOnChainEnd = true;
            /// <summary>Quick Strike applies its KnockbackForce/KnockbackDuration knockback (measured false: 0/34 recorded).</summary>
            public static bool QuickStrikeKnockback = false;
            /// <summary>Shadow Stalk Trance: a counter (removal other than Duration) grants ShadowStalkStealth + ShadowStalkImmaterialBuff.</summary>
            public static bool TranceStealthOnCounter = true;
            /// <summary>Wall jump (ElusiveStrikeWall2) contacts deal no damage, only EnergyGain + Incapacitate.</summary>
            public static bool WallJumpEnergy = true;
            /// <summary>Cripple rite adds BonusDuration to the wall jump's Incapacitate.</summary>
            public static bool CrippleExtendsIncapacitate = true;
            /// <summary>Cripple rite: Elusive Strike contacts apply GradualSlow DebuffDuration.</summary>
            public static bool CrippleSlowsElusive = true;
            /// <summary>Hook Shot pull: the target is pulled toward Jamila by (distance - KnockbackRangeOffset) x PullShare over
            /// KnockbackDurationPerRange per metre.</summary>
            public static float PullShare = 0.5f;
            /// <summary>Hook Shot pull: the pulled distance is PullShare x (distance - PullOffsetFactor x KnockbackRangeOffset); Duration =
            /// (distance pulled + KnockbackRangeOffset) x KnockbackDurationPerRange (measured on |TargetPosition - P0| and the recorded Duration).</summary>
            public static float PullOffsetFactor = 2f;
            /// <summary>Floor the pull Duration to 0.01 s (recorded Durations are 0.01 multiples; measured false: the pre-move distance estimate is ~0.06 m off, flooring loses more).</summary>
            public static bool PullDurationFloor = false;
            /// <summary>The dash-end strike is skipped when Jamila (pre-move) is beyond StrikeRange + the target radius at Duration (measured false: 2/77 strikes kept; superseded by HookStrikeOnReach).</summary>
            public static bool HookStrikeNeedsRange = false;
            /// <summary>Deadly Star adds its BonusDamage to the base DamageList (23/17/11) instead of using DeadlyStarDamageList (21/15/9).</summary>
            public static bool DeadlyStarAddsBonus = true;
            /// <summary>Going for the Throat BonusDamage raises Deadly Blow's damage (measured false: 20 with the rite; its BonusDuration applies).</summary>
            public static bool GftBonusDamage = false;
            /// <summary>Deadly Blow heals Jamila its Healing (20) once per cast that hits.</summary>
            public static bool DeadlyBlowHeals = true;
            /// <summary>Phantom Strike ticks only hit enemies in front of the clone (Direction half-plane; measured false: every enemy within Range scores 86.34 vs 86.14).</summary>
            public static bool PhantomStrikeFrontOnly = false;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(JamilaKit).Assembly.GetTypes())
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
            Data = new JamilaData(cat);
            Scripts.AddRange(new KitScript[] {
                new AssassinsCutScript(Data), new ShadowStarScript(Data), new TasteOfBloodReturnScript(Data), new BloodKunaiScript(Data), new BloodKunaiReturnScript(Data),
                new HookShotScript(Data), new HookShotDashScript(Data), new ElusiveStrikeScript(Data), new ElusiveWallScript(Data), new PuncturingStrikeScript(Data),
                new QuickStrikeScript(Data), new TranceScript(Data), new ShadowStrikeScript(Data), new PhantomCutScript(Data), new DeadlyBlowScript(Data),
                new PhantomShadowDashScript(Data), new PhantomStrikeChannelScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Assassin's Cut (M1 chain)
    /// <summary>Melee hit list (Strikes). Each hit: Damage + EnergyGain (characters). AssassinsCut..Third are a two-blade line (UseLineCollision):
    /// the hit list holds a target once per blade; AssassinsCutFourth is the Radius 2.3 / Angle 110 finisher.</summary>
    public sealed class AssassinsCutScript : KitScript
    {
        readonly JamilaData d;
        public AssassinsCutScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AssassinsCut", "AssassinsCutSecond", "AssassinsCutThird", "AssassinsCutFourth" }; } }
        public override string Mechanism { get { return "Melee hit list; per hit Damage + EnergyGain (characters only)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Strike(ctx, o, target, o.Type.Single("Damage"), o.Type.Single("EnergyGain"));
        }
    }

    // ---------------------------------------------------------------- Shadow Star (M2)
    /// <summary>BouncingProjectile: each bounce is a new ShadowStar entity (FiredFrom = the previous target). Hit k (0-based): DamageList[k]
    /// (Deadly Star: DeadlyStarDamageList) + EnergyGain, Slow SlowFactor for SlowDuration (+Burdening Wounds BonusDuration). Taste of Blood:
    /// each hit sends a TasteOfBloodReturnProjectile to Jamila.</summary>
    public sealed class ShadowStarScript : KitScript
    {
        readonly JamilaData d;
        public ShadowStarScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShadowStar" }; } }
        public override string Mechanism { get { return "BouncingProjectile; hit k: DamageList[k] (DeadlyStar list) + EnergyGain, Slow SlowFactor/SlowDuration (+BurdeningWounds); TasteOfBlood return"; } }
        /// <summary>Bounce index: 0 for the cast star, else the index of the star that hit FiredFrom + 1 (resolved at hit time: the bounce is
        /// created on the tick of the previous hit).</summary>
        int IndexOf(KitObject o)
        {
            object k; if (o.Scratch.TryGetValue("k", out k)) return (int)k;
            var from = o.State.Id("FiredFrom");
            int i = from.IsNone ? 0 : Math.Max(0, d.StarHitIndex(o.Owner, from) + 1);
            o.Scratch["k"] = i; return i;
        }
        /// <summary>The chain continues when hit k+1 &lt; MaximumHits and another enemy character (not the one it came from) is within
        /// BounceTargetingRange of the target.</summary>
        bool CanBounce(IKitContext ctx, KitObject o, CharacterView target, int k)
        {
            if (k + 1 >= o.Type.Int("MaximumHits", 3)) return false;
            var from = o.State.Id("FiredFrom"); float r = o.Type.Single("BounceTargetingRange");
            foreach (var c in ctx.Characters)
                if (c.Id != target.Id && c.Id != from && JamilaData.Enemy(c, o.Team) && d.IsCharacter(c) && V2.Dist(c.Position, target.Position) <= r + c.SpellCollisionRadius) return true;
            return false;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            int k = IndexOf(o);
            bool deadly = ctx.HasRite(o.Owner, d.DeadlyStarRite);
            double[] list = deadly && !JamilaKit.Measured.DeadlyStarAddsBonus && d.DeadlyStarDamage.Length > 0 ? d.DeadlyStarDamage : o.Type.FloatList("DamageList");
            float dmg = (list.Length == 0 ? o.Type.Single("Damage") : (float)list[Math.Min(k, list.Length - 1)]) + (deadly && JamilaKit.Measured.DeadlyStarAddsBonus ? d.DeadlyStarBonus : 0);
            d.Strike(ctx, o, target, dmg, o.Type.Single("EnergyGain"));
            d.RecordStarHit(o.Owner, target.Id, k);
            if (!d.IsCharacter(target)) return;
            float dur = o.Type.Single("SlowDuration") + (ctx.HasRite(o.Owner, d.BurdeningWoundsRite) ? d.BurdeningBonusDuration : 0);
            JamilaData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), dur, o.Type.Single("SlowFactor"), "Slow");
            if (ctx.HasRite(o.Owner, d.TasteOfBloodRite) && d.TasteOfBloodReturn != null && (!JamilaKit.Measured.TasteOfBloodOnChainEnd || !CanBounce(ctx, o, target, k)))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.TasteOfBloodReturn.Id, Position = target.Position, Target = target.Id, Cause = o.Id, AbilityType = o.AbilityType, Note = "TasteOfBlood" });
        }
    }

    /// <summary>Taste of Blood return (homing to Jamila): reaching her (removal) heals HealingList[hit index of the star that hit LastTargetHit].</summary>
    public sealed class TasteOfBloodReturnScript : KitScript
    {
        readonly JamilaData d;
        public TasteOfBloodReturnScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TasteOfBloodReturnProjectile" }; } }
        public override string Mechanism { get { return "homing return; removal: heal owner TasteOfBlood HealingList[bounce index]"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            o.Scratch["k"] = Math.Max(0, d.StarHitIndex(o.Owner, o.State.Id("LastTargetHit")));
            if (!JamilaKit.Measured.TasteOfBloodHealsOnReturn || reason == KitRemoveReason.Removed) return;
            var l = d.TasteOfBloodHealing; if (l == null || l.Length == 0) return;
            JamilaData.Heal(ctx, o, o.Owner, (float)l[Math.Min(o.Get("k", 0), l.Length - 1)], "TasteOfBlood");
        }
    }

    // ---------------------------------------------------------------- Blood Kunai (EX M2)
    /// <summary>Projectile. Hit: Damage, Weaken (DebuffType) WeakenFactor for DebuffDuration; spawns ReturnProjectile, whose arrival heals Healing.</summary>
    public sealed class BloodKunaiScript : KitScript
    {
        readonly JamilaData d;
        public BloodKunaiScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BloodKunai" }; } }
        public override string Mechanism { get { return "Projectile; hit Damage, Weaken WeakenFactor/DebuffDuration; spawns BloodKunaiReturnProjectile"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Strike(ctx, o, target, o.Type.Single("Damage"), o.Type.Single("EnergyGain"));
            if (!d.IsCharacter(target)) return;
            JamilaData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), o.Type.Single("WeakenFactor"), "Weaken");
            int ret = o.Type.TypeId("ReturnProjectile");
            if (ret != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = ret, Position = target.Position, Target = target.Id, Cause = o.Id, AbilityType = o.AbilityType, Note = "return" });
        }
    }
    public sealed class BloodKunaiReturnScript : KitScript
    {
        readonly JamilaData d;
        public BloodKunaiReturnScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BloodKunaiReturnProjectile" }; } }
        public override string Mechanism { get { return "homing return; removal: heal owner Healing"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Removed) JamilaData.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "BloodKunai");
        }
    }

    // ---------------------------------------------------------------- Hook Shot (E)
    /// <summary>Projectile. Hit: Damage + EnergyGain; Jamila dashes (DashObject HookShotDash, the host creates it) while the target is pulled toward
    /// her (Knockback, Duration = KnockbackDurationPerRange x distance; measured share).</summary>
    public sealed class HookShotScript : KitScript
    {
        readonly JamilaData d;
        public HookShotScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HookShotProjectile", "HookShotExtendedProjectile" }; } }
        public override string Mechanism { get { return "Projectile; hit Damage+EnergyGain (+PowerHook by travel); target pulled toward Jamila (Knockback KnockbackDurationPerRange); HookShotDash by the host"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (JamilaKit.Measured.HookDamageOnProjectile) d.Strike(ctx, o, target, o.Type.Single("Damage") + PowerHook(ctx, o), o.Type.Single("EnergyGain"));
            Vector2 me; if (!ctx.TryPosition(o.Owner, out me)) return;
            var dir = me - target.Position; float dist = V2.Len(dir);
            float off = o.Type.Single("KnockbackRangeOffset");
            float range = Math.Max(0, (dist - JamilaKit.Measured.PullOffsetFactor * off) * JamilaKit.Measured.PullShare);
            float kdur = (range + off) * o.Type.Single("KnockbackDurationPerRange");
            if (JamilaKit.Measured.PullDurationFloor) kdur = (float)Math.Floor(kdur * 100 + 1e-3) / 100f;
            JamilaData.Knockback(ctx, o, target, o.Type.TypeId("KnockbackType"), dir, range, kdur, "pull");
        }
        float PowerHook(IKitContext ctx, KitObject o)
        {
            if (!ctx.HasRite(o.Owner, d.PowerHookRite)) return 0;
            var p = o.Component as Projectile; float range = o.State.Float("Range", o.Type.Single("Range"));
            float k = p != null && range > 0 ? Math.Min(1f, V2.Dist(p.Position, p.StartPosition) / range) : 1f;
            return d.PowerHookMin + (d.PowerHookMax - d.PowerHookMin) * k;
        }
    }

    /// <summary>HookShotDash (Movement Dash to TargetHit). End: optional strike (measured), Momentum Strike Immobilize on TargetHit.</summary>
    public sealed class HookShotDashScript : KitScript
    {
        readonly JamilaData d;
        public HookShotDashScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HookShotDash" }; } }
        public override string Mechanism { get { return "Dash to TargetHit; end: MomentumStrike Immobilize (+BonusDamage); measured strike"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            if (ctx.NowMillis - o.SpawnMillis + (JamilaKit.Measured.HookStrikeLookAhead ? ctx.FrameMillis : 0) < dur * 1000f - JamilaKit.Measured.HookStrikeEpsilonMs) return;
            End(ctx, o);
        }
        /// <summary>Measured: the strike lands on the first tick whose post-move distance to TargetHit is within StrikeRange + both
        /// SpellCollisionRadius (about 2.2 m), else at Duration.</summary>
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (!JamilaKit.Measured.HookStrikeOnReach || o.Get("done", false)) return;
            var tid = o.State.Id("TargetHit"); Vector2 me, tp; if (tid.IsNone || !ctx.TryPosition(o.Owner, out me) || !ctx.TryPosition(tid, out tp)) return;
            float rt = 0.5f, ro = 0.5f;
            foreach (var c in ctx.Characters) { if (c.Id == tid) rt = c.SpellCollisionRadius; if (c.Id == o.Owner) ro = c.SpellCollisionRadius; }
            if (V2.Dist(me, tp) <= o.Type.Single("StrikeRange") + rt + ro) End(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Removed || o.Get("done", false)) return;
            End(ctx, o);
        }
        void End(IKitContext ctx, KitObject o)
        {
            o.Scratch["done"] = true;
            var tid = o.State.Id("TargetHit"); if (tid.IsNone) return;
            CharacterView t = default(CharacterView); bool found = false;
            foreach (var c in ctx.Characters) if (c.Id == tid) { t = c; found = true; }
            if (!found || !JamilaData.Enemy(t, o.Team)) return;
            Vector2 me, tp;
            if (JamilaKit.Measured.HookStrikeNeedsRange && ctx.TryPosition(o.Owner, out me) && ctx.TryPosition(t.Id, out tp) && V2.Dist(me, tp) > o.Type.Single("StrikeRange") + t.SpellCollisionRadius) return;
            bool momentum = ctx.HasRite(o.Owner, d.MomentumStrikeRite);
            if (!JamilaKit.Measured.HookDamageOnProjectile || JamilaKit.Measured.HookDashStrikes) d.Strike(ctx, o, t, o.Type.Single("Damage") + (momentum ? d.MomentumBonusDamage : 0), o.Type.Single("EnergyGain"));
            if (momentum && d.IsCharacter(t)) JamilaData.Buff(ctx, o, t.Id, d.MomentumDebuff, d.MomentumDuration, 0, "MomentumStrike");
        }
    }

    // ---------------------------------------------------------------- Elusive Strike (Space; charged dash) and wall jump
    /// <summary>Charged Dash (IsPiercing): every enemy the body touches takes MinDamage..MaxDamage by charge (synced Duration between MinDuration and
    /// the type Duration) + EnergyGain; Cripple: GradualSlow DebuffDuration. A wall stop (Interrupted) creates SpellTypeBounce (host Movement).</summary>
    public sealed class ElusiveStrikeScript : KitScript
    {
        readonly JamilaData d;
        public ElusiveStrikeScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ElusiveStrikeCharged", "ElusiveStrikeChargedExtended" }; } }
        public override string Mechanism { get { return "piercing charged Dash; contact: MinDamage..MaxDamage by Duration charge + EnergyGain; Cripple GradualSlow"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Strike(ctx, o, target, DamageOf(o), o.Type.Single("EnergyGain"));
            if (JamilaKit.Measured.CrippleSlowsElusive && ctx.HasRite(o.Owner, d.CrippleRite) && d.IsCharacter(target))
                JamilaData.Buff(ctx, o, target.Id, d.CrippleDebuff, d.CrippleDuration, 0, "Cripple");
        }
        public static float DamageOf(KitObject o)
        {
            float min = o.Type.Single("MinDamage"), max = o.Type.Single("MaxDamage");
            if (!JamilaKit.Measured.ElusiveDamageByCharge) return max;
            float full = o.Type.Single("Duration"), minD = o.Type.Single("MinDuration"), dur = o.State.Float("Duration", full);
            float k = full > minD ? Math.Max(0, Math.Min(1, (dur - minD) / (full - minD))) : 1;
            return min + (max - min) * k;
        }
    }

    /// <summary>Wall jump (ElusiveStrikeWall2 / Extended): PreWaitTime, then a piercing Dash; contact: EnergyGain + Incapacitate DebuffDuration
    /// (+Cripple BonusDuration).</summary>
    public sealed class ElusiveWallScript : KitScript
    {
        readonly JamilaData d;
        public ElusiveWallScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ElusiveStrikeWall2", "ElusiveStrikeWall2Extended" }; } }
        public override string Mechanism { get { return "wall-jump Dash after PreWaitTime; contact: EnergyGain + Incapacitate DebuffDuration (+Cripple BonusDuration)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (JamilaKit.Measured.WallJumpEnergy) d.Strike(ctx, o, target, o.Type.Single("Damage"), o.Type.Single("EnergyGain"));
            if (!d.IsCharacter(target)) return;
            float dur = o.Type.Single("DebuffDuration") + (JamilaKit.Measured.CrippleExtendsIncapacitate && ctx.HasRite(o.Owner, d.CrippleRite) ? d.CrippleBonusDuration : 0);
            JamilaData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), dur, 0, "Incapacitate");
        }
    }

    /// <summary>Puncturing Strike (EX Space) / its return: piercing Dash; contact: Damage + EnergyGain, Incapacitate DebuffDuration... (2 casts).</summary>
    public sealed class PuncturingStrikeScript : KitScript
    {
        readonly JamilaData d;
        public PuncturingStrikeScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PuncturingStrike", "PuncturingStrikeReturn" }; } }
        public override string Mechanism { get { return "piercing Dash; contact Damage + EnergyGain + GradualSlow DebuffSnareDuration"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Strike(ctx, o, target, o.Type.Single("Damage"), o.Type.Single("EnergyGain"));
            if (d.IsCharacter(target)) JamilaData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffSnareType"), o.Type.Single("DebuffSnareDuration"), 0, "snare");
        }
    }

    /// <summary>Quick Strike (rite recast of Elusive Strike): melee Dash; contact: Damage (DamageReductionPerHit for later targets) + EnergyGain,
    /// QuickStrikePhantomCutBuff, knockback KnockbackForce/KnockbackDuration along the dash direction.</summary>
    public sealed class QuickStrikeScript : KitScript
    {
        readonly JamilaData d;
        public QuickStrikeScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "QuickStrike" }; } }
        public override string Mechanism { get { return "melee Dash; contact Damage (x(1-DamageReductionPerHit) per earlier hit) + EnergyGain, QuickStrikePhantomCutBuff, knockback KnockbackForce/KnockbackDuration"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            int n = o.Get("hits", 0); o.Scratch["hits"] = n + 1;
            float dmg = o.Type.Single("Damage") * (float)Math.Pow(1 - o.Type.Single("DamageReductionPerHit"), n);
            d.Strike(ctx, o, target, dmg, o.Type.Single("EnergyGain"));
            if (!d.IsCharacter(target)) return;
            JamilaData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), 0, 0, "PhantomCut");
            if (!JamilaKit.Measured.QuickStrikeKnockback) return;
            var dir = o.State.Vec("Direction"); if (V2.Len(dir) < 1e-3) dir = target.Position - at;
            JamilaData.Knockback(ctx, o, target, o.Type.TypeId("KnockbackType"), dir, o.Type.Single("KnockbackForce"), o.Type.Single("KnockbackDuration"));
        }
    }

    // ---------------------------------------------------------------- Shadow Stalk (Q): Trance counter -> stealth -> Shadow Strike
    /// <summary>Trance (DirectHitCounter). Counter (removal other than Duration): BuffType ShadowStalkStealth (+Agile Shadow BonusDuration) and BuffType2
    /// ShadowStalkImmaterialBuff on Jamila; Crimson Blur haste, Shroud of Shadows fortify.</summary>
    public sealed class TranceScript : KitScript
    {
        readonly JamilaData d;
        public TranceScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShadowStalkTrance" }; } }
        public override string Mechanism { get { return "Trance counter; counter: ShadowStalkStealth + ShadowStalkImmaterialBuff (+CrimsonBlur haste, ShroudOfShadows fortify)"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit)
        {
            if (o.Get("triggered", false)) return;
            o.Scratch["triggered"] = true;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = o.Id, Cause = o.Id, Note = KitRemoveReason.Triggered });
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!JamilaKit.Measured.TranceStealthOnCounter) return;
            if (reason == KitRemoveReason.Duration || reason == KitRemoveReason.Removed || reason == KitRemoveReason.Interrupted || reason == KitRemoveReason.TargetGone) return;
            float stealth = 0;
            JamilaData.Buff(ctx, o, o.Owner, o.Type.TypeId("BuffType"), stealth, 0, "stealth");
            JamilaData.Buff(ctx, o, o.Owner, o.Type.TypeId("BuffType2"), 0, 0, "immaterial");
            if (ctx.HasRite(o.Owner, d.CrimsonBlurRite)) JamilaData.Buff(ctx, o, o.Owner, d.CrimsonBlurBuff, d.CrimsonBlurDuration, d.CrimsonBlurFactor, "CrimsonBlur");
            if (ctx.HasRite(o.Owner, d.ShroudOfShadowsRite)) JamilaData.Buff(ctx, o, o.Owner, d.ShroudBuff, d.ShroudDuration, 0, "ShroudOfShadows");
        }
    }

    /// <summary>Shadow Strike (stealth M1): melee hit list; Damage + EnergyGain, PhantomCutBuff (DebuffType); Drawing Blood heals Jamila Healing.</summary>
    public sealed class ShadowStrikeScript : KitScript
    {
        readonly JamilaData d;
        public ShadowStrikeScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShadowStrike" }; } }
        public override string Mechanism { get { return "Melee hit list; Damage + EnergyGain, PhantomCutBuff; DrawingBlood heal"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Strike(ctx, o, target, o.Type.Single("Damage"), o.Type.Single("EnergyGain"));
            if (!d.IsCharacter(target)) return;
            JamilaData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), 0, 0, "PhantomCut");
            if (ctx.HasRite(o.Owner, d.DrawingBloodRite) && o.Get("healed", false) == false) { o.Scratch["healed"] = true; JamilaData.Heal(ctx, o, o.Owner, d.DrawingBloodHealing, "DrawingBlood"); }
        }
    }

    /// <summary>Phantom Cut (PhantomCutBuff / QuickStrikePhantomCutBuff) debuff: when it runs out (Duration) the holder takes Damage (+Phantom Blades
    /// BonusDamage).</summary>
    public sealed class PhantomCutScript : KitScript
    {
        readonly JamilaData d;
        public PhantomCutScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PhantomCutBuff", "QuickStrikePhantomCutBuff" }; } }
        public override string Mechanism { get { return "debuff; Duration end: Damage (+PhantomBlades BonusDamage) to the holder"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!JamilaKit.Measured.PhantomCutDamageOnExpiry || reason != KitRemoveReason.Duration) return;
            JamilaData.Damage(ctx, o, o.Target, o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.PhantomBladesRite) ? d.PhantomBladesBonus : 0), "PhantomCut");
        }
    }

    // ---------------------------------------------------------------- Deadly Blow (R)
    /// <summary>Melee hit list (Radius 2.4, Angle 110): Damage (+Going for the Throat BonusDamage), Stun DebuffDuration (+BonusDuration).</summary>
    public sealed class DeadlyBlowScript : KitScript
    {
        readonly JamilaData d;
        public DeadlyBlowScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DeadlyBlow" }; } }
        public override string Mechanism { get { return "Melee hit list; Damage (+GoingForTheThroat), Stun DebuffDuration (+GoingForTheThroat BonusDuration)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool gft = ctx.HasRite(o.Owner, d.GoingForTheThroatRite);
            d.Strike(ctx, o, target, o.Type.Single("Damage") + (gft && JamilaKit.Measured.GftBonusDamage ? d.GftBonusDamage : 0), o.Type.Single("EnergyGain"));
            if (JamilaKit.Measured.DeadlyBlowHeals && !o.Get("healed", false)) { o.Scratch["healed"] = true; JamilaData.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "DeadlyBlow"); }
            if (d.IsCharacter(target)) JamilaData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration") + (gft ? d.GftBonusDuration : 0), 0, "Stun");
        }
    }

    // ---------------------------------------------------------------- Phantom Shadow (F, ultimate): a Living clone dashes to its target then channels
    /// <summary>PhantomShadowDash (owned by the PhantomShadow object): reaching Target (removal): Damage + knockback KnockbackForce/KnockbackDuration along
    /// the dash direction, PhantomCutBuff.</summary>
    public sealed class PhantomShadowDashScript : KitScript
    {
        readonly JamilaData d;
        public PhantomShadowDashScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PhantomShadowDash" }; } }
        public override string Mechanism { get { return "clone Dash to Target; arrival: Damage + knockback KnockbackForce/KnockbackDuration + PhantomCutBuff"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || o.Get("hit", false)) return;
            o.Scratch["hit"] = true;
            d.Strike(ctx, o, target, o.Type.Single("Damage"), o.Type.Single("EnergyGain"));
            if (!d.IsCharacter(target)) return;
            JamilaData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), 0, "PhantomCut");
            JamilaData.Knockback(ctx, o, target, o.Type.TypeId("KnockbackType"), target.Position - at, o.Type.Single("KnockbackForce"), o.Type.Single("KnockbackDuration"));
        }
    }

    /// <summary>PhantomStrikeChannel (clone channel on Target, Ticks): TickCount ticks over Duration; each: Damage + knockback KnockbackRange/Duration
    /// on Target within Range of the clone.</summary>
    public sealed class PhantomStrikeChannelScript : KitScript
    {
        readonly JamilaData d;
        public PhantomStrikeChannelScript(JamilaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PhantomStrikeChannel" }; } }
        public override string Mechanism { get { return "Ticks channel on Target: TickCount x (Damage + knockback KnockbackRange/KnockbackDuration)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = KitTicks.Due(o, ctx, o.Type.Single("Duration"), o.Type.Int("TickCount"), o.Type.Bool("TickOnImpact"), true);
            if (n == 0) return;
            // the channel is a buff on the clone (Target = PhantomShadow); each tick strikes enemies within Range in front of the clone (Direction)
            Vector2 at; if (!ctx.TryPosition(o.Target, out at)) return;
            var dir = V2.Norm(o.State.Vec("Direction")); float range = o.Type.Single("Range");
            foreach (var c in ctx.Characters)
            {
                if (!JamilaData.Enemy(c, o.Team) || c.Id == o.Target) continue;
                var dv = c.Position - at; float dist = V2.Len(dv);
                if (dist > range + c.SpellCollisionRadius) continue;
                if (JamilaKit.Measured.PhantomStrikeFrontOnly && dist > 1e-3 && V2.Dot(dv, dir) < 0) continue;
                for (int i = 0; i < n; i++) JamilaData.Damage(ctx, o, c.Id, o.Type.Single("Damage"), "PhantomStrike");
            }
        }
    }
}
