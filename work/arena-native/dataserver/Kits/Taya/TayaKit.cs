// Taya kit scripts on the data-driven host. NOTE: Taya's retail folder is Characters\Nomad (champion type Nomad, 154382530 = roster ledger
// Taya id). Only the bespoke residue lives here: boomerang flight (CurveProjectile / CurveProjectile2: the host reports contacts), the Wind
// Bomb / Companion Call throw landings (Strikes Throw), Tornado / Zephyr travel (Movement TravelBuff) and buff timing (Effects) come from the
// family components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are switches in TayaKit.Measured
// with the gate that settles them (outputs/Data host - Taya kit gate.json; evidence = the five v409 recordings, gameplay identical to v410).
//
// Install: TayaKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using MathCore;

namespace DataHost.Kits.Taya
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Nomad.</summary>
    public sealed class TayaData
    {
        public const string Folder = @"Characters\Nomad";
        public readonly RetailCatalog Cat;
        public readonly RetailType RazorBoomerang, RazorBoomerangHaste, CooldownBuff, XStrikeHitBuff, HasteBuff, HasteBuffLesser, WindStrike, WindBombThrow,
            WindStreamArea, VortexArea, HomingProjectile, MountShieldBuff, MountBuff, TurbulentStrikeBuff, WindShieldBuff, TornadoBuff, Zephyr;
        public readonly int BreathOfAirRite, ColdWindRite, CrossCutRite, SurpriseAttackRite, HeavyBoomerangsRite, TailwindRite, GaleRite, WindFuryRite,
            CycloneRite, VortexRite, TrackingRite, WindStreamRite, ThrowingTechniqueRite, TurbulentStrikeRite, WindShieldRite, TornadoBoomerangRite;
        public readonly float BreathOfAirHealing, ColdWindDuration, CrossCutBase, CrossCutBonus, HeavyBaseBonus, HeavyIntersectBonus, TailwindDuration,
            TailwindRadius, WindFuryDuration, WindFuryDuration2, CycloneDuration, TrackingBonus, TrackingDurationIncrease, WindStreamAreaBonus,
            WindStreamHasteBonus, TurbulentBonus, TurbulentDamage, WindShieldValue, WindShieldDuration;
        public readonly int ColdWindDebuff, TailwindBuff, GaleSpell, WindFuryBuff, WindFuryBuff2, CycloneDebuff, CycloneKnockback, TrackingMaxHits;

        public TayaData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            RazorBoomerang = T("RazorBoomerang"); RazorBoomerangHaste = T("RazorBoomerangHaste"); CooldownBuff = T("RazorBoomerangCooldownBuff");
            XStrikeHitBuff = T("XStrikeHitBuff"); HasteBuff = T("HasteBuff"); HasteBuffLesser = T("HasteBuffLesser"); WindStrike = T("WindStrike");
            WindBombThrow = T("WindBombThrow"); WindStreamArea = T("WindBombWindStreamArea"); VortexArea = T("VortexArea");
            HomingProjectile = T("CompanionCallHomingProjectile"); MountShieldBuff = T("CompanionCallMountShieldBuff"); MountBuff = T("CompanionCallMountBuff");
            TurbulentStrikeBuff = T("TurbulentStrikeBuff"); WindShieldBuff = T("WindShieldBuff"); TornadoBuff = T("TornadoBuff"); Zephyr = T("Zephyr");
            var u = T("BreathOfAirUpgrade"); BreathOfAirRite = u.Id; BreathOfAirHealing = u.Single("Healing");
            u = T("ColdWindUpgrade"); ColdWindRite = u.Id; ColdWindDebuff = u.TypeId("ColdWindDebuff"); ColdWindDuration = u.Single("ColdWindDuration");
            u = T("CrossCutUpgrade"); CrossCutRite = u.Id; CrossCutBase = u.Single("CrossCutBaseDamage"); CrossCutBonus = u.Single("CrossCutBonusDamage");
            SurpriseAttackRite = T("SurpriseAttackUpgrade").Id;
            u = T("HeavyBoomerangsUpgrade"); HeavyBoomerangsRite = u.Id; HeavyBaseBonus = u.Single("BaseBonusDuration"); HeavyIntersectBonus = u.Single("IntersectBonusDuration");
            u = T("TailwindUpgrade"); TailwindRite = u.Id; TailwindBuff = u.TypeId("TailwindBuff"); TailwindDuration = u.Single("TailwindDuration"); TailwindRadius = u.Single("TailwindRadius");
            u = T("GaleUpgrade"); GaleRite = u.Id; GaleSpell = u.TypeId("GaleSpell");
            u = T("WindFuryUpgrade"); WindFuryRite = u.Id; WindFuryBuff = u.TypeId("BuffType"); WindFuryBuff2 = u.TypeId("BuffType2"); WindFuryDuration = u.Single("Duration"); WindFuryDuration2 = u.Single("Duration2");
            u = T("CycloneUpgrade"); CycloneRite = u.Id; CycloneDebuff = u.TypeId("CycloneDebuff"); CycloneDuration = u.Single("CycloneDuration"); CycloneKnockback = u.TypeId("CycloneKnockback");
            VortexRite = T("VortexUpgrade").Id;
            u = T("TrackingUpgrade"); TrackingRite = u.Id; TrackingBonus = u.Single("BonusDamage"); TrackingMaxHits = u.Int("MaxHits"); TrackingDurationIncrease = u.Single("TrackingDurationIncrease");
            u = T("WindStreamUpgrade"); WindStreamRite = u.Id; WindStreamAreaBonus = u.Single("AreaBonusDuration"); WindStreamHasteBonus = u.Single("HasteBonusDuration");
            ThrowingTechniqueRite = T("ThrowingTechniqueUpgrade").Id;
            u = T("TurbulentStrikeUpgrade"); TurbulentStrikeRite = u.Id; TurbulentBonus = u.Single("BonusDamage"); TurbulentDamage = u.Single("Damage");
            u = T("WindShieldUpgrade"); WindShieldRite = u.Id; WindShieldValue = u.Single("ShieldValue"); WindShieldDuration = u.Single("Duration");
            TornadoBoomerangRite = T("TornadoBoomerangUpgrade").Id;
        }

        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }
        /// <summary>Champions and ArenaDummy (energy / buffs go to characters, not clone objects).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public bool Has(IKitContext ctx, EntityId target, int typeId) { return typeId != 0 && ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }

        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration = 0, string note = null, float amount = 0)
        {
            if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Remove(IKitContext ctx, KitObject o, EntityId target, int typeId, string note)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = typeId, Cause = o.Id, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, int type, Vector2 dir, float range, float duration, Vector2? to = null, string note = null)
        {
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = type, Duration = duration, Amount = range,
                Position = to ?? target.Position + d * range, Direction = d, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public static IEnumerable<CharacterView> InCircle(IKitContext ctx, Vector2 c, float r, bool targetRadius)
        {
            foreach (var ch in ctx.Characters) if (V2.Dist(ch.Position, c) <= r + (targetRadius ? ch.SpellCollisionRadius : 0)) yield return ch;
        }
        /// <summary>Per-object hit count on a target (0 before the first hit); increments.</summary>
        public static int NextHit(KitObject o, EntityId target)
        {
            var m = o.Get<Dictionary<EntityId, int>>("hits", null); if (m == null) o.Scratch["hits"] = m = new Dictionary<EntityId, int>();
            int k; m.TryGetValue(target, out k); m[target] = k + 1; return k;
        }
        public static int TotalHits(KitObject o) { return o.Get("hitTotal", 0); }

        /// <summary>Boomerang damage reduction (DamageReduction / EnergyReduction): every enemy hit after the object's first multiplies by (1 - r)
        /// once more (14, 7, 3.5; Measured.ReductionCompounds), or the repeat-target / after-first-hit single halving. Returns the number of earlier hits counted.</summary>
        /// <summary>Mathf.Round (half to even) when Measured.RoundDamage.</summary>
        public float Round(float x) { return TayaKit.Measured.RoundDamage ? (float)Math.Round(x, MidpointRounding.ToEven) : x; }
        public int Reduce(KitObject o, EntityId target, ref float dmg, ref float en)
        {
            int k = NextHit(o, target); int total = o.Get("hitTotal", 0); o.Scratch["hitTotal"] = total + 1;
            int n = TayaKit.Measured.ReductionPerRepeatTarget ? k : total;
            if (n <= 0) return 0;
            if (!TayaKit.Measured.ReductionCompounds) n = 1;
            float dr = 1 - o.Type.Single("DamageReduction"), er = 1 - o.Type.Single("EnergyReduction");
            dmg *= (float)Math.Pow(dr, n); if (TayaKit.Measured.EnergyReduction) en *= (float)Math.Pow(er, n);
            return n;
        }

        static readonly Dictionary<EntityId, int> trackingHits = new Dictionary<EntityId, int>();
        /// <summary>Tracking rite: while Taya's ultimate buff (CompanionCallMountShieldBuff) lives, her first MaxHits boomerang hits deal +BonusDamage.
        /// Counted per ultimate buff entity.</summary>
        public float TrackingBonusFor(IKitContext ctx, KitObject o)
        {
            if (!TayaKit.Measured.TrackingBonus || !ctx.HasRite(o.Owner, TrackingRite)) return 0;
            foreach (var b in ctx.BuffsOn(o.Owner))
            {
                if (b.TypeId != MountShieldBuff.Id) continue;
                int n; trackingHits.TryGetValue(b.Id, out n);
                if (TayaKit.Measured.TrackingMaxHits && n >= TrackingMaxHits) return 0;
                trackingHits[b.Id] = n + 1;
                if (TayaKit.Measured.TrackingExtends)
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.ExtendBuff, Source = o.Owner, Target = o.Owner, Subject = b.Id, TypeId = MountShieldBuff.Id, Amount = TrackingDurationIncrease, Cause = o.Id, Note = "Tracking" });
                return TrackingBonus;
            }
            return 0;
        }
    }

    public static class TayaKit
    {
        public static TayaData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by TayaGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Razor Boomerang / X-Strike: a repeat hit on the same target (the return pass) deals Damage x (1 - DamageReduction) and
            /// EnergyGain x (1 - EnergyReduction). False = the reduction applies to every hit after the boomerang's first hit (any target).</summary>
            public static bool ReductionPerRepeatTarget = false;
            /// <summary>The reduction compounds per earlier hit of the same object (14, 7, 3.5); false = a single halving for every later hit.</summary>
            public static bool ReductionCompounds = true;
            /// <summary>Tracking rite: +BonusDamage on boomerang hits while the ultimate buff lives (first MaxHits hits; each extends the buff by
            /// TrackingDurationIncrease via ExtendBuff).</summary>
            public static bool TrackingBonus = true;
            public static bool TrackingMaxHits = false;
            public static bool TrackingExtends = true;
            /// <summary>X-Strike cross window slack (ms) beyond XStrikeHitBuff.Duration. The mark is consumed on the tick it would expire (v410
            /// 261130-051444: cross at 102 ms on a 0.1 s mark, snapshot clock), so the window covers half a tick (17 ms).</summary>
            public static float XStrikeCrossSlackMs = 17;
            /// <summary>Wind Bomb landing applies BuffType (GradualSlow) SlowDuration to enemies (measured off: no Wind Bomb GradualSlow on the wire).</summary>
            public static bool WindBombSlow = false;
            /// <summary>Wind Bomb pull TargetPosition: 0 = landing point, 1 = target + dir x KnockbackRange, 2 = target + dir x min(KnockbackRange, distance - KnockbackMinDistance).</summary>
            public static float WindBombPullMode = 0;
            /// <summary>Wind Strike knockback TargetPosition: 0 = target + away x KnockbackRange, 1 = Taya + away x KnockbackRange.</summary>
            public static float WindStrikeKnockMode = 0;
            /// <summary>Wind Stream area applies its haste from the tick after its spawn.</summary>
            public static bool WindStreamSkipSpawnTick = true;
            /// <summary>Wind Stream applies only on its first applying tick (allies inside then), not to allies entering later.</summary>
            public static bool WindStreamOnlyFirstTick = false;
            /// <summary>Companion Call: Tracking adds TrackingDurationIncrease to the MountShieldBuff spawn Duration (measured off: spawns are 5).</summary>
            public static bool TrackingAtSpawn = false;
            /// <summary>The repeat-hit reduction applies to EnergyGain too (EnergyReduction).</summary>
            public static bool EnergyReduction = true;
            /// <summary>EnergyGain only for hits on characters (champions / dummies), not on clone objects.</summary>
            public static bool EnergyCharactersOnly = true;
            /// <summary>Razor Boomerang throws give Taya RazorBoomerangCooldownBuff (DisableCooldownBuffType) on the spawn tick, Duration below.</summary>
            public static bool CooldownBuffOnSpawn = true;
            public static float CooldownBuffDuration = 0.9f;
            /// <summary>TurbulentStrike (synced bool on the boomerang, Turbulent Strike rite): +BonusDamage on enemy hits.</summary>
            public static bool TurbulentBonusOnHit = true;
            /// <summary>Cold Wind rite: Razor Boomerang (Haste) enemy hits apply ColdWindDebuff for ColdWindDuration.</summary>
            public static bool ColdWindOnHasteOnly = true;
            /// <summary>Breath of Air rite: a Razor Boomerang ally hit heals the ally Healing.</summary>
            public static bool BreathOfAirHealsAllies = true;
            /// <summary>X-Strike: the first hit of the cast (either boomerang) on a target stuns it (StunDuration + Heavy Boomerangs BaseBonusDuration) and applies
            /// XStrikeHitBuff (once per cast per target); the other boomerang hitting it while the mark lives deals XStrikeHitBuff.BonusDamage more.</summary>
            public static bool XStrikeFirstHitStun = true;
            /// <summary>The stun only lands on hits while the boomerang age is at most this fraction of LifeTime (the first pass); 0 = any age.</summary>
            public static float XStrikeStunMaxAgeFrac = 0.5f;
            /// <summary>Only the cast's first hit on the target can stun (else the first early hit).</summary>
            public static bool XStrikeStunOnlyFirstHit = false;
            /// <summary>Reduced hit damage is rounded to a whole number (Mathf.Round: 3.5 -> 4, 1.75 -> 2).</summary>
            public static bool RoundDamage = true;
            /// <summary>Tracking bonus only on unreduced hits (the boomerang's first hit).</summary>
            public static bool TrackingFirstHitOnly = true;
            public static bool XStrikeCrossBonusDamage = true;
            /// <summary>Cross Cut: +CrossCutBaseDamage on every X-Strike hit and +CrossCutBonusDamage on a cross on top (v410 261130-051444 t1433:
            /// 24 = 12 + 2 + 4 + XStrikeHitBuff.BonusDamage 6); false = the cross bonus replaces the base bonus (old data-only reading).</summary>
            public static bool CrossCutAdditive = true;
            /// <summary>A cross hit stuns again (StunDuration, replacing the first stun; v410 t1433: Stun 0.5 spawned with HitEffect2).</summary>
            public static bool XStrikeCrossStun = true;
            /// <summary>Cross Cut (UpgradeAbilitySlot 1 = the X-Strike slot) also adds CrossCutBaseDamage to the EX Spinning Boomerang out pass
            /// (v410 261130-051444 t3610: 18 = 16 + 2; one sample).</summary>
            public static bool CrossCutOnSpinning = true;
            /// <summary>Wind Bomb landing: enemies are pulled (Knockback to the landing point) and slowed (BuffType GradualSlow, SlowDuration).</summary>
            public static bool WindBombPull = true;
            /// <summary>Area tests add the target's SpellCollisionRadius.</summary>
            public static bool TargetRadiusInAreas = true;
            /// <summary>Companion Call: the homing projectile's removal gives Taya MountBuff + MountShieldBuff (Duration 5, + Tracking increase).</summary>
            public static bool MountOnHomingRemoval = true;
            /// <summary>Tailwind rite: the Haste cast gives allies within TailwindRadius (not Taya) the Tailwind haste.</summary>
            public static bool TailwindAlliesOnly = true;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(TayaKit).Assembly.GetTypes())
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
            Data = new TayaData(cat);
            Scripts.AddRange(new KitScript[] {
                new RazorBoomerangScript(Data), new XStrikeScript(Data), new SpinningBoomerangScript(Data), new WindBombScript(Data), new WindStreamAreaScript(Data),
                new HasteBuffScript(Data), new WindStrikeScript(Data), new HomingProjectileScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Razor Boomerang (M1) and its Haste / ultimate variant
    /// <summary>CurveProjectile out to TargetPosition and back to the owner (CurveTarget); the host reports each character contact (once per
    /// pass). Bespoke: Damage / EnergyGain with the repeat-hit reduction, Turbulent Strike bonus, Cold Wind slow, Breath of Air ally heal,
    /// RazorBoomerangCooldownBuff on Taya at the throw.</summary>
    public sealed class RazorBoomerangScript : KitScript
    {
        readonly TayaData d;
        public RazorBoomerangScript(TayaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RazorBoomerang", "RazorBoomerangHaste" }; } }
        public override string Mechanism { get { return "CurveProjectile contacts (host); Damage/EnergyGain x(1-Reduction) on the repeat hit; TurbulentStrike +BonusDamage; ColdWind slow (Haste); BreathOfAir ally heal; RazorBoomerangCooldownBuff at the throw"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (TayaKit.Measured.CooldownBuffOnSpawn) d.Buff(ctx, o, o.Owner, o.Type.TypeId("DisableCooldownBuffType"), TayaKit.Measured.CooldownBuffDuration, "CooldownBuff");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Id == o.Owner) return;
            if (TayaData.Ally(target, o.Team))
            {
                if (TayaKit.Measured.BreathOfAirHealsAllies && ctx.HasRite(o.Owner, d.BreathOfAirRite)) d.Heal(ctx, o, target.Id, d.BreathOfAirHealing, "BreathOfAir");
                return;
            }
            if (!TayaData.Enemy(target, o.Team)) return;
            float dmg = o.Type.Single("Damage"), en = o.Type.Single("EnergyGain");
            if (TayaKit.Measured.TurbulentBonusOnHit && o.State.Bool("TurbulentStrike")) dmg += d.TurbulentBonus;
            int n = d.Reduce(o, target.Id, ref dmg, ref en);
            if (n == 0 || !TayaKit.Measured.TrackingFirstHitOnly) dmg += d.TrackingBonusFor(ctx, o);
            d.Damage(ctx, o, target.Id, d.Round(dmg), n > 0 ? "hit" + (n + 1) : null);
            if (!TayaKit.Measured.EnergyCharactersOnly || d.IsCharacter(target)) d.Energy(ctx, o, en);
            bool cold = ctx.HasRite(o.Owner, d.ColdWindRite) && (!TayaKit.Measured.ColdWindOnHasteOnly || o.Type.Id == d.RazorBoomerangHaste.Id);
            if (cold && d.IsCharacter(target)) d.Buff(ctx, o, target.Id, d.ColdWindDebuff, d.ColdWindDuration, "ColdWind");
        }
    }

    // ---------------------------------------------------------------- X-Strike (M2): two crossing CurveProjectile2 boomerangs
    /// <summary>Host contacts. Bespoke: Damage x (1 - DamageReduction)^(earlier hits of this boomerang), EnergyGain per hit; the first hit of the
    /// cast (either boomerang) on a target stuns it (StunDuration + Heavy Boomerangs BaseBonusDuration) and marks it with XStrikeHitBuff; the other
    /// boomerang hitting it while the mark lives (the cross) deals XStrikeHitBuff.BonusDamage more; Cross Cut rite bonuses.</summary>
    public sealed class XStrikeScript : KitScript
    {
        readonly TayaData d;
        /// <summary>(owner, target, cast spawn ms) -> (first boomerang, first hit ms). Both boomerangs of a cast spawn on the same tick.</summary>
        static readonly Dictionary<string, KeyValuePair<EntityId, int>> firstHit = new Dictionary<string, KeyValuePair<EntityId, int>>();
        public XStrikeScript(TayaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "XStrikeBoomerangLeft", "XStrikeBoomerangRight", "XStrikeEmpoweredBoomerangLeft", "XStrikeEmpoweredBoomerangRight",
            "XStrikeThrowingTechniqueBoomerangLeft", "XStrikeThrowingTechniqueBoomerangRight", "XStrikeEmpoweredThrowingTechniqueBoomerangLeft", "XStrikeEmpoweredThrowingTechniqueBoomerangRight" }; } }
        public override string Mechanism { get { return "CurveProjectile2 contacts (host); Damage x(1-DamageReduction)^k per earlier hit of the boomerang, EnergyGain per hit; first hit of the cast on a target: Stun + XStrikeHitBuff; cross (other boomerang while the mark lives): +BonusDamage and a second Stun; CrossCut (base + cross bonus) / HeavyBoomerangs"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!TayaData.Enemy(target, o.Team)) return;
            string key = o.Owner + ">" + target.Id + "@" + o.SpawnMillis; KeyValuePair<EntityId, int> mark;
            bool isFirst = !firstHit.ContainsKey(key); if (isFirst) firstHit[key] = new KeyValuePair<EntityId, int>(o.Id, ctx.NowMillis);
            float age = o.AgeSeconds(ctx.NowMillis), life = o.State.Float("LifeTime", o.Type.Single("MaxLifeTime"));
            bool early = TayaKit.Measured.XStrikeStunMaxAgeFrac <= 0 || age <= life * TayaKit.Measured.XStrikeStunMaxAgeFrac;
            string skey = key + "#mark"; bool marked = firstHit.TryGetValue(skey, out mark);
            // cross: the other boomerang hits while the XStrikeHitBuff mark (applied with the stun) lives
            bool cross = marked && mark.Key != o.Id && ctx.NowMillis - mark.Value <= d.XStrikeHitBuff.Single("Duration") * 1000 + TayaKit.Measured.XStrikeCrossSlackMs;
            bool stun = TayaKit.Measured.XStrikeFirstHitStun && early && !marked && (isFirst || !TayaKit.Measured.XStrikeStunOnlyFirstHit);
            if (stun) firstHit[skey] = new KeyValuePair<EntityId, int>(o.Id, ctx.NowMillis);
            float dmg = o.Type.Single("Damage"), en = o.Type.Single("EnergyGain");
            if (ctx.HasRite(o.Owner, d.CrossCutRite)) dmg += TayaKit.Measured.CrossCutAdditive ? d.CrossCutBase + (cross ? d.CrossCutBonus : 0) : cross ? d.CrossCutBonus : d.CrossCutBase;
            if (cross && TayaKit.Measured.XStrikeCrossBonusDamage) dmg += d.XStrikeHitBuff.Single("BonusDamage");
            int n = d.Reduce(o, target.Id, ref dmg, ref en);
            d.Damage(ctx, o, target.Id, d.Round(dmg), (cross ? "cross " : n > 0 ? "hit" + (n + 1) + " " : "") + "age" + (int)Math.Round(age * 1000 / 34.0));
            if (!TayaKit.Measured.EnergyCharactersOnly || d.IsCharacter(target)) d.Energy(ctx, o, en);
            bool crossStun = cross && TayaKit.Measured.XStrikeCrossStun;
            if ((!stun && !crossStun) || !d.IsCharacter(target)) return;
            float sd = o.Type.Single("StunDuration") + (ctx.HasRite(o.Owner, d.HeavyBoomerangsRite) ? d.HeavyBaseBonus : 0);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("Stun"), sd, crossStun && !stun ? "XStrikeCrossStun" : "XStrikeStun");
            if (!stun) return;
            d.Buff(ctx, o, target.Id, o.Type.TypeId("HitBuff"), d.XStrikeHitBuff.Single("Duration"), "XStrikeMark");
        }
    }

    // ---------------------------------------------------------------- Spinning Boomerang (EX X-Strike) / Tornado Boomerang (rite)
    /// <summary>Host contacts. Out pass: Damage + BuffType (Stun) BuffDuration. Return object (SpinningBoomerangReturn): DamageReturn.</summary>
    public sealed class SpinningBoomerangScript : KitScript
    {
        readonly TayaData d;
        public SpinningBoomerangScript(TayaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SpinningBoomerang", "TornadoBoomerang", "SpinningBoomerangReturn", "TornadoBoomerangReturn" }; } }
        public override string Mechanism { get { return "Curve contacts (host); out: Damage + BuffType BuffDuration; return object: SpinningBoomerangType.DamageReturn"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!TayaData.Enemy(target, o.Team) || TayaData.NextHit(o, target.Id) > 0) return;
            bool ret = o.Type.Name.EndsWith("Return", StringComparison.Ordinal);
            var src = ret ? (o.Type.TypeRef("SpinningBoomerangType") ?? o.Type) : o.Type;
            if (ret && o.Type.Name.StartsWith("Tornado", StringComparison.Ordinal)) src = d.Cat.Find("TornadoBoomerang") ?? src;
            float dmg = ret ? src.Single("DamageReturn") : src.Single("Damage");
            if (!ret && TayaKit.Measured.CrossCutOnSpinning && ctx.HasRite(o.Owner, d.CrossCutRite)) dmg += d.CrossCutBase;
            d.Damage(ctx, o, target.Id, dmg);
            if (!ret && d.IsCharacter(target)) d.Buff(ctx, o, target.Id, src.TypeId("BuffType"), src.Single("BuffDuration"), "SpinStun");
        }
    }

    // ---------------------------------------------------------------- Wind Bomb (Throw)
    /// <summary>Throw landing (Strikes Throw: TimeUntilHit 0.7, Radius 2.2, enemies). Bespoke: each enemy is pulled to the landing point
    /// (Knockback KnockbackRange / KnockbackDuration toward TargetPosition) and slowed (BuffType GradualSlow, SlowDuration).</summary>
    public sealed class WindBombScript : KitScript
    {
        readonly TayaData d;
        public WindBombScript(TayaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WindBombThrow" }; } }
        public override string Mechanism { get { return "Throw landing (Strikes Throw); enemy: GradualSlow SlowDuration + pull Knockback to the landing point"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!TayaData.Enemy(target, o.Team) || !d.IsCharacter(target)) return;
            if (TayaKit.Measured.WindBombSlow) d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("SlowDuration"), "WindBombSlow");
            if (!TayaKit.Measured.WindBombPull) return;
            var dir = at - target.Position; float dist = V2.Len(dir), range = o.Type.Single("KnockbackRange");
            var u = dist > 1e-4f ? dir / dist : new Vector2(1, 0);
            int mode = (int)TayaKit.Measured.WindBombPullMode;
            Vector2 to = mode == 0 ? at : mode == 1 ? target.Position + u * range : target.Position + u * Math.Max(0, Math.Min(range, dist - o.Type.Single("KnockbackMinDistance")));
            if (mode == 0)
            {   // the pull ends on the landing point (TargetPosition), however close the target stands to it
                var d0 = V2.Norm(dir);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = o.Type.TypeId("KnockbackType"), Duration = o.Type.Single("KnockbackDuration"), Amount = range,
                    Position = to, Direction = d0, Cause = o.Id, AbilityType = o.AbilityType, Note = "WindBombPull" }.With("TargetPosition", to));
                return;
            }
            d.Knockback(ctx, o, target, o.Type.TypeId("KnockbackType"), dir, range, o.Type.Single("KnockbackDuration"), to, "WindBombPull");
        }
    }

    /// <summary>Wind Stream area (rite, spawned by every Wind Bomb landing): allies inside RadiusApply get BuffType (HasteBuffLesser) BuffDuration,
    /// once per ally per area.</summary>
    public sealed class WindStreamAreaScript : KitScript
    {
        readonly TayaData d;
        public WindStreamAreaScript(TayaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WindBombWindStreamArea" }; } }
        public override string Mechanism { get { return "area at the Wind Bomb landing: ally inside RadiusApply -> HasteBuffLesser BuffDuration (once per ally)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (TayaKit.Measured.WindStreamSkipSpawnTick && ctx.NowMillis <= o.SpawnMillis) return;
            if (TayaKit.Measured.WindStreamOnlyFirstTick) { if (o.Get("applied", false)) return; o.Scratch["applied"] = true; }
            var seen = o.Get<HashSet<EntityId>>("seen", null); if (seen == null) o.Scratch["seen"] = seen = new HashSet<EntityId>();
            var c = o.State.Vec("Position");
            foreach (var ch in TayaData.InCircle(ctx, c, o.Type.Single("RadiusApply"), TayaKit.Measured.TargetRadiusInAreas))
            {
                if (!TayaData.Ally(ch, o.Team) || !d.IsCharacter(ch) || !seen.Add(ch.Id)) continue;
                d.Buff(ctx, o, ch.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "WindStream d" + V2.Dist(ch.Position, c).ToString("0.00") + (ctx.BuffsOn(ch.Id).Any(b => b.TypeId == o.Type.TypeId("BuffType")) ? " has" : "") + " age" + (ctx.NowMillis - o.SpawnMillis));
            }
        }
    }

    // ---------------------------------------------------------------- Haste (Space) buff
    /// <summary>HasteBuff is the cast object (generic haste + slot swap to RazorBoomerangHasteAbility). Bespoke: Tailwind rite haste on allies within TailwindRadius.</summary>
    public sealed class HasteBuffScript : KitScript
    {
        readonly TayaData d;
        public HasteBuffScript(TayaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HasteBuff" }; } }
        public override string Mechanism { get { return "cast-object haste (Effects); Tailwind: Haste TailwindDuration on allies within TailwindRadius"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            if (ctx.HasRite(o.Owner, d.GaleRite) && d.GaleSpell != 0)
            {
                var aim = ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.GaleSpell, Position = p, Direction = aim, Cause = o.Id, AbilityType = o.AbilityType, Note = "Gale" });
            }
            if (!ctx.HasRite(o.Owner, d.TailwindRite)) return;
            foreach (var ch in TayaData.InCircle(ctx, p, d.TailwindRadius, TayaKit.Measured.TargetRadiusInAreas))
            {
                if (!TayaData.Ally(ch, o.Team) || !d.IsCharacter(ch) || (TayaKit.Measured.TailwindAlliesOnly && ch.Id == o.Owner)) continue;
                d.Buff(ctx, o, ch.Id, d.TailwindBuff, d.TailwindDuration, "Tailwind d" + V2.Dist(ch.Position, p).ToString("0.00") + (ctx.BuffsOn(ch.Id).Any(b => b.TypeId == d.TailwindBuff) ? " has" : ""));
            }
        }
    }

    // ---------------------------------------------------------------- Wind Strike
    /// <summary>WindStrike buff on Taya (Duration 1). Host reports its impact contact (ImpactEffect): Damage + EnergyGain + Knockback away from Taya
    /// (KnockbackRange / KnockbackDuration); Cyclone rite stun.</summary>
    public sealed class WindStrikeScript : KitScript
    {
        readonly TayaData d;
        public WindStrikeScript(TayaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WindStrike" }; } }
        public override string Mechanism { get { return "impact contacts (host): Damage + EnergyGain + Knockback away from Taya"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!TayaData.Enemy(target, o.Team) || TayaData.NextHit(o, target.Id) > 0) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) p = at;
            var away = V2.Norm(target.Position - p); float range = o.Type.Single("KnockbackRange");
            Vector2 to = TayaKit.Measured.WindStrikeKnockMode == 1 ? p + away * range : target.Position + away * range;
            d.Knockback(ctx, o, target, o.Type.TypeId("KnockbackType"), away, range, o.Type.Single("KnockbackDuration"), to, "WindStrike");
        }
    }

    // ---------------------------------------------------------------- Companion Call (ultimate)
    /// <summary>CompanionCall throw lands and spawns the homing projectile at the target point; it flies back to Taya. Host contacts: Damage +
    /// Knockback along its travel; its removal mounts Taya (MountType + MountShieldBuff Duration).</summary>
    public sealed class HomingProjectileScript : KitScript
    {
        readonly TayaData d;
        public HomingProjectileScript(TayaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CompanionCallHomingProjectile" }; } }
        public override string Mechanism { get { return "homing contacts (host): Damage + Knockback along travel; removal: Taya gets MountType + MountShieldBuff"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!TayaData.Enemy(target, o.Team) || TayaData.NextHit(o, target.Id) > 0) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            Vector2 p; var dir = ctx.TryPosition(o.Owner, out p) ? p - o.State.Vec("StartPosition") : target.Position - o.State.Vec("StartPosition");
            if (d.IsCharacter(target)) d.Knockback(ctx, o, target, o.Type.TypeId("KnockbackType"), dir, o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"), null, "CompanionCall");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!TayaKit.Measured.MountOnHomingRemoval) return;
            d.Buff(ctx, o, o.Owner, o.Type.TypeId("MountType"), 0, "Mount");
            d.Buff(ctx, o, o.Owner, o.Type.TypeId("MountShieldBuff"), d.MountShieldBuff.Single("Duration") + (TayaKit.Measured.TrackingAtSpawn && ctx.HasRite(o.Owner, d.TrackingRite) ? d.TrackingDurationIncrease : 0), "MountShield");
        }
    }
}
