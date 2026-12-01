// Jumong kit scripts on the data-driven host. NOTE: Jumong's retail folder is Characters\Seeker (champion type Seeker, 39373466 = ledger id).
// Only the bespoke residue lives here: flights (Projectile component incl. GuidedArrow bounces), throws (Strikes Throw: BearTrapThrow,
// RainOfArrowsThrow create their objects), the Black Arrow hop (Movement TravelBuff), buff timing (Effects) and the cast pipeline (Steady Shot
// charge, recasts) come from the family components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are
// switches in JumongKit.Measured with the gate that settles them (outputs/Data host - Jumong kit gate.json, v409 replays: Jumong has no v410
// recording; v409 gameplay data is identical, see Data host - v409 round trip.json).
//
// Install: JumongKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Jumong
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Seeker.</summary>
    public sealed class JumongData
    {
        public const string Folder = @"Characters\Seeker";
        public readonly RetailCatalog Cat;
        public readonly RetailType Mark, HuntingArrow, SteadyShot, BlackArrowProjectile, GuidedArrow, DragonSlayer, BearTrap, RainOfArrows, ProwlBuff;
        public readonly float MarkHealing, MarkDuration;
        public readonly int PowerShotRite, RejuvenatingShotRite, ViperRite, DeadeyeRite, PerfectShotRite, PrecisionRite, MarksmanRite, HailRite,
            DeadlyTrapRite, TrapperRite, DisablingTrapRite, PantherRite, DeathMarkRite, MarkedPreyRite, ArrowStormRite;
        public readonly float PowerShotBonusDamage, PowerShotMin, PowerShotMax, PowerShotDuration, PowerShotExMin, PowerShotExMax, PowerShotExDuration;
        public readonly float RejuvenatingHealing, RejuvenatingBonusHealing, ViperDuration, ViperFactor, DeadeyeMin, DeadeyeMax, PerfectShotStun,
            PrecisionDamage, PrecisionEnergy, HailFactor, DeathMarkDamage, PantherDuration, DisablingFactor, TrapperDurationFactor;
        public readonly int ViperBuff, PerfectShotBuff, DeadlyTrapDebuff, DisablingTrapDebuff, MarkedPreyDebuff;
        public readonly float DeadlyTrapDamage; public readonly HashSet<int> DeadlyTrapTriggers = new HashSet<int>();

        public JumongData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Mark = T("SeekersMarkBuff"); MarkHealing = Mark.Single("Healing"); MarkDuration = Mark.Single("Duration");
            HuntingArrow = T("HuntingArrow"); SteadyShot = T("SteadyShot"); BlackArrowProjectile = T("BlackArrowProjectile"); GuidedArrow = T("GuidedArrow");
            DragonSlayer = T("DragonSlayer"); BearTrap = T("BearTrap"); RainOfArrows = T("RainOfArrows"); ProwlBuff = T("ProwlBuff");
            var ps = T("PowerShotUpgrade"); PowerShotRite = ps.Id; PowerShotBonusDamage = ps.Single("BonusDamage");
            PowerShotMin = ps.Single("PowerShotMinRange"); PowerShotMax = ps.Single("PowerShotMaxRange"); PowerShotDuration = ps.Single("PowerShotKnockbackDuration");
            PowerShotExMin = ps.Single("PowerShotExMinRange"); PowerShotExMax = ps.Single("PowerShotExMaxRange"); PowerShotExDuration = ps.Single("PowerShotExKnockbackDuration");
            var rj = T("RejuvenatingShotUpgrade"); RejuvenatingShotRite = rj.Id; RejuvenatingHealing = rj.Single("Healing"); RejuvenatingBonusHealing = rj.Single("BonusHealing");
            var vi = T("ViperUpgrade"); ViperRite = vi.Id; ViperBuff = vi.TypeId("ViperBuff"); ViperDuration = vi.Single("ViperDuration"); ViperFactor = vi.Single("ViperFactor");
            var de = T("DeadeyeUpgrade"); DeadeyeRite = de.Id; DeadeyeMin = de.Single("MinDamage"); DeadeyeMax = de.Single("MaxDamage");
            var pf = T("PerfectShotUpgrade"); PerfectShotRite = pf.Id; PerfectShotBuff = pf.TypeId("BuffType"); PerfectShotStun = pf.Single("StunDuration");
            var pr = T("PrecisionUpgrade"); PrecisionRite = pr.Id; PrecisionDamage = pr.Single("PrecisionDamage"); PrecisionEnergy = pr.Single("EnergyBonus");
            MarksmanRite = T("MarksmanUpgrade").Id;
            var ha = T("HailUpgrade"); HailRite = ha.Id; HailFactor = ha.Single("HailFactor");
            var dt = T("DeadlyTrapUpgrade"); DeadlyTrapRite = dt.Id; DeadlyTrapDebuff = dt.TypeId("DebuffType");
            var dtd = cat.Get(DeadlyTrapDebuff); DeadlyTrapDamage = dtd != null ? dtd.Single("Damage") : 0;
            var tp = T("TrapperUpgrade"); TrapperRite = tp.Id; TrapperDurationFactor = tp.Single("DurationFactor");
            var di = T("DisablingTrapUpgrade"); DisablingTrapRite = di.Id; DisablingTrapDebuff = di.TypeId("DisablingTrapDebuff");
            var did = cat.Get(DisablingTrapDebuff); DisablingFactor = did != null ? did.Single("Factor") : 0;
            var pa = T("PantherUpgrade"); PantherRite = pa.Id; PantherDuration = pa.Single("PantherDuration");
            var dm = T("DeathMarkUpgrade"); DeathMarkRite = dm.Id; DeathMarkDamage = dm.Single("DeathMarkDamage");
            var mp = T("MarkedPreyUpgrade"); MarkedPreyRite = mp.Id; MarkedPreyDebuff = mp.TypeId("HeartseekerDebuff");
            ArrowStormRite = T("ArrowStormUpgrade").Id;
        }

        /// <summary>Champion or ArenaDummy (EnergyGain / debuffs apply to characters, not to Living objects).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy")); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static Vector2 PoseOf(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }

        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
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
            if (type == 0 || range <= 0) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = type, Duration = duration,
                Position = target.Position + d * range, Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }

        /// <summary>Live Hunter's Mark on <paramref name="target"/> (owned by <paramref name="owner"/> unless Measured.MarkAnyOwner).</summary>
        public bool HasMark(IKitContext ctx, EntityId target, EntityId owner)
        {
            foreach (var b in ctx.BuffsOn(target)) if (b.TypeId == Mark.Id && (JumongKit.Measured.MarkAnyOwner || b.Owner == owner)) return true;
            return false;
        }
        /// <summary>Consume the mark: RemoveBuff, the owner heals Mark.Healing (+<paramref name="bonusHeal"/>); DeathMark: DeathMarkDamage to the target.</summary>
        public bool Consume(IKitContext ctx, KitObject o, CharacterView target, float bonusHeal = 0)
        {
            var used = o.Get<HashSet<EntityId>>("consumed", null); if (used == null) o.Scratch["consumed"] = used = new HashSet<EntityId>();
            if (!HasMark(ctx, target.Id, o.Owner) || !used.Add(target.Id)) return false;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target.Id, TypeId = Mark.Id, Cause = o.Id, Note = "MarkConsumed" });
            Heal(ctx, o, o.Owner, MarkHealing + bonusHeal, "mark");
            if (ctx.HasRite(o.Owner, DeathMarkRite)) Damage(ctx, o, target.Id, DeathMarkDamage, "DeathMark");
            return true;
        }
        public void ApplyMark(IKitContext ctx, KitObject o, CharacterView target, string note = "mark")
        {
            Buff(ctx, o, target.Id, Mark.Id, JumongKit.Measured.MarkDurationFromData ? MarkDuration : 0, 0, note);
        }
        public static Vector2 ProjectilePos(KitObject o)
        {
            var p = o.Component as Projectile; if (p != null) return p.Position;
            return o.State.Vec("Position");
        }
        public static float Travel(KitObject o)
        {
            var p = o.Component as Projectile; return p != null ? V2.Dist(p.Position, p.StartPosition) : 0;
        }
    }

    public static class JumongKit
    {
        public static JumongData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by JumongGate on the v409 replays; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Any Jumong's mark counts (else only marks the hitting object's owner applied).</summary>
            public static bool MarkAnyOwner = false;
            /// <summary>ApplyBuff of the mark carries Mark.Duration (3 s).</summary>
            public static bool MarkDurationFromData = true;
            /// <summary>EnergyGain only for hits on characters (champions / dummies), not Living objects.</summary>
            /// <summary>Rejuvenating Shot heals Jumong: 0 = only BonusHealing on a mark consume (old data-only reading), 1 = Healing 6 on every Steady Shot
            /// character hit + BonusHealing 10 on a consume, 2 = Healing + BonusHealing both on a consume only (v410 261130-052127: consume heal 28 = 12 + 10 + 6).</summary>
            public static float RejuvenatingMode = 2;
            public static bool EnergyOnCharactersOnly = true;
            /// <summary>Black Arrow consumes an existing mark (BuffTypeConsume) before re-applying it.</summary>
            public static bool BlackArrowConsumes = true;
            /// <summary>Steady Shot knockback distance falls linearly with the distance travelled: MaxKnockbackRange at the start to MinKnockbackRange
            /// at Range (Dryads rule; else constant MaxKnockbackRange).</summary>
            public static bool SteadyShotKnockbackByTravel = true;
            /// <summary>Rain of Arrows applies the mark (BuffTypeMark) to enemies hit by its first tick.</summary>
            public static bool RainMarksFirstTick = true;
            /// <summary>Rain of Arrows Slow (BuffType/SlowFactor/SlowDuration) on every tick hit (else first tick only).</summary>
            public static bool RainSlowEveryTick = true;
            /// <summary>Bear Trap tests pre-move poses when false (measured winner: pre-move 132/134 vs post-move 125/127).</summary>
            public static bool TrapPostMove = false;   // measured: pre-move 132/134 trap hits, post-move 125/127 with 11 vs 4 unexplained Immobilize
            /// <summary>Hail rite: the Rain Slow factor becomes HailFactor (0.4; recorded 221/225), else SlowFactor 0.2.</summary>
            public static bool HailReplacesSlowFactor = true;
            /// <summary>Rain of Arrows' first tick fires the tick after the spawn (recorded marks/slows/damage one tick after the spawn).</summary>
            public static bool RainSkipSpawnTick = true;
            /// <summary>Black Arrow applies Hunter's Mark (its BuffType); measured false: 0/73 hits marked.</summary>
            public static bool BlackArrowMarks = false;
            /// <summary>Rain energy per character hit per tick (first tick EnergyGainInitial, later ticks EnergyGain; EnergyGainTotal = 3+1+1+1 is the
            /// per-target total), else once per tick capped at EnergyGainTotal per rain.</summary>
            public static bool RainEnergyPerTarget = true;
            /// <summary>Bear Trap springs on every enemy within EnterRadius (+SpellCollisionRadius), each giving EnergyGain (else the nearest only).</summary>
            public static bool TrapAllInRadius = true;
            /// <summary>Rain: EnergyGainInitial goes to each target's first hit by this rain, on whichever tick (else only on tick 0).</summary>
            public static bool RainInitialPerTarget = true;
            /// <summary>Prowl: enemies within ProwlBuff Radius (+SpellCollisionRadius) of Jumong get Hunter's Mark once per Prowl.</summary>
            public static bool ProwlMarksNearby = true;
            /// <summary>Extra reach (m) added to EnterRadius + SpellCollisionRadius for the trap test.</summary>
            public static float TrapExtraReach = 0f;
            /// <summary>Dragon Slayer damage = MinDamage + (MaxDamage - MinDamage) x ChargeupFraction (else MinDamage).</summary>
            public static bool DragonSlayerDamageByCharge = true;
            /// <summary>Dragon Slayer consumes Hunter's Mark (measured false: t2988 57.8 = 45 + 15 x 0.85 with a live mark, no DeathMark 3).</summary>
            public static bool DragonSlayerConsumes = false;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(JumongKit).Assembly.GetTypes())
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
            Data = new JumongData(cat);
            Scripts.AddRange(new KitScript[] {
                new HuntingArrowScript(Data), new SteadyShotScript(Data), new BlackArrowProjectileScript(Data), new BlackArrowScript(Data), new GuidedArrowScript(Data),
                new RainOfArrowsScript(Data), new BearTrapScript(Data), new BearTrapThrowScript(Data), new DragonSlayerScript(Data), new SeekersArrowScript(Data), new ProwlScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Hunting Arrow (M1)
    /// <summary>Projectile flight. Enemy hit: Damage + EnergyGain (characters); a live mark is consumed (BuffTypeConsume): owner heals Mark.Healing.</summary>
    public sealed class HuntingArrowScript : KitScript
    {
        readonly JumongData d;
        public HuntingArrowScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HuntingArrow" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage+EnergyGain; consumes Hunter's Mark (owner heals Mark.Healing; DeathMark damage)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ch = d.IsCharacter(target);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (ch || !JumongKit.Measured.EnergyOnCharactersOnly) JumongData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (ch) d.Consume(ctx, o, target);
        }
    }

    // ---------------------------------------------------------------- Steady Shot (M2)
    /// <summary>Projectile flight. Enemy hit: Damage (+PowerShot BonusDamage) + EnergyGain, knockback KnockbackType along Direction
    /// (Min/MaxKnockbackRange, KnockbackDuration; PowerShot: PowerShotMin/MaxRange, PowerShotKnockbackDuration); consumes the mark
    /// (RejuvenatingShot: + BonusHealing); PerfectShot: Stun StunDuration.</summary>
    public sealed class SteadyShotScript : KitScript
    {
        readonly JumongData d;
        public SteadyShotScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SteadyShot" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage(+PowerShot)+EnergyGain, knockback along Direction, consumes the mark (+RejuvenatingShot); PerfectShot stun"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ch = d.IsCharacter(target), power = ctx.HasRite(o.Owner, d.PowerShotRite);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (power ? d.PowerShotBonusDamage : 0));
            if (ch || !JumongKit.Measured.EnergyOnCharactersOnly) JumongData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            float max = power ? d.PowerShotMax : o.Type.Single("MaxKnockbackRange"), min = power ? d.PowerShotMin : o.Type.Single("MinKnockbackRange");
            float dur = power ? d.PowerShotDuration : o.Type.Single("KnockbackDuration");
            float range = max;
            if (JumongKit.Measured.SteadyShotKnockbackByTravel)
            {
                float rg = o.State.Float("Range", o.Type.Single("Range")), k = rg > 0 ? Math.Min(1f, JumongData.Travel(o) / rg) : 0;
                range = max - (max - min) * k;
            }
            JumongData.Knockback(ctx, o, target, o.Type.TypeId("KnockbackType"), o.State.Vec("Direction"), range, dur, power ? "PowerShot" : null);
            if (!ch) return;
            bool rejuv = ctx.HasRite(o.Owner, d.RejuvenatingShotRite); int rm = (int)JumongKit.Measured.RejuvenatingMode;
            if (rejuv && rm == 1) JumongData.Heal(ctx, o, o.Owner, d.RejuvenatingHealing, "RejuvenatingShot");
            d.Consume(ctx, o, target, rejuv ? d.RejuvenatingBonusHealing + (rm == 2 ? d.RejuvenatingHealing : 0) : 0);
            if (ctx.HasRite(o.Owner, d.PerfectShotRite)) JumongData.Buff(ctx, o, target.Id, d.PerfectShotBuff, d.PerfectShotStun, 0, "PerfectShot");
        }
    }

    // ---------------------------------------------------------------- Black Arrow (Space): hop + arrow
    /// <summary>BlackArrowProjectile flight (spawned by the BlackArrow hop). Enemy hit: Damage (+Precision) + EnergyGain (+Precision EnergyBonus),
    /// consumes a live mark (BuffTypeConsume) and applies BuffType (Hunter's Mark).</summary>
    public sealed class BlackArrowProjectileScript : KitScript
    {
        readonly JumongData d;
        public BlackArrowProjectileScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BlackArrowProjectile" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage(+Precision)+EnergyGain(+Precision); consume then apply Hunter's Mark"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ch = d.IsCharacter(target), prec = ctx.HasRite(o.Owner, d.PrecisionRite);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (prec ? d.PrecisionDamage : 0));
            if (ch || !JumongKit.Measured.EnergyOnCharactersOnly) JumongData.Energy(ctx, o, o.Type.Single("EnergyGain") + (prec ? d.PrecisionEnergy : 0));
            if (!ch) return;
            if (JumongKit.Measured.BlackArrowConsumes) d.Consume(ctx, o, target);
            if (JumongKit.Measured.BlackArrowMarks) d.ApplyMark(ctx, o, target);
        }
    }

    /// <summary>BlackArrow hop (TravelBuff on Jumong, Movement). Viper rite: ViperBuff (GradualHaste) ViperFactor for ViperDuration on the owner.</summary>
    public sealed class BlackArrowScript : KitScript
    {
        readonly JumongData d;
        public BlackArrowScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BlackArrow" }; } }
        public override string Mechanism { get { return "TravelBuff hop (Movement); Viper: GradualHaste ViperFactor/ViperDuration on the owner"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (ctx.HasRite(o.Owner, d.ViperRite)) JumongData.Buff(ctx, o, o.Owner, d.ViperBuff, d.ViperDuration, d.ViperFactor, "Viper");
        }
    }

    // ---------------------------------------------------------------- Guided Arrow (EX M1)
    /// <summary>BouncingProjectile (each leg is its own entity). Enemy hit: Damage + Hunter's Mark (BuffType).</summary>
    public sealed class GuidedArrowScript : KitScript
    {
        readonly JumongData d;
        public GuidedArrowScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "GuidedArrow" }; } }
        public override string Mechanism { get { return "BouncingProjectile legs; hit Damage + Hunter's Mark"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (d.IsCharacter(target)) d.ApplyMark(ctx, o, target);
        }
    }

    // ---------------------------------------------------------------- Rain of Arrows (Q) / Arrow Storm
    /// <summary>Ticks area (TickOnImpact: ticks at k*D/(n-1)). Each tick: enemies within Radius (+SpellCollisionRadius) of Position take Damage/TickCount
    /// and Slow (BuffType, SlowFactor, SlowDuration); first tick: Hunter's Mark (BuffTypeMark). Energy: EnergyGainInitial on the first tick that hits,
    /// EnergyGain per later tick that hits, capped at EnergyGainTotal.</summary>
    public sealed class RainOfArrowsScript : KitScript
    {
        readonly JumongData d;
        public RainOfArrowsScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RainOfArrows", "RainOfArrowStorm" }; } }
        public override string Mechanism { get { return "Ticks area: Damage/TickCount + Slow per tick to enemies in Radius; first tick Hunter's Mark; energy initial/per tick capped"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount"); float dur = o.Type.Single("Duration");
            int fire = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), JumongKit.Measured.RainSkipSpawnTick);
            for (int i = 0; i < fire; i++) Pulse(ctx, o, KitTicks.Done(o) - fire + i);
        }
        void Pulse(IKitContext ctx, KitObject o, int k)
        {
            var at = o.State.Vec("Position"); float r = o.Type.Single("Radius"); int n = Math.Max(1, o.Type.Int("TickCount"));
            float per = o.Type.Single("Damage") / n; int hits = 0, firsts = 0;
            var seen = o.Get<HashSet<EntityId>>("seen", null); if (seen == null) o.Scratch["seen"] = seen = new HashSet<EntityId>();
            float slow = JumongKit.Measured.HailReplacesSlowFactor && ctx.HasRite(o.Owner, d.HailRite) ? d.HailFactor : o.Type.Single("SlowFactor");
            foreach (var c in ctx.Characters)
            {
                if (!JumongData.Enemy(c, o.Team)) continue;
                if (V2.Dist(c.Position, at) > r + c.SpellCollisionRadius) continue;
                bool ch = d.IsCharacter(c);
                d.Damage(ctx, o, c.Id, per, "tick" + k);
                if (ch) { hits++; if (seen.Add(c.Id)) firsts++; }
                if (ch && (k == 0 || JumongKit.Measured.RainSlowEveryTick)) JumongData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("SlowDuration"), slow, "Slow");
                if (ch && k == 0 && JumongKit.Measured.RainMarksFirstTick) JumongData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffTypeMark"), d.MarkDuration, 0, "mark");
            }
            if (hits == 0) return;
            float e = k == 0 ? o.Type.Single("EnergyGainInitial") : o.Type.Single("EnergyGain");
            if (JumongKit.Measured.RainEnergyPerTarget)
                e = JumongKit.Measured.RainInitialPerTarget ? firsts * o.Type.Single("EnergyGainInitial") + (hits - firsts) * o.Type.Single("EnergyGain") : e * hits;
            else { float got = o.Get("energy", 0f), total = o.Type.Single("EnergyGainTotal"); e = Math.Min(e, Math.Max(0, total - got)); o.Scratch["energy"] = got + e; }
            JumongData.Energy(ctx, o, e);
        }
    }

    // ---------------------------------------------------------------- Bear Trap (E)
    /// <summary>Trap object created by BearTrapThrow (Strikes Throw). After ActivationTime the first enemy within EnterRadius (+SpellCollisionRadius)
    /// springs it: DebuffType (Immobilize) for DebuffDuration, owner EnergyGain; DeadlyTrap / DisablingTrap / MarkedPrey debuffs.</summary>
    public sealed class BearTrapScript : KitScript
    {
        readonly JumongData d;
        public BearTrapScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BearTrap" }; } }
        public override string Mechanism { get { return "trap: armed after ActivationTime; first enemy within EnterRadius: Immobilize DebuffDuration + EnergyGain; DeadlyTrap/DisablingTrap/MarkedPrey"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("sprung", false)) return;
            if ((ctx.NowMillis - o.SpawnMillis) / 1000f < o.Type.Single("ActivationTime") - 0.0005f) return;
            var at = o.State.Vec("Position"); float r = o.Type.Single("EnterRadius");
            foreach (var c in ctx.Characters)
            {
                if (!JumongData.Enemy(c, o.Team) || !d.IsCharacter(c)) continue;
                float dist = V2.Dist(JumongKit.Measured.TrapPostMove ? JumongData.PoseOf(ctx, c) : c.Position, at) - c.SpellCollisionRadius;
                if (dist <= r + JumongKit.Measured.TrapExtraReach)
                {
                    o.Scratch["sprung"] = true;
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = o.Id, Cause = o.Id, Note = KitRemoveReason.Triggered });
                    return;
                }
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Removed || reason == KitRemoveReason.Duration) return;
            var at = o.State.Vec("Position"); float r = o.Type.Single("EnterRadius");
            CharacterView best = default(CharacterView); float bd = float.MaxValue;
            foreach (var c in ctx.Characters)
            {
                if (!JumongData.Enemy(c, o.Team) || !d.IsCharacter(c)) continue;
                float dist = V2.Dist(JumongKit.Measured.TrapPostMove ? JumongData.PoseOf(ctx, c) : c.Position, at) - c.SpellCollisionRadius;
                if (dist > r + JumongKit.Measured.TrapExtraReach) continue;
                if (JumongKit.Measured.TrapAllInRadius) Spring(ctx, o, c);
                else if (dist < bd) { bd = dist; best = c; }
            }
            if (bd != float.MaxValue) Spring(ctx, o, best);
        }
        void Spring(IKitContext ctx, KitObject o, CharacterView c)
        {
            JumongData.Buff(ctx, o, c.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), 0, "trap");
            JumongData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (ctx.HasRite(o.Owner, d.DeadlyTrapRite)) JumongData.Buff(ctx, o, c.Id, d.DeadlyTrapDebuff, 0, 0, "DeadlyTrap");
            if (ctx.HasRite(o.Owner, d.DisablingTrapRite)) JumongData.Buff(ctx, o, c.Id, d.DisablingTrapDebuff, 0, 0, "DisablingTrap");
            if (ctx.HasRite(o.Owner, d.MarkedPreyRite)) d.ApplyMark(ctx, o, c, "MarkedPrey");
        }
    }

    /// <summary>Trapper: the first BearTrapThrow's landing throws TrapObject (BearTrapThrowSecond) from the landing point along the flight,
    /// TargetPosition = landing + flight direction x Distance 1.85 (v409 240402-053145: second throw spawned on the first's removal tick,
    /// StartPosition = the first TargetPosition, target 1.85 m further, 6/6 within 0.01 m).</summary>
    public sealed class BearTrapThrowScript : KitScript
    {
        readonly JumongData d;
        public BearTrapThrowScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BearTrapThrow" }; } }
        public override string Mechanism { get { return "Throw (Strikes); Trapper: landing throws TrapObject 1.85 m further along the flight"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Landed || !ctx.HasRite(o.Owner, d.TrapperRite)) return;
            var up = ctx.Catalog.Get(d.TrapperRite); int trap = up.TypeId("TrapObject"); if (trap == 0) return;
            Vector2 sp = o.State.Vec("StartPosition"), tp = o.State.Vec("TargetPosition"); var v = tp - sp;
            var dir = V2.Len(v) > 1e-4f ? V2.Norm(v) : new Vector2(1, 0);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = trap, Position = tp, Direction = dir, AbilityType = o.AbilityType, Cause = o.Id, Note = "Trapper" }
                .With("TargetPosition", tp + dir * up.Single("Distance", 1.85f)));
        }
    }

    // ---------------------------------------------------------------- Dragon Slayer (R)
    /// <summary>Carrying projectile: the first enemy hit does not end the flight. Hit: damage MinDamage + (MaxDamage - MinDamage) x ChargeupFraction
    /// (synced spawn field; Deadeye adds MinDamage..MaxDamage the same way), CCType (DragonSlayerControlDebuff, carried) for CCDuration, mark consumed.
    /// Later contacts with other enemies: TargetDamage. Flight end with a carried target: BuffType (DragonSlayerStun) for BuffDuration.</summary>
    public sealed class DragonSlayerScript : KitScript
    {
        readonly JumongData d;
        public DragonSlayerScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DragonSlayer" }; } }
        public override string Mechanism { get { return "carrying Projectile; hit damage by ChargeupFraction (MinDamage..MaxDamage, +Deadeye), ControlDebuff CCDuration, mark consumed; flight end: DragonSlayerStun BuffDuration on the carried target"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var carried = o.Get("carried", default(EntityId));
            if (carried == target.Id) return;
            if (!carried.IsNone) { d.Damage(ctx, o, target.Id, o.Type.Single("TargetDamage"), "pass"); return; }
            o.Scratch["carried"] = target.Id;
            float k = JumongKit.Measured.DragonSlayerDamageByCharge ? Math.Max(0, Math.Min(1, o.State.Float("ChargeupFraction", 1))) : 0;
            float dmg = o.Type.Single("MinDamage") + (o.Type.Single("MaxDamage") - o.Type.Single("MinDamage")) * k;
            if (ctx.HasRite(o.Owner, d.DeadeyeRite)) dmg += d.DeadeyeMin + (d.DeadeyeMax - d.DeadeyeMin) * k;
            d.Damage(ctx, o, target.Id, dmg, "charge " + k.ToString("0.00"));
            if (!d.IsCharacter(target)) return;
            if (JumongKit.Measured.DragonSlayerConsumes) d.Consume(ctx, o, target);
            JumongData.Buff(ctx, o, target.Id, o.Type.TypeId("CCType"), o.Type.Single("CCDuration"), 0, "carry");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var carried = o.Get("carried", default(EntityId));
            if (carried.IsNone || reason == KitRemoveReason.Removed) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = carried, TypeId = o.Type.TypeId("BuffType"), Duration = o.Type.Single("BuffDuration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "stun" });
        }
    }

    // ---------------------------------------------------------------- Seeker's Arrow (EX M2)
    /// <summary>SeekersArrow projectile + SeekersArrowOrb boomerang (CurveProjectile2). Enemy hit: Damage; consumes the mark; orb: BuffType (GradualSlow).</summary>
    public sealed class SeekersArrowScript : KitScript
    {
        readonly JumongData d;
        public SeekersArrowScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SeekersArrow", "SeekersArrowOrb" }; } }
        public override string Mechanism { get { return "Projectile / boomerang orb; hit Damage, consumes the mark; orb GradualSlow"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (!d.IsCharacter(target)) return;
            d.Consume(ctx, o, target);
            if (o.Type.Name == "SeekersArrowOrb") JumongData.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"));
        }
    }

    // ---------------------------------------------------------------- Prowl (F)
    /// <summary>ProwlBuff on Jumong (haste HasteFactor, stealth; Effects). Nothing bespoke scored yet.</summary>
    public sealed class ProwlScript : KitScript
    {
        readonly JumongData d;
        public ProwlScript(JumongData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ProwlBuff" }; } }
        public override string Mechanism { get { return "self buff (Effects: HasteFactor, Duration); enemies within Radius of the holder get Hunter's Mark once"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (!JumongKit.Measured.ProwlMarksNearby) return;
            Vector2 p; if (!ctx.TryPosition(o.Target.IsNone ? o.Owner : o.Target, out p)) return;
            var done = o.Get<HashSet<EntityId>>("marked", null); if (done == null) o.Scratch["marked"] = done = new HashSet<EntityId>();
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
                if (JumongData.Enemy(c, o.Team) && d.IsCharacter(c) && V2.Dist(JumongData.PoseOf(ctx, c), p) <= r + c.SpellCollisionRadius && done.Add(c.Id))
                    JumongData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), d.MarkDuration, 0, "Prowl");
        }
    }
}
