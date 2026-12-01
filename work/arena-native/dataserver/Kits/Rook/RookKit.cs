// Rook kit scripts on the data-driven host. Rook's retail folder is Characters\Glutton (champion type Glutton, 1318732017 = roster
// ledger Rook id). Only the bespoke residue lives here: melee hit lists (Strikes Melee), projectile flight (Projectile), dash / travel
// motion (Movement Dash / TravelBuff), the boulder throw arc (Strikes Throw), knockback targets (KnockbackRules), buff timing and stat
// folds come from the family components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are
// switches in RookKit.Measured, settled by RookGate (outputs/Data host - Rook kit gate.json, v409 replays: gameplay identical to v410).
//
// Install: RookKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Rook
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Glutton.</summary>
    public sealed class RookData
    {
        public const string Folder = @"Characters\Glutton";
        public readonly RetailCatalog Cat;
        public readonly RetailType Champion, BerserkBuff, BerserkShield, CrushingBlow, Rush;
        public readonly int CrushingBlowAbility, CrushingLeapAbility, RushAbility, RushBerserkAbility, RookBallAbility, RagingRookBallAbility, StunType, SlowType, ArmorBreakType;
        public readonly int PummelRushRite, WeaponBreakRite, RookSmashRite, EnduranceRite, RagingBullRite, FrenzyRite, MadnessRite, GiantRite, WarCryRite,
            CragRite, CrumbleRite, EarthquakeRite, CrushingLeapRite, RookBounceRite, SquashRite;
        public readonly float PummelRushReduction, PummelRushExReduction, WeaponBreakFactor, RookSmashBonus, FrenzyDuration, WarCryDuration, WarCryFactor, WarCryRadius,
            CragDuration, CrumbleDuration, CrumbleFactor, EarthquakeDuration, EarthquakeFactor, SquashDuration;
        public readonly int FrenzyBuff, WarCryDebuff, CragBuff, CrumbleDebuff, EarthquakeDebuff, SquashDebuff;
        /// <summary>Last Tremor leap that landed per Rook (its Damage rides on the shockwave it spawns).</summary>
        public readonly Dictionary<EntityId, RetailType> LastLeap = new Dictionary<EntityId, RetailType>();

        public RookData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Champion = T("Glutton"); BerserkBuff = T("BerserkBuff"); BerserkShield = T("BerserkShield"); CrushingBlow = T("CrushingBlow"); Rush = T("Rush");
            CrushingBlowAbility = T("CrushingBlowAbility").Id; CrushingLeapAbility = T("CrushingLeapAbility").Id; RushAbility = T("RushAbility").Id;
            RushBerserkAbility = T("RushBerserkAbility").Id; RookBallAbility = T("RookBallAbility").Id; RagingRookBallAbility = T("RagingRookBallAbility").Id;
            StunType = CrushingBlow.TypeId("BuffType2"); SlowType = T("MeatBolt").TypeId("SlowType"); ArmorBreakType = CrushingBlow.TypeId("BuffType");
            var pr = T("PummelRushUpgrade"); PummelRushRite = pr.Id; PummelRushReduction = pr.Single("RushCooldownReduction"); PummelRushExReduction = pr.Single("RushExCooldownReduction");
            var wb = T("WeaponBreakUpgrade"); WeaponBreakRite = wb.Id; WeaponBreakFactor = wb.Single("WeaponBreakFactor");
            var rs = T("RookSmashUpgrade"); RookSmashRite = rs.Id; RookSmashBonus = rs.Single("BonusDamage");
            EnduranceRite = T("EnduranceUpgrade").Id; RagingBullRite = T("RagingBullUpgrade").Id;
            var fr = T("FrenzyUpgrade"); FrenzyRite = fr.Id; FrenzyBuff = fr.TypeId("FrenzyBuff"); FrenzyDuration = fr.Single("FrenzyDuration");
            MadnessRite = T("MadnessUpgrade").Id; GiantRite = T("GiantUpgrade").Id;
            var wc = T("WarCryUpgrade"); WarCryRite = wc.Id; WarCryDebuff = wc.TypeId("WarCryDebuff"); WarCryDuration = wc.Single("WarCryDuration"); WarCryFactor = wc.Single("WarCryFactor"); WarCryRadius = wc.Single("WarCryRadius");
            var cr = T("CragUpgrade"); CragRite = cr.Id; CragBuff = cr.TypeId("BuffType"); CragDuration = cr.Single("BuffDuration");
            var cu = T("CrumbleUpgrade"); CrumbleRite = cu.Id; CrumbleDebuff = cu.TypeId("CrumbleDebuff"); CrumbleDuration = cu.Single("CrumbleDuration"); CrumbleFactor = cu.Single("CrumbleFactor");
            var eq = T("EarthquakeUpgrade"); EarthquakeRite = eq.Id; EarthquakeDebuff = eq.TypeId("EarthquakeDebuff"); EarthquakeDuration = eq.Single("EarthquakeDuration"); EarthquakeFactor = eq.Single("EarthquakeFactor");
            CrushingLeapRite = T("CrushingLeapUpgrade").Id; RookBounceRite = T("RookBounceUpgrade").Id;
            var sq = T("SquashUpgrade"); SquashRite = sq.Id; SquashDebuff = sq.TypeId("SquashDebuff"); SquashDuration = sq.Single("SquashDuration");
        }

        /// <summary>Champions and ArenaDummy count as characters (energy); objects with Health (totems, pets) take damage only.</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }

        /// <summary>ArmorBreak (Amplify) on the target raises Rook's damage by AmplifyFactor (measured: x1.2 on every source, no stacking).</summary>
        public float Amplify(IKitContext ctx, EntityId target)
        {
            if (!RookKit.Measured.ArmorBreakAmplifies) return 1f;
            foreach (var b in ctx.BuffsOn(target)) if (b.TypeId == ArmorBreakType) return 1f + CrushingBlow.Single("AmplifyFactor");
            return 1f;
        }
        public void Damage(IKitContext ctx, KitObject o, CharacterView target, float amount, string note = null)
        {
            if (amount <= 0) return;
            if (RookKit.ApplyOwnModifiers) amount *= Amplify(ctx, target.Id);   // host (off): HitModifiers applies ArmorBreak AmplifyFactor
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target.Id, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount, CharacterView? target = null)
        {
            if (target.HasValue && !IsCharacter(target.Value)) return;
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration, string note, float amount = 0)
        {
            if (type == 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir, float? range = null, float? duration = null, string note = null)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Norm(dir); float r = range ?? s.Range;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = duration ?? s.Duration,
                Position = target.Position + d * r, Direction = d, Amount = r, Cause = o.Id, AbilityType = o.AbilityType, Note = note ?? s.Condition });
        }
        public Vector2 OwnerToTarget(IKitContext ctx, KitObject o, CharacterView target)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            var v = target.Position - p; return V2.Len(v) > 1e-3f ? v : ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
        }
        public void ReduceCooldown(IKitContext ctx, KitObject o, int ability, float seconds, string note)
        {
            if (ability != 0 && seconds > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Source = o.Owner, Target = o.Owner, TypeId = ability, Amount = seconds, Cause = o.Id, Note = note });
        }
        /// <summary>Per-object hit list: true the first time <paramref name="id"/> is seen.</summary>
        public static bool First(KitObject o, EntityId id, string key = "seen")
        {
            var seen = o.Get<HashSet<EntityId>>(key, null); if (seen == null) o.Scratch[key] = seen = new HashSet<EntityId>();
            return seen.Add(id);
        }
    }

    public static class RookKit
    {
        public static RookData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Off (default): the host applies the shared damage/heal modifier rule (Effects HitModifiers.Factor) to this kit's effects, so the kit
        /// leaves out the multipliers that rule covers. The kit gate runs scripts without the host and turns this on to keep its own multipliers.</summary>
        public static bool ApplyOwnModifiers = false;
        /// <summary>Optional diagnostics sink (gates set it; hosts leave it null).</summary>
        public static Action<string> Log;

        /// <summary>Measured switches (settled by RookGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Pummel knocks back (KnockbackForce/KnockbackDuration, Knockback 39) along the owner aim.</summary>
            public static bool PummelKnockback = false;
            /// <summary>Melee knockbacks push along the owner AimDirection instead of owner -> target.</summary>
            public static bool MeleePushAlongAim = true;
            /// <summary>Crushing Blow lands when age >= Duration + PreWaitTime on this tick's clock (else on the removal tick).</summary>
            public static bool LeapLandsAtDuration = true;
            /// <summary>Landing look-ahead: the landing fires when age + FrameMillis >= Duration.</summary>
            public static bool LeapLookAhead = false;
            /// <summary>Crushing Blow area centred on the synced TargetPosition (else the owner pose).</summary>
            public static bool LeapCentreTargetPosition = true;
            /// <summary>Rush contact damage scales with distance travelled from MinRangeDamageTreshhold to MaxRangeDamageTreshhold (Damage..DamageMax).</summary>
            public static bool RushDamageByDistance = true;
            /// <summary>Boulder Toss lands at TimeUntilHit (age >= TimeUntilHitMax) instead of on the throw's removal.</summary>
            public static bool BoulderLandsAtTime = false;
            /// <summary>Direct hits on a countering target (ctx.IsCountering) deal nothing.</summary>
            public static bool RespectCounters = true;
            /// <summary>Area hits add the target body (SpellCollisionRadius) to Radius.</summary>
            public static bool AreaAddsBody = true;
            /// <summary>A live ArmorBreak on the target multiplies Rook's damage by 1 + CrushingBlow.AmplifyFactor.</summary>
            public static bool ArmorBreakAmplifies = true;
            /// <summary>Crushing Blow applies ArmorBreak (BuffType, BuffDuration 3) on every landing hit (not only with WeaponBreak).</summary>
            public static bool CrushingBlowAlwaysArmorBreak = true;
            /// <summary>Rush contact stuns (DebuffType Stun, DebuffDuration 0.4).</summary>
            public static bool RushStuns = true;
            /// <summary>Rush knockback direction: 0 = dash direction, 1 = owner (pre-move) -> target, 2 = perpendicular away from the dash line.</summary>
            public static float RushPushFrom = 0;
            /// <summary>Crushing Blow slam centre = TargetPosition + Direction x Offset x scale (1 = the full Offset 2.3 ahead of the landing point).</summary>
            public static float CrushingOffsetScale = 1f;
            /// <summary>Crushing Blow knockback pushes owner -> target (else slam centre -> target).</summary>
            public static bool CrushingPushFromOwner = true;
            /// <summary>Boulder Toss GradualSlow only with the Crag rite (the base throw inherits BuffType GradualSlow but never applies it).</summary>
            public static bool GradualSlowNeedsCrag = true;
            /// <summary>Rush damage distance divisor (measured 13.5 m: 89/92 single hits; Range 11.5 / thresholds 1-9.5 do not fit).</summary>
            public static float RushDamageDistance = 13.5f;
            /// <summary>Knockbacks from Rook dashes (Rush, Rook Ball) take no input influence (Note "noInput").</summary>
            public static bool DashKnockbackNoInput = true;
            /// <summary>Berserk triggers (BerserkBuff + BerserkShield) when the trance negates a hit, not at its natural end.</summary>
            public static bool BerserkOnTrigger = true;
            /// <summary>Tremor damage is dealt by the TremorShockwave flights (leap Damage), not by a landing area.</summary>
            public static bool TremorDamageByShockwave = true;
            /// <summary>Smack: a KnockbackWallEffect push that meets a wall applies Incapacitate (WallCollisionBuffType) when the body reaches it.</summary>
            public static bool SmackWallIncapacitate = true;
            /// <summary>Smack wall Incapacitate fires when now + look-ahead (ms) reaches the body's wall time.</summary>
            public static float SmackWallLookAheadMs = 0;
            /// <summary>Smack wall time follows the KnockbackWallEffect motion curve (DisplacementDef.Shape) instead of linear distance / Range.</summary>
            public static bool SmackWallUseCurve = true;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(RookKit).Assembly.GetTypes())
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
            Data = new RookData(cat);
            Scripts.AddRange(new KitScript[] {
                new PummelScript(Data), new CrushingBlowScript(Data), new RushScript(Data), new BerserkTranceScript(Data), new SmackScript(Data),
                new BoulderTossScript(Data), new MeatBoltScript(Data), new EatBuffScript(Data), new TremorLeapScript(Data), new TremorShockwaveScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Pummel (M1 combo, Berserk variants)
    public sealed class PummelScript : KitScript
    {
        readonly RookData d;
        public PummelScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Pummel", "PummelSecond", "PummelBerserk", "PummelBerserkSecond" }; } }
        public override string Mechanism { get { return "Melee hit list (Strikes, Angle 90, Radius 2.2); per enemy Damage 10 + EnergyGain 4; Crushing Blow cooldown -0.5 per swing hit; PummelRush: Rush cooldown -0.4"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (RookKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            if (RookKit.Measured.PummelKnockback)
            {
                var spec = new KnockbackSpec { Type = d.Cat.Get(o.Type.TypeId("KnockbackType")), Range = o.Type.Single("KnockbackForce") * o.Type.Single("KnockbackDuration"), Duration = o.Type.Single("KnockbackDuration") };
                d.Knockback(ctx, o, target, spec, RookKit.Measured.MeleePushAlongAim && ctx.AimOf(o.Owner).HasValue ? ctx.AimOf(o.Owner).Value : d.OwnerToTarget(ctx, o, target));
            }
            if (!o.Get("hitOnce", false))
            {
                o.Scratch["hitOnce"] = true;
                d.ReduceCooldown(ctx, o, d.CrushingBlowAbility, o.Type.Single("CooldownReduction"), "Pummel->CrushingBlow");
                if (ctx.HasRite(o.Owner, d.PummelRushRite)) d.ReduceCooldown(ctx, o, d.RushAbility, d.PummelRushReduction, "PummelRush");
            }
        }
    }

    // ---------------------------------------------------------------- Crushing Blow (TravelBuff hop + slam)
    public sealed class CrushingBlowScript : KitScript
    {
        readonly RookData d;
        public CrushingBlowScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CrushingBlow", "CrushingLeap" }; } }
        public override string Mechanism { get { return "TravelBuff hop; landing at age >= Duration 0.5: enemies within Radius 1.6 (+body) of TargetPosition + Direction x Offset 2.3: Damage 18 (+RookSmash 4) + EnergyGain 6, Stun 0.4 (Squash 0.5), ArmorBreak 3 s (Amplify 0.2), knockback 0.3/0.15 owner->target"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (!RookKit.Measured.LeapLandsAtDuration || o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")) + o.Type.Single("PreWaitTime");
            int age = ctx.NowMillis - o.SpawnMillis + (RookKit.Measured.LeapLookAhead ? ctx.FrameMillis : 0);
            if (age < dur * 1000 - 0.5f) return;
            o.Scratch["landed"] = true; Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (RookKit.Measured.LeapLandsAtDuration || o.Get("landed", false) || reason == KitRemoveReason.Interrupted || reason == KitRemoveReason.Replaced) return;
            o.Scratch["landed"] = true; Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            Vector2 p;
            if (RookKit.Measured.LeapCentreTargetPosition && o.State.Has("TargetPosition")) p = o.State.Vec("TargetPosition");
            else if (!ctx.TryPosition(o.Owner, out p)) return;
            var fwd = ctx.AimOf(o.Owner) ?? (o.State.Has("Direction") ? o.State.Vec("Direction") : default(Vector2));
            if (V2.Len(fwd) > 1e-3f) p = p + V2.Norm(fwd) * o.Type.Single("Offset") * RookKit.Measured.CrushingOffsetScale;
            float r = o.Type.Single("Radius");
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.RookSmashRite) ? d.RookSmashBonus : 0);
            var spec = KnockbackRules.For(o.Type);
            foreach (var c in ctx.Characters)
            {
                if (!RookData.Enemy(c, o.Team) || V2.Dist(c.Position, p) > r + (RookKit.Measured.AreaAddsBody ? c.SpellCollisionRadius : 0)) continue;
                if (RookKit.Measured.RespectCounters && ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                d.Damage(ctx, o, c, dmg);
                d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
                bool squash = ctx.HasRite(o.Owner, d.SquashRite);
                d.Buff(ctx, o, c.Id, squash ? d.SquashDebuff : o.Type.TypeId("BuffType2"), squash ? d.SquashDuration : o.Type.Single("StunDuration"), "Stun");
                if (RookKit.Measured.CrushingBlowAlwaysArmorBreak || ctx.HasRite(o.Owner, d.WeaponBreakRite))
                    d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "ArmorBreak", o.Type.Single("AmplifyFactor"));
                if (spec != null) d.Knockback(ctx, o, c, spec, RookKit.Measured.CrushingPushFromOwner ? d.OwnerToTarget(ctx, o, c) : c.Position - p);
            }
        }
    }

    // ---------------------------------------------------------------- Rush / Raging Bull / Rook Ball (Dash)
    public sealed class RushScript : KitScript
    {
        readonly RookData d;
        public RushScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Rush", "RushBerserk", "RookBall", "RookBallLast", "RagingRookBall" }; } }
        public override string Mechanism { get { return "Dash (piercing); contact: Damage 14 + 12 x travelled/13.5 (14 below 1 m, 26 from 9.5 m) + EnergyGain 8, Stun 0.4, knockback 1.2/0.2 along the dash (no input influence); Frenzy: BerserkBuff 1.5 s"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (ctx.TryPosition(o.Owner, out p)) o.Scratch["start"] = p;
        }
        static Vector2 DashDir(KitObject o, Vector2 fallback)
        {
            var v = o.State.Has("Direction") ? o.State.Vec("Direction") : default(Vector2);
            if (V2.Len(v) < 1e-3f && o.State.Has("TargetPosition") && o.Scratch.ContainsKey("start")) v = o.State.Vec("TargetPosition") - (Vector2)o.Scratch["start"];
            return V2.Len(v) < 1e-3f ? fallback : V2.Norm(v);
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || !RookData.First(o, target.Id)) return;
            if (RookKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            // damage waits for the post-move pose (OnMoved, same tick): it scales with the distance travelled at contact
            var pend = o.Get<List<CharacterView>>("pending", null); if (pend == null) o.Scratch["pending"] = pend = new List<CharacterView>();
            pend.Add(target);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            Vector2 op; ctx.TryPosition(o.Owner, out op);
            var dash = DashDir(o, d.OwnerToTarget(ctx, o, target));
            Vector2 dir;
            int mode = (int)RookKit.Measured.RushPushFrom;
            if (mode == 0) dir = dash;
            else if (mode == 1) dir = d.OwnerToTarget(ctx, o, target);
            else { var rel = target.Position - op; var perp = rel - dash * V2.Dot(rel, dash); dir = V2.Len(perp) > 1e-3f ? perp : new Vector2(-dash.Y, dash.X); }
            d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), dir, note: RookKit.Measured.DashKnockbackNoInput ? "noInput" : null);
            if (RookKit.Measured.RushStuns) d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "RushStun");
            if (ctx.HasRite(o.Owner, d.FrenzyRite) && !o.Get("frenzy", false)) { o.Scratch["frenzy"] = true; d.Buff(ctx, o, o.Owner, d.FrenzyBuff, d.FrenzyDuration, "Frenzy"); }
        }
        /// <summary>Contact damage (measured): Damage below MinRangeDamageTreshhold travelled, DamageMax from MaxRangeDamageTreshhold, else
        /// Damage + (DamageMax - Damage) x travelled / RushDamageDistance (13.5 m), travelled = owner post-move pose - dash start.</summary>
        public float DamageAt(KitObject o, float travelled)
        {
            float lo = o.Type.Single("MinRangeDamageTreshhold"), hi = o.Type.Single("MaxRangeDamageTreshhold"), d0 = o.Type.Single("Damage"), d1 = o.Type.Single("DamageMax");
            if (!RookKit.Measured.RushDamageByDistance) return d0;
            if (travelled < lo) return d0;
            if (travelled >= hi) return d1;
            return d0 + (d1 - d0) * Math.Min(1f, travelled / RookKit.Measured.RushDamageDistance);
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            var pend = o.Get<List<CharacterView>>("pending", null); if (pend == null || pend.Count == 0) return;
            Vector2 p; object st; float travelled = 0;
            if (ctx.TryPosition(o.Owner, out p) && o.Scratch.TryGetValue("start", out st)) travelled = V2.Dist(p, (Vector2)st);
            foreach (var t in pend) d.Damage(ctx, o, t, DamageAt(o, travelled), "travelled " + travelled.ToString("0.00"));
            pend.Clear();
        }
    }

    // ---------------------------------------------------------------- Berserk (Trance counter)
    public sealed class BerserkTranceScript : KitScript
    {
        readonly RookData d;
        public BerserkTranceScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BerserkTrance" }; } }
        public override string Mechanism { get { return "Trance (DirectHitCounter) channel 1 s; a negated hit triggers it: BerserkBuff 3 s + BerserkShield 1 s on Rook (ability swaps by data), trance ends; WarCry: Slow 0.5 3 s within 3"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit)
        {
            if (!RookKit.Measured.BerserkOnTrigger || o.Get("triggered", false)) return;
            Trigger(ctx, o);
        }
        void Trigger(IKitContext ctx, KitObject o)
        {
            o.Scratch["triggered"] = true;
            var holder = o.Target.IsNone ? o.Owner : o.Target;
            int bt = o.Type.TypeId("BuffType"), sh = o.Type.TypeId("BuffType2");
            d.Buff(ctx, o, holder, bt, d.Cat.Get(bt).Single("Duration"), "Berserk");
            if (sh != 0) d.Buff(ctx, o, holder, sh, d.Cat.Get(sh).Single("Duration"), "BerserkShield");
            if (ctx.HasRite(o.Owner, d.WarCryRite))
            {
                Vector2 p;
                if (ctx.TryPosition(holder, out p))
                    foreach (var c in ctx.Characters)
                        if (RookData.Enemy(c, o.Team) && V2.Dist(c.Position, p) <= d.WarCryRadius + c.SpellCollisionRadius) d.Buff(ctx, o, c.Id, d.WarCryDebuff, d.WarCryDuration, "WarCry", d.WarCryFactor);
            }
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = holder, Cause = o.Id, Note = KitRemoveReason.Triggered });
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (RookKit.Measured.BerserkOnTrigger || o.Get("triggered", false) || reason == KitRemoveReason.Replaced || reason == KitRemoveReason.Interrupted) return;
            Trigger(ctx, o);
        }
    }

    // ---------------------------------------------------------------- Smack (AreaMelee)
    public sealed class SmackScript : KitScript
    {
        readonly RookData d;
        public SmackScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Smack" }; } }
        public override string Mechanism { get { return "AreaMelee hit list (Angle 100, Radius 3.8); per enemy Damage 6, KnockbackWallEffect 6/0.45 along the aim; a wall on the push path (map sweep): Incapacitate 2.2 s when the body reaches it (KnockbackWallEffect curve)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (RookKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            var spec = KnockbackRules.For(o.Type);
            var dir = V2.Norm(RookKit.Measured.MeleePushAlongAim && ctx.AimOf(o.Owner).HasValue ? ctx.AimOf(o.Owner).Value : d.OwnerToTarget(ctx, o, target));
            string wallNote = null;
            if (RookKit.Measured.SmackWallIncapacitate && spec != null && spec.Range > 0)
            {
                MapHit mh; var p0 = target.Position;
                if (ctx.SweepMap(p0, p0 + dir * spec.Range, target.SpellCollisionRadius, MapGeometry.AllFlags & ~MapGeometry.SpawnBlock, out mh))
                {
                    float dist = Math.Max(0, V2.Dot(mh.Point - p0, dir) - target.SpellCollisionRadius); wallNote = "wall " + dist.ToString("0.00");
                    var pend = o.Get<List<KeyValuePair<EntityId, int>>>("wall", null); if (pend == null) o.Scratch["wall"] = pend = new List<KeyValuePair<EntityId, int>>();
                    float s = Math.Min(1f, dist / spec.Range), u = s;
                    if (RookKit.Measured.SmackWallUseCurve && spec.Def != null) { float lo = 0, hi = 1; for (int k = 0; k < 30; k++) { float m = (lo + hi) / 2; if (spec.Def.Shape(m, 0) < s) lo = m; else hi = m; } u = hi; }
                    pend.Add(new KeyValuePair<EntityId, int>(target.Id, ctx.NowMillis + (int)(1000 * spec.Duration * u)));
                }
            }
            d.Knockback(ctx, o, target, spec, dir, note: wallNote);
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            var pend = o.Get<List<KeyValuePair<EntityId, int>>>("wall", null); if (pend == null) return;
            for (int i = pend.Count - 1; i >= 0; i--)
            {
                if (ctx.NowMillis + RookKit.Measured.SmackWallLookAheadMs < pend[i].Value) continue;
                d.Buff(ctx, o, pend[i].Key, o.Type.TypeId("WallCollisionBuffType"), o.Type.Single("WallCollisionBuffDuration"), "wall");
                pend.RemoveAt(i);
            }
        }
    }

    // ---------------------------------------------------------------- Boulder Toss (Throw)
    public sealed class BoulderTossScript : KitScript
    {
        readonly RookData d;
        public BoulderTossScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BoulderTossThrow" }; } }
        public override string Mechanism { get { return "Throw (Strikes); landing (throw removal, TimeUntilHit 0.8): enemies within Radius 1.9 (+body) of TargetPosition: Damage 16 + EnergyGain 7, knockback 3.2/0.25 centre->target; Crag: GradualSlow 1.5 s; Crumble: ArmorBreak 3 s"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (!RookKit.Measured.BoulderLandsAtTime || o.Get("landed", false)) return;
            if (ctx.NowMillis - o.SpawnMillis < o.Type.Single("TimeUntilHitMax") * 1000 - 0.5f) return;
            o.Scratch["landed"] = true; Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (o.Get("landed", false) || reason == KitRemoveReason.Interrupted) return;
            o.Scratch["landed"] = true; Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            Vector2 p;
            if (o.State.Has("TargetPosition")) p = o.State.Vec("TargetPosition"); else if (o.State.Has("Position")) p = o.State.Vec("Position"); else return;
            float r = o.Type.Single("Radius");
            var spec = KnockbackRules.For(o.Type);
            foreach (var c in ctx.Characters)
            {
                if (!RookData.Enemy(c, o.Team) || V2.Dist(c.Position, p) > r + (RookKit.Measured.AreaAddsBody ? c.SpellCollisionRadius : 0)) continue;
                if (RookKit.Measured.RespectCounters && ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                d.Damage(ctx, o, c, o.Type.Single("Damage"));
                d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
                bool crag = ctx.HasRite(o.Owner, d.CragRite);
                if (crag || !RookKit.Measured.GradualSlowNeedsCrag)
                d.Buff(ctx, o, c.Id, crag ? d.CragBuff : o.Type.TypeId("BuffType"), crag ? d.CragDuration : o.Type.Single("BuffDuration"), "GradualSlow");
                if (ctx.HasRite(o.Owner, d.CrumbleRite)) d.Buff(ctx, o, c.Id, d.CrumbleDebuff, d.CrumbleDuration, "Crumble", d.CrumbleFactor);
                // centre -> target; a target on the landing point has no centre direction: push along owner -> target instead of a zero vector
                if (spec != null) d.Knockback(ctx, o, c, spec, V2.Len(c.Position - p) > 1e-3f ? c.Position - p : d.OwnerToTarget(ctx, o, c));
            }
        }
    }

    // ---------------------------------------------------------------- Meat Bolt (EX Boulder Toss, Projectile)
    public sealed class MeatBoltScript : KitScript
    {
        readonly RookData d;
        public MeatBoltScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MeatBolt" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage 24, Slow 0.5 for 2 s, knockback 0.5/0.1 along the flight"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (RookKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            var v = HitVocabulary.From(o.Type);
            var dir = o.State.Has("Direction") ? o.State.Vec("Direction") : d.OwnerToTarget(ctx, o, target);
            d.Damage(ctx, o, target, v.Damage);
            d.Energy(ctx, o, v.EnergyGain, target);
            d.Buff(ctx, o, target.Id, v.SlowType, v.SlowDuration, "Slow", v.SlowFactor);
            d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), dir);
        }
    }

    // ---------------------------------------------------------------- Eat (EX Pummel, heal over time)
    public sealed class EatBuffScript : KitScript
    {
        readonly RookData d;
        public EatBuffScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "EatBuff" }; } }
        public override string Mechanism { get { return "Ticks buff: InitHealing 16 on spawn, Healing 20 over TickCount 4 / Duration 4 (KitTicks)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            d.Heal(ctx, o, o.Target.IsNone ? o.Owner : o.Target, o.Type.Single("InitHealing"), "EatInit");
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount", 1);
            int due = KitTicks.Due(o, ctx, o.Type.Single("Duration"), n, o.Type.Bool("TickOnImpact"), true);
            for (int i = 0; i < due; i++) d.Heal(ctx, o, o.Target.IsNone ? o.Owner : o.Target, o.Type.Single("Healing") / n, "EatTick");
        }
    }

    // ---------------------------------------------------------------- Tremor (ultimate: three leaps)
    public sealed class TremorLeapScript : KitScript
    {
        readonly RookData d;
        public TremorLeapScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TremorLeap1", "TremorLeap2", "TremorLeap3" }; } }
        public override string Mechanism { get { return "TravelBuff leap; landing at Duration + PreWaitTime records the leap for the TremorShockwave it spawns (damage rides on the shockwave)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")) + o.Type.Single("PreWaitTime");
            if (ctx.NowMillis - o.SpawnMillis < dur * 1000 - 0.5f) return;
            o.Scratch["landed"] = true;
            d.LastLeap[o.Owner] = o.Type;
            if (RookKit.Measured.TremorDamageByShockwave) return;
            Vector2 p;
            if (o.State.Has("TargetPosition")) p = o.State.Vec("TargetPosition"); else if (!ctx.TryPosition(o.Owner, out p)) return;
            foreach (var c in ctx.Characters)
            {
                if (!RookData.Enemy(c, o.Team) || V2.Dist(c.Position, p) > o.Type.Single("Radius") + (RookKit.Measured.AreaAddsBody ? c.SpellCollisionRadius : 0)) continue;
                if (RookKit.Measured.RespectCounters && ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                d.Damage(ctx, o, c, o.Type.Single("Damage"));
                if (ctx.HasRite(o.Owner, d.EarthquakeRite)) d.Buff(ctx, o, c.Id, d.EarthquakeDebuff, d.EarthquakeDuration, "Earthquake", d.EarthquakeFactor);
            }
        }
    }

    public sealed class TremorShockwaveScript : KitScript
    {
        readonly RookData d;
        public TremorShockwaveScript(RookData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TremorShockwave" }; } }
        public override string Mechanism { get { return "piercing Projectile spawned by each Tremor leap landing; per enemy the leap's Damage (24/30/36); Earthquake ArmorBreak 4 s"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            RetailType leap; if (d.LastLeap.TryGetValue(o.Owner, out leap)) o.Scratch["leap"] = leap;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || !RookData.First(o, target.Id)) return;
            if (RookKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            var leap = o.Get<RetailType>("leap", null); if (leap == null) return;
            d.Damage(ctx, o, target, leap.Single("Damage"), leap.Name);
            if (ctx.HasRite(o.Owner, d.EarthquakeRite)) d.Buff(ctx, o, target.Id, d.EarthquakeDebuff, d.EarthquakeDuration, "Earthquake", d.EarthquakeFactor);
        }
    }
}
