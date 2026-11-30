// Shifu kit scripts on the data-driven host. NOTE: Shifu's retail folder is Characters\Spearmaster (champion type Spearmaster,
// 763360732 = the ledger id). Only the bespoke residue lives here: melee hit lists (Strikes Melee: SpearSlash, SpearSlashSecond,
// ChargedKunjuSpearSlash, TendonSwing), flight (Projectile: Javelin, Harpoon), dash / travel motion (Movement Dash: Impale; TravelBuff:
// JavelinBuff, KunjuFly), buff timing and stat folds come from the family components. Every number is a retail constant read from
// Gameplay.go.bin by name; measured rules are switches in ShifuKit.Measured, settled by ShifuGate on the v409 recordings (Shifu has no
// v410 recording; v409 gameplay data is identical, see outputs/Data host - v409 round trip.json).
//
// Rage (champion component, MaxRage 3, +FerociousStance RageBonus): SpearSlash-family swings that hit add Rage; Impale spends all of it
// (+BonusDamage per Rage, CeremonialSpear healing per Rage). Hosts own the synced Rage field; scripts emit ChargeProgress Note "Rage" and
// keep a mirror (ShifuData.Rage) that Impale reads, overridden by the synced spawn flag FullyCharged (Rage at max).
//
// Install: ShifuKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Shifu
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Spearmaster.</summary>
    public sealed class ShifuData
    {
        public const string Folder = @"Characters\Spearmaster";
        public readonly RetailCatalog Cat;
        public readonly RetailType Champion, SpearSlash, ChargedSlash, Impale, Javelin, JavelinBuff, KunjuBuff, KunjuFly, Fleetfoot, TempestRush,
            TendonSwing, WhirlwindBuff, WhirlwindShield, Harpoon, SwiftFeetBuff;
        public readonly int ReadinessBuff, KunjuFleetfoot;
        public readonly int ThrustRite, SpearLungeRite, CeremonialSpearRite, TheSpearIsTheWayRite, MeditationRite, SkewerRite, PoisedToStrikeRite,
            MantraRite, SpearSlingerRite, JavelinMasterRite, DirtyTricksRite, WhirlingBladeRite, SpearDanceRite, FerociousStanceRite,
            ReadiedOffenseRite, ReadiedBladeRite, SwiftFeetRite;
        public readonly float ThrustDamage, ThrustDamagePerCharge, CeremonialHeal, CeremonialHealPerCharge, SpearIsTheWayEnergy, MeditationHeal, MeditationRadius,
            SkewerBase, SkewerBonus, PoisedDamage, MantraHeal, JavelinMasterDamage, DirtyTricksDamage, DirtyTricksRoot, WhirlingBladeDamage, WhirlingBladeEnergy,
            SwiftFeetDuration, SpearSlingerDuration;
        public readonly int SkewerBuff, DirtyTricksBuff, FerociousRageBonus, FerociousCharge;
        public readonly int MaxRage;
        /// <summary>Rage mirror per champion (the host's synced Rage; kept by the scripts' own ChargeProgress effects).</summary>
        public readonly Dictionary<EntityId, int> Rage = new Dictionary<EntityId, int>();
        /// <summary>World clock (ms) of the champion's last SpearSlash-family hit / last hit by any of his objects (ReadiedOffense trigger).</summary>
        public readonly Dictionary<EntityId, int> LastSlashHit = new Dictionary<EntityId, int>(), LastAnyHit = new Dictionary<EntityId, int>();
        public void NoteHit(IKitContext ctx, KitObject o, bool slash) { LastAnyHit[o.Owner] = ctx.NowMillis; if (slash) LastSlashHit[o.Owner] = ctx.NowMillis; }
        public bool HitSince(EntityId champ, int ms, bool slashOnly) { int t; return (slashOnly ? LastSlashHit : LastAnyHit).TryGetValue(champ, out t) && t >= ms; }

        public ShifuData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Champion = T("Spearmaster"); MaxRage = Champion.Int("MaxRage", 3);
            SpearSlash = T("SpearSlash"); ChargedSlash = T("ChargedKunjuSpearSlash"); Impale = T("Impale"); Javelin = T("Javelin"); JavelinBuff = T("JavelinBuff");
            KunjuBuff = T("KunjuBuff"); KunjuFly = T("KunjuFly"); Fleetfoot = T("Fleetfoot"); TempestRush = T("TempestRushBuff"); TendonSwing = T("TendonSwing");
            WhirlwindBuff = T("WhirlwindBuff"); WhirlwindShield = T("WhirlwindShield"); Harpoon = T("Harpoon"); SwiftFeetBuff = T("SwiftFeetBuff");
            ReadinessBuff = SpearSlash.TypeId("KunjuMeleeBuffType"); KunjuFleetfoot = KunjuFly.TypeId("BuffType");
            var th = T("ThrustUpgrade"); ThrustRite = th.Id; ThrustDamage = th.Single("BonusDamage"); ThrustDamagePerCharge = th.Single("BonusDamagePerCharge");
            SpearLungeRite = T("SpearLungeUpgrade").Id;
            var cs = T("CeremonialSpearUpgrade"); CeremonialSpearRite = cs.Id; CeremonialHeal = cs.Single("CeremonialSpearHealingBonus"); CeremonialHealPerCharge = cs.Single("CeremonialSpearHealingBonusPerCharge");
            var sw = T("TheSpearIsTheWayUpgrade"); TheSpearIsTheWayRite = sw.Id; SpearIsTheWayEnergy = sw.Single("BonusEnergy");
            var me = T("MeditationUpgrade"); MeditationRite = me.Id; MeditationHeal = me.Single("Healing"); MeditationRadius = me.Single("Radius");
            var sk = T("SkewerUpgrade"); SkewerRite = sk.Id; SkewerBuff = sk.TypeId("BuffType"); SkewerBase = sk.Single("SlowDurationBase"); SkewerBonus = sk.Single("SlowDurationBonus");
            var ps = T("PoisedToStrikeUpgrade"); PoisedToStrikeRite = ps.Id; PoisedDamage = ps.Single("PoisedToStrikeBonusDamage");
            var ma = T("MantraUpgrade"); MantraRite = ma.Id; MantraHeal = ma.Single("MantraHealing");
            var sl = T("SpearSlingerUpgrade"); SpearSlingerRite = sl.Id; SpearSlingerDuration = sl.Single("RecastDuration");
            var jm = T("JavelinMasterUpgrade"); JavelinMasterRite = jm.Id; JavelinMasterDamage = jm.Single("BonusDamage");
            var dt = T("DirtyTricksUpgrade"); DirtyTricksRite = dt.Id; DirtyTricksBuff = dt.TypeId("DirtyTricksBuffType"); DirtyTricksDamage = dt.Single("DirtyTricksDamage"); DirtyTricksRoot = dt.Single("DirtyTricksRootDuration");
            var wb = T("WhirlingBladeUpgrade"); WhirlingBladeRite = wb.Id; WhirlingBladeDamage = wb.Single("BonusDamage"); WhirlingBladeEnergy = wb.Single("EnergyGain");
            SpearDanceRite = T("SpearDanceUpgrade").Id;
            var fs = T("FerociousStanceUpgrade"); FerociousStanceRite = fs.Id; FerociousRageBonus = fs.Int("RageBonus"); FerociousCharge = fs.Int("ChargeAmount");
            ReadiedOffenseRite = T("ReadiedOffenseUpgrade").Id; ReadiedBladeRite = T("ReadiedBladeUpgrade").Id;
            var sf = T("SwiftFeetUpgrade"); SwiftFeetRite = sf.Id; SwiftFeetDuration = sf.Single("BonusDuration");
            // other champions' buffs that fold into Shifu's numbers (measured; belong in an Effects healing/damage fold, change request)
            var np = cat.Find("NaturesPresenceNewUpgrade"); if (np != null) { EmpowerBuff = np.TypeId("BuffType"); EmpowerFactor = np.Single("EmpowerFactor"); }
            var tb = cat.Find("ToxicBoltDebuff"); ToxicBoltDebuff = tb != null ? tb.Id : 0;
            var wt = cat.Find("WeakeningToxicUpgrade"); WeakeningToxicRite = wt != null ? wt.Id : 0; WeakeningToxicReduction = wt != null ? wt.Single("WeakeningToxicHealingModifier") : 0;
            var sot = cat.Find("SandsOfTimeBuff"); SandsOfTimeBuff = sot != null ? sot.Id : 0;
            var dh = cat.Find("DehydrationNewUpgrade"); DehydrationRite = dh != null ? dh.Id : 0; DehydrationReduction = dh != null ? dh.Single("IncomingHealingReduction") : 0;
        }
        public readonly int EmpowerBuff, ToxicBoltDebuff, WeakeningToxicRite, SandsOfTimeBuff, DehydrationRite;
        public readonly float EmpowerFactor, WeakeningToxicReduction, DehydrationReduction;

        /// <summary>Empower held by <paramref name="holder"/>: an allied Blossom's NaturesPresence HealthfulBarkBuff (EmpowerFactor 0.3) raises the
        /// holder's damage on characters and its heals (measured: CeremonialSpear 2 -> 2.6).</summary>
        public float EmpowerOn(IKitContext ctx, EntityId holder)
        {
            if (!ShifuKit.Measured.EmpowerFold || EmpowerBuff == 0) return 0;
            foreach (var b in ctx.BuffsOn(holder)) if (b.TypeId == EmpowerBuff) return EmpowerFactor;
            return 0;
        }
        /// <summary>Receiver healing reductions (additive with Empower): SandsOfTimeBuff + its owner's Dehydration (0.25), ToxicBoltDebuff + its
        /// owner's WeakeningToxic (0.2). Measured: Kunju 16 -> 12.8, CeremonialSpear 6 -> 4.5.</summary>
        public float ReceivedReduction(IKitContext ctx, EntityId target)
        {
            if (!ShifuKit.Measured.EmpowerFold) return 0;
            float r = 0;
            foreach (var b in ctx.BuffsOn(target))
            {
                if (b.TypeId == SandsOfTimeBuff && ctx.HasRite(b.Owner, DehydrationRite)) r += DehydrationReduction;
                else if (b.TypeId == ToxicBoltDebuff && ctx.HasRite(b.Owner, WeakeningToxicRite)) r += WeakeningToxicReduction;
            }
            return r;
        }

        /// <summary>Measured: EnergyGain applies to hits on characters (champions, ArenaDummy), not to objects with Health.</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy")); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }

        public int MaxRageOf(IKitContext ctx, EntityId champ) { return MaxRage + (ctx.HasRite(champ, FerociousStanceRite) ? FerociousRageBonus : 0); }
        public int RageOf(EntityId champ) { int r; return Rage.TryGetValue(champ, out r) ? r : 0; }
        /// <summary>Add Rage (clamped to the champion's max); emits ChargeProgress Note "Rage" with the amount actually gained.</summary>
        public void AddRage(IKitContext ctx, KitObject o, int n)
        {
            int cur = RageOf(o.Owner), max = MaxRageOf(ctx, o.Owner), next = Math.Max(0, Math.Min(max, cur + n));
            Rage[o.Owner] = next;
            if (next != cur) ctx.Emit(new KitEffect { Kind = KitEffectKind.ChargeProgress, Source = o.Owner, Target = o.Owner, Amount = next - cur, Cause = o.Id, Note = "Rage" });
        }

        public void Damage(IKitContext ctx, KitObject o, CharacterView target, float amount, string note = null)
        {
            // host (ApplyOwnModifiers off): HitModifiers applies the owner's Empower
            if (ShifuKit.ApplyOwnModifiers && ShifuKit.Measured.EmpowerDamage && IsCharacter(target)) amount *= 1 + EmpowerOn(ctx, o.Owner);
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target.Id, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id, Note = note });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note)
        {
            // host (ApplyOwnModifiers off): HitModifiers applies the owner's Empower; the rite-keyed reductions stay here
            amount = Math.Max(0, amount * (1 + (ShifuKit.ApplyOwnModifiers ? EmpowerOn(ctx, o.Owner) : 0) - ReceivedReduction(ctx, target)));
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration, string note = null, float amount = 0)
        {
            if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = s.Duration,
                Position = target.Position + d * s.Range, Direction = d, Amount = s.Range, Cause = o.Id, AbilityType = o.AbilityType, Note = s.Condition });
        }
        public Vector2 Aim(IKitContext ctx, KitObject o)
        {
            var a = ctx.AimOf(o.Owner); return a.HasValue && V2.Len(a.Value) > 1e-3f ? V2.Norm(a.Value) : new Vector2(1, 0);
        }
    }

    public static class ShifuKit
    {
        public static ShifuData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Off (default): the host applies the shared damage/heal modifier rule (Effects HitModifiers.Factor) to this kit's effects, so the kit
        /// leaves out the multipliers that rule covers. The kit gate runs scripts without the host and turns this on to keep its own multipliers.</summary>
        public static bool ApplyOwnModifiers = false;

        /// <summary>Measured switches (settled by ShifuGate on the v409 replays; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>SpearSlash-family swings never knock back (their inherited KnockbackRange 0.7 is unused).</summary>
            public static bool SlashKnockback = false;
            /// <summary>A swing adds its Rage once (first enemy hit), not per target.</summary>
            public static bool RageOncePerSwing = true;
            /// <summary>Impale damage falls by DamageReductionPerHit for each further target (k-th target x (1 - r)^k); else every target full.</summary>
            public static bool ImpaleReductionPerHit = true;
            /// <summary>Impale EnergyGain once per dash that hits (else per target).</summary>
            public static bool ImpaleEnergyOnce = false;
            /// <summary>Impale knockback (KnockbackRange/Duration, along the dash) only when FullyCharged.</summary>
            public static bool ImpaleKnockbackFullOnly = true;
            /// <summary>CeremonialSpear heals once per Impale that hits (Healing + PerCharge x Rage spent).</summary>
            public static bool CeremonialOncePerDash = false;
            /// <summary>CeremonialSpear heal per hit carries the same per-target reduction as the damage (measured: 2 targets at Rage 3 = 8 + 4.8 = 12.8).</summary>
            public static bool CeremonialReducedPerHit = true;
            /// <summary>Hits on a target holding a direct-hit counter (Parry, TimeBenderBuff: DirectHitCounter) deal nothing (host IsCountering).</summary>
            public static bool RespectCounters = true;
            /// <summary>Kunju trigger heals the champion KunjuBuff.Healing (+Mantra MantraHealing).</summary>
            public static bool KunjuMantraAdds = true;
            /// <summary>KunjuFly landing adds Rage (FerociousStance ChargeAmount; base 1 without the rite).</summary>
            public static bool KunjuFlyRageAlways = false;
            /// <summary>Javelin travel target stop distance short of the hit target (m) for the JavelinBuff Duration distance.</summary>
            public static float JavelinStop = 1.3f;
            /// <summary>A Javelin wall hit leaps the owner to the contact point, JavelinWallStop short (JavelinBuff, same Duration rule).</summary>
            public static bool JavelinWallLeap = true;
            public static float JavelinWallStop = 0.8f;
            /// <summary>ReadiedOffense: the readiness buff (KunjuMeleeAttackBuff) is applied when Fleetfoot ends (else on cast).</summary>
            /// <summary>Meditation heals allies only, not Shifu (v410 261130-052133: 8/8 Fleetfoot / Tempest Rush casts with Meditation, no Shifu heal while hurt).</summary>
            public static bool MeditationExcludesSelf = true;
            public static bool ReadinessOnFleetfootEnd = true;
            /// <summary>ReadiedOffense needs a hit during Fleetfoot: 0 no, 1 a SpearSlash-family hit, 2 any hit by Shifu's objects.</summary>
            public static float ReadinessNeedsHit = 1;
            /// <summary>Whirlwind ticks: TickOnImpact timing (first tick on the spawn tick) instead of (k+1) x D / n.</summary>
            /// <summary>Allied Empower (HealthfulBarkBuff) and receiver healing reductions (Dehydration, WeakeningToxic) fold into damage / heals.</summary>
            public static bool EmpowerFold = true;
            /// <summary>An allied Empower also raises Shifu's damage (measured false: Impale 13 and Javelin 12 stay unchanged under HealthfulBarkBuff; heals do rise).</summary>
            public static bool EmpowerDamage = false;
            public static bool WhirlwindTickOnImpact = true;
            /// <summary>Whirlwind ticks start this many ms after the spawn (measured: first tick 2 frames after the spawn tick, then k x D / (n - 1)).</summary>
            public static float WhirlwindTickDelayMs = 0;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(ShifuKit).Assembly.GetTypes())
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
            Data = new ShifuData(cat);
            Scripts.AddRange(new KitScript[] {
                new SpearSlashScript(Data), new ImpaleScript(Data), new JavelinScript(Data), new HarpoonScript(Data), new KunjuBuffScript(Data), new KunjuFlyScript(Data),
                new FleetfootScript(Data), new TendonSwingScript(Data), new WhirlwindScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Spear Slash (M1 combo) + Kunju's charged slash
    /// <summary>Melee hit list (Strikes). Per enemy: Damage (+PoisedToStrike on the charged slash) + EnergyGain (characters); the swing's
    /// first hit adds Rage. The charged slash consumes the readiness buff (KunjuMeleeAttackBuff) on spawn.</summary>
    public sealed class SpearSlashScript : KitScript
    {
        readonly ShifuData d;
        public SpearSlashScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SpearSlash", "SpearSlashSecond", "ChargedKunjuSpearSlash" }; } }
        public override string Mechanism { get { return "Melee hit list; Damage (+PoisedToStrike charged) + EnergyGain; first hit +Rage; charged slash consumes KunjuMeleeAttackBuff"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.Type.Bool("IsChargedAttack")) ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = d.ReadinessBuff, Cause = o.Id, Note = "consumed" });
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (ShifuKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            bool charged = o.Type.Bool("IsChargedAttack");
            float dmg = o.Type.Single("Damage") + (charged && ctx.HasRite(o.Owner, d.PoisedToStrikeRite) ? d.PoisedDamage : 0);
            d.NoteHit(ctx, o, true);
            d.Damage(ctx, o, target, dmg);
            bool ch = d.IsCharacter(target);
            if (ch) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            int hits = o.Get("hits", 0); o.Scratch["hits"] = hits + 1;
            if (ch && (hits == 0 || !ShifuKit.Measured.RageOncePerSwing)) d.AddRage(ctx, o, o.Type.Int("Rage"));
            if (ShifuKit.Measured.SlashKnockback) d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), d.Aim(ctx, o));
        }
    }

    // ---------------------------------------------------------------- Impale (Space-less dash: RMB)
    /// <summary>Dash (Movement). Spends all Rage on spawn. Hits (host contact events, delivered on the dash's last tick): k-th target
    /// Damage + BonusDamage x Rage (+Thrust) x (1 - DamageReductionPerHit)^k, EnergyGain; FullyCharged: knockback KnockbackRange /
    /// KnockbackDuration along the dash; CeremonialSpear heals Bonus + PerCharge x Rage; Skewer slows SlowDurationBase + Bonus x Rage.</summary>
    public sealed class ImpaleScript : KitScript
    {
        readonly ShifuData d;
        public ImpaleScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Impale", "SpearLungeImpale" }; } }
        public override string Mechanism { get { return "Dash; spends Rage; per hit Damage+BonusDamage*Rage(+Thrust) reduced per further target, EnergyGain; FullyCharged knockback; CeremonialSpear heal, Skewer slow"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            int max = d.MaxRageOf(ctx, o.Owner), rage = Math.Min(max, d.RageOf(o.Owner));
            bool full = o.State.Bool("FullyCharged");
            if (full) rage = max; else if (rage >= max) rage = max - 1;   // the synced flag says the host's Rage was not full
            o.Scratch["rage"] = rage; o.Scratch["full"] = full;
            Vector2 p; if (ctx.TryPosition(o.Owner, out p)) o.Scratch["start"] = p;
        }
        /// <summary>Measured: the host spends the Rage on the dash's last tick (removal), not on the spawn tick.</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            int cur = d.RageOf(o.Owner); d.Rage[o.Owner] = 0;
            if (cur > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ChargeProgress, Source = o.Owner, Target = o.Owner, Amount = -cur, Cause = o.Id, Note = "Rage" });
        }
        public Vector2 DashDirection(IKitContext ctx, KitObject o)
        {
            var tp = o.State.Vec("TargetPosition"); object s;
            if (o.Scratch.TryGetValue("start", out s)) { var v = tp - (Vector2)s; if (V2.Len(v) > 0.05f) return V2.Norm(v); }
            return d.Aim(ctx, o);
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (ShifuKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            int k = o.Get("hits", 0); o.Scratch["hits"] = k + 1;
            int rage = o.Get("rage", 0); bool full = o.Get("full", false);
            float dmg = o.Type.Single("Damage") + o.Type.Single("BonusDamage") * rage;
            if (ctx.HasRite(o.Owner, d.ThrustRite)) dmg += d.ThrustDamage + d.ThrustDamagePerCharge * rage;
            float fk = ShifuKit.Measured.ImpaleReductionPerHit && k > 0 ? (float)Math.Pow(1 - o.Type.Single("DamageReductionPerHit"), k) : 1f;
            dmg *= fk;
            d.Damage(ctx, o, target, dmg, "rage" + rage);
            d.NoteHit(ctx, o, false);
            bool ch = d.IsCharacter(target);
            if (ch && (k == 0 || !ShifuKit.Measured.ImpaleEnergyOnce)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (full || !ShifuKit.Measured.ImpaleKnockbackFullOnly) d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), DashDirection(ctx, o));
            if (ctx.HasRite(o.Owner, d.CeremonialSpearRite) && (k == 0 || !ShifuKit.Measured.CeremonialOncePerDash))
                d.Heal(ctx, o, o.Owner, (d.CeremonialHeal + d.CeremonialHealPerCharge * rage) * (ShifuKit.Measured.CeremonialReducedPerHit ? fk : 1f), "CeremonialSpear");
            if (ch && ctx.HasRite(o.Owner, d.SkewerRite)) d.Buff(ctx, o, target.Id, d.SkewerBuff, d.SkewerBase + d.SkewerBonus * rage, "Skewer");
        }
    }

    // ---------------------------------------------------------------- Javelin (Q) / Spear Slinger recast
    /// <summary>Projectile flight. Hit (enemy): Damage (+JavelinMaster) + EnergyGain; the owner leaps to the target (Buff = JavelinBuff, a
    /// TravelBuff whose Duration follows the distance: lerp(MinDuration, Duration, D / MaxRange)); DirtyTricks roots the target.</summary>
    public sealed class JavelinScript : KitScript
    {
        readonly ShifuData d;
        public JavelinScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Javelin", "SpearSlingerRecastJavelin" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage(+JavelinMaster)+EnergyGain, owner JavelinBuff travel to the target (distance Duration), DirtyTricks root"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (ShifuKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.JavelinMasterRite) ? d.JavelinMasterDamage : 0);
            if (ctx.HasRite(o.Owner, d.DirtyTricksRite)) dmg += d.DirtyTricksDamage;
            d.Damage(ctx, o, target, dmg);
            d.NoteHit(ctx, o, false);
            bool ch = d.IsCharacter(target);
            if (ch) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            int buff = o.Type.TypeId("Buff");
            if (buff != 0)
            {
                Vector2 p; float dist = 0;
                if (ctx.TryPosition(o.Owner, out p)) dist = Math.Max(0, V2.Dist(p, target.Position) - ShifuKit.Measured.JavelinStop);
                RetailType bt; float dur = d.Cat.TryGet(buff, out bt) ? DisplacementDef.For(bt).DurationFor(dist) : 0;
                d.Buff(ctx, o, o.Owner, buff, dur, "leap");
            }
            if (ch && ctx.HasRite(o.Owner, d.DirtyTricksRite)) d.Buff(ctx, o, target.Id, d.DirtyTricksBuff, d.DirtyTricksRoot, "DirtyTricks");
        }
        /// <summary>Measured: a Javelin that hits a wall (removal payload with the contact point and normal) also leaps the owner to it.</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Wall || !ShifuKit.Measured.JavelinWallLeap) return;
            int buff = o.Type.TypeId("Buff"); var p = o.Component as Projectile; if (buff == 0) return;
            var at = p != null ? p.Position : o.State.Vec("Position");
            Vector2 op; float dist = 0; if (ctx.TryPosition(o.Owner, out op)) dist = Math.Max(0, V2.Dist(op, at) - ShifuKit.Measured.JavelinWallStop);
            RetailType bt; float dur = d.Cat.TryGet(buff, out bt) ? DisplacementDef.For(bt).DurationFor(dist) : 0;
            d.Buff(ctx, o, o.Owner, buff, dur, "wallLeap");
        }
    }

    /// <summary>Harpoon (EX Javelin): projectile; hit Damage + pull (KnockbackRules). No v409 cast (data only).</summary>
    public sealed class HarpoonScript : KitScript
    {
        readonly ShifuData d;
        public HarpoonScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Harpoon" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage + KnockbackRules pull (no v409 evidence)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (ShifuKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            var s = KnockbackRules.For(o.Type); Vector2 p;
            if (s != null && ctx.TryPosition(o.Owner, out p)) d.Knockback(ctx, o, target, s, p - target.Position);
        }
    }

    // ---------------------------------------------------------------- Kunju (counter)
    /// <summary>Trance counter (DirectHitCounter). Negated hit: heal the holder Healing (+Mantra), leap at the attacker (KunjuFly with
    /// EnemyTarget), end the counter.</summary>
    public sealed class KunjuBuffScript : KitScript
    {
        readonly ShifuData d;
        public KunjuBuffScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "KunjuBuff" }; } }
        public override string Mechanism { get { return "counter: on negate heal Healing(+Mantra), KunjuFly travel at the attacker, RemoveSelf Triggered"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit)
        {
            if (o.Get("fired", false)) return; o.Scratch["fired"] = true;
            var holder = o.Target.IsNone ? o.Owner : o.Target;
            float heal = o.Type.Single("Healing") + (ShifuKit.Measured.KunjuMantraAdds && ctx.HasRite(o.Owner, d.MantraRite) ? d.MantraHeal : 0);
            d.Heal(ctx, o, holder, heal, "Kunju");
            int fly = o.Type.TypeId("KunjuFlyType");
            if (fly != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = holder, TypeId = fly, Duration = d.KunjuFly.Single("Duration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "KunjuFly" }.With("EnemyTarget", attacker.Id));
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = holder, Cause = o.Id, Note = KitRemoveReason.Triggered });
        }
    }

    /// <summary>KunjuFly (TravelBuff at the attacker). Landing (removal): BuffType (KunjuFleetfoot) + BuffType2 (readiness KunjuMeleeAttackBuff)
    /// on the holder, +Rage (FerociousStance ChargeAmount).</summary>
    public sealed class KunjuFlyScript : KitScript
    {
        readonly ShifuData d;
        public KunjuFlyScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "KunjuFly" }; } }
        public override string Mechanism { get { return "TravelBuff; landing: KunjuFleetfoot + KunjuMeleeAttackBuff, +Rage"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var holder = o.Target.IsNone ? o.Owner : o.Target;
            foreach (var f in new[] { "BuffType", "BuffType2" }) { int b = o.Type.TypeId(f); RetailType bt; if (b != 0) d.Buff(ctx, o, holder, b, d.Cat.TryGet(b, out bt) ? bt.Single("Duration") : 0, f); }
            if (ShifuKit.Measured.KunjuFlyRageAlways || ctx.HasRite(o.Owner, d.FerociousStanceRite)) d.AddRage(ctx, o, Math.Max(1, d.FerociousCharge));
        }
    }

    // ---------------------------------------------------------------- Fleetfoot / Tempest Rush
    /// <summary>Haste buffs (Effects fold SpeedModifier). ReadiedOffense: readiness (KunjuMeleeAttackBuff) when Fleetfoot ends; SwiftFeet:
    /// SwiftFeetBuff BonusDuration after it; Meditation heals allies (not Shifu, v410) within Radius on the cast.</summary>
    public sealed class FleetfootScript : KitScript
    {
        readonly ShifuData d;
        public FleetfootScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Fleetfoot", "TempestRushBuff" }; } }
        public override string Mechanism { get { return "haste buff; ReadiedOffense readiness at the end, SwiftFeet follow-up haste, Meditation ally heal"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (ctx.HasRite(o.Owner, d.ReadiedOffenseRite) && !ShifuKit.Measured.ReadinessOnFleetfootEnd) d.Buff(ctx, o, o.Owner, d.ReadinessBuff, 0, "ReadiedOffense");
            if (ctx.HasRite(o.Owner, d.MeditationRite))
            {
                Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
                foreach (var c in ctx.Characters)
                    if (c.Team == o.Team && !c.IsDead && d.IsCharacter(c) && !(ShifuKit.Measured.MeditationExcludesSelf && c.Id == o.Owner) && V2.Dist(c.Position, p) <= d.MeditationRadius + c.SpellCollisionRadius) d.Heal(ctx, o, c.Id, d.MeditationHeal, "Meditation");
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (ctx.HasRite(o.Owner, d.ReadiedOffenseRite) && ShifuKit.Measured.ReadinessOnFleetfootEnd && o.Type.Name == "Fleetfoot" && (ShifuKit.Measured.ReadinessNeedsHit == 0 || d.HitSince(o.Owner, o.SpawnMillis, ShifuKit.Measured.ReadinessNeedsHit == 1))) d.Buff(ctx, o, o.Owner, d.ReadinessBuff, 0, "ReadiedOffense");
            if (ctx.HasRite(o.Owner, d.SwiftFeetRite) && d.SwiftFeetBuff != null) d.Buff(ctx, o, o.Owner, d.SwiftFeetBuff.Id, d.SwiftFeetDuration, "SwiftFeet");
        }
    }

    // ---------------------------------------------------------------- Tendon Swing (EX)
    /// <summary>AreaMelee hit list. Per enemy: Damage (+WhirlingBlade) + BuffType (Incapacitate) for StunDuration; WhirlingBlade EnergyGain;
    /// ReadiedBlade grants readiness (KunjuMeleeAttackBuff) on a hit.</summary>
    public sealed class TendonSwingScript : KitScript
    {
        readonly ShifuData d;
        public TendonSwingScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TendonSwing" }; } }
        public override string Mechanism { get { return "AreaMelee hit list; Damage(+WhirlingBlade) + Incapacitate StunDuration; WhirlingBlade energy; ReadiedBlade readiness"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (ShifuKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            bool wb = ctx.HasRite(o.Owner, d.WhirlingBladeRite);
            d.Damage(ctx, o, target, o.Type.Single("Damage") + (wb ? d.WhirlingBladeDamage : 0));
            if (d.IsCharacter(target)) d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("StunDuration"), "Incapacitate");
            int k = o.Get("hits", 0); o.Scratch["hits"] = k + 1;
            if (wb && k == 0) d.Energy(ctx, o, d.WhirlingBladeEnergy, "WhirlingBlade");
            if (k == 0 && ctx.HasRite(o.Owner, d.ReadiedBladeRite)) d.Buff(ctx, o, o.Owner, d.ReadinessBuff, 0, "ReadiedBlade");
        }
    }

    // ---------------------------------------------------------------- Whirlwind (ultimate)
    /// <summary>Channel buff with Ticks: on spawn ShieldBuff (WhirlwindShield ShieldAmount for the buff Duration); TickCount ticks of
    /// Damage / TickCount to enemies within Radius (+their radius) of the holder.</summary>
    public sealed class WhirlwindScript : KitScript
    {
        readonly ShifuData d;
        public WhirlwindScript(ShifuData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WhirlwindBuff" }; } }
        public override string Mechanism { get { return "channel: WhirlwindShield on spawn; Ticks Damage/TickCount within Radius of the holder"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            int sb = o.Type.TypeId("ShieldBuff"); RetailType st;
            if (sb != 0 && d.Cat.TryGet(sb, out st))
            {
                float dur = o.State.Float("Duration", o.Type.Single("Duration"));
                d.Buff(ctx, o, o.Owner, sb, dur, "Shield");
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Owner, Amount = st.Single("ShieldAmount"), Duration = dur, Cause = o.Id, Note = "WhirlwindShield" });
            }
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); int n = o.Type.Int("TickCount");
            if (ctx.NowMillis - o.SpawnMillis < ShifuKit.Measured.WhirlwindTickDelayMs) return;
            int due = KitTicks.Due(o, ctx, dur, n, ShifuKit.Measured.WhirlwindTickOnImpact, true, Math.Min(ctx.FrameMillis, 34));   // look ahead one server frame (recorder gaps are longer)
            if (due <= 0) return;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float per = o.Type.Single("Damage") / Math.Max(1, n), r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!ShifuData.Enemy(c, o.Team)) continue;
                if (ShifuKit.Measured.RespectCounters && ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                Vector2 cp; if (!ctx.TryPosition(c.Id, out cp)) cp = c.Position;
                if (V2.Dist(cp, p) <= r + c.SpellCollisionRadius) for (int i = 0; i < due; i++) d.Damage(ctx, o, c, per, "tick");
            }
        }
    }
}
