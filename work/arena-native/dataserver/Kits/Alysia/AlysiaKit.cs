// Alysia (retail folder Characters\Frost, internal FrostMage) kit scripts on the data-driven host. Only the bespoke residue lives here: the
// Chill meter (FrostDebuff.FrostFactor), Frozen escalation with its 20-point shell, per-object hit consequences and rite hooks. Projectile
// flight (Splinter = Frost Bolt, IceLance, PolarBarrierProjectileAlt seed), throw landing and the ColdSnapArea spawn (Strikes T9), TravelBuff
// motion (Snowboard), buff timing and speed folds come from the family components. Every number is a retail constant read by name; measured
// rules are marked "measured" with the gate that settles them (outputs/Data host - Alysia kit gate.json, AlysiaGate.exe on 261124-060238, the
// only v410 recording with a FrostMage).
//
// Name map (retail object -> in-game ability): Splinter/SplinterSecondAbility = Frost Bolt chain (M1), IceLance = Ice Lance (M2),
// Snowboard = Snowboard (Space), GlacialPrismSingleTarget + GlacialPrism = Glacial Prism ally shield (Q), ColdSnapThrow + ColdSnapArea =
// Flash Freeze (E; the area is Snowstorm's lingering field), PolarBarrierHelper + PolarBarrierProjectileAlt = Arctic Wind wall (R),
// Avalanche + AvalancheStatue = ultimate, SnowConeChannel = EX Flash Freeze (cone channel), IceBlock = EX Glacial Prism.
//
// Install: AlysiaKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using MathCore;

namespace DataHost.Kits.Alysia
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name.</summary>
    public sealed class AlysiaData
    {
        public readonly RetailCatalog Cat;
        public readonly RetailType FrostDebuff, Frozen, GlacialPrism, Single, ArcticCloak, CrystallineLattice, ArcticBlast, FigureSkating, Snowstorm,
            IceBreaker, CryogenicLance, PiercingLance, WinterIsComing, FrozenMuse, IceAge, Blizzard, FrostNova, ShatteringBarrier, IceEncompassing, LastMinute;
        public readonly float MaxFrost, Decay, DecayDelay;
        public readonly int ColdSnapAbility, PrismAbility;

        public AlysiaData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(@"Characters\Frost", StringComparison.Ordinal)) ?? cat.Find(n);
            FrostDebuff = T("FrostDebuff"); Frozen = cat.Get(FrostDebuff.TypeId("DebuffType")); GlacialPrism = T("GlacialPrism"); Single = T("GlacialPrismSingleTarget");
            ArcticCloak = T("ArcticCloakUpgrade"); CrystallineLattice = T("CrystallineLatticeUpgrade"); ArcticBlast = T("ArcticBlastUpgrade"); FigureSkating = T("FigureSkatingUpgrade");
            Snowstorm = T("SnowstormUpgrade"); IceBreaker = T("IceBreakerUpgrade"); CryogenicLance = T("CryogenicLanceUpgrade"); PiercingLance = T("PiercingLanceUpgrade");
            WinterIsComing = T("WinterIsComingUpgrade"); FrozenMuse = T("FrozenMuseUpgrade"); IceAge = T("IceAgeUpgrade"); Blizzard = T("BlizzardUpgrade");
            FrostNova = T("FrostNovaUpgrade"); ShatteringBarrier = T("ShatteringBarrierUpgrade"); IceEncompassing = T("IceEncompassingUpgrade"); LastMinute = T("LastMinuteAdjustmentUpgrade");
            MaxFrost = FrostDebuff.Single("MaxFrost"); Decay = FrostDebuff.Single("FrostDecay"); DecayDelay = FrostDebuff.Single("FrostDecayDelay");
            ColdSnapAbility = T("ColdSnapAbility").Id; PrismAbility = T("GlacialPrismAbility").Id;
        }

        RetailType Find(int id) { RetailType t; return id != 0 && Cat.TryGet(id, out t) ? t : null; }
        /// <summary>Champions and arena dummies take debuffs and give energy; Living objects (RiteOfBonesObject, walls) take damage only
        /// (measured: Splinter/ColdSnap hits on RiteOfBonesObject raise Alysia's Damage stat, no FrostDebuff spawns on them).</summary>
        public bool TakesDebuffs(CharacterView c) { var t = Find(c.TypeId); return t != null && (t.Is("Character") || t.Name == "ArenaDummy"); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead && !c.IsUnHitable; }

        public static void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Energy(IKitContext ctx, KitObject o, float amount)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id }); }
        public static void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration = 0, string note = null, float amount = 0)
        { if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Shield(IKitContext ctx, KitObject o, EntityId target, float amount, float duration, string note)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = target, Amount = amount, Duration = duration, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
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
        public static Vector2 Pos(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }
    }

    /// <summary>
    /// The Chill meter (FrostDebuff, DestroyAfterDuration False, spawned with Duration = MaxFrost). Server-only state per target, kept here
    /// because KitApi has no cross-object state (change request). Rules (measured on the synced FrostFactor, every tick of 87 meters):
    ///   Add: FrostFactor += amount on the hit tick, unclamped (1.25 is synced), ignored while the target is Frozen.
    ///   Each later tick: clamp to MaxFrost, then when now - lastAdd >= FrostDecayDelay (0.5 s) subtract FrostDecay (0.25/s) * frame.
    ///   Reaching 0 removes the meter (empty payload); a Frozen application removes it (next tick, measured).
    /// </summary>
    public sealed class FrostMeter
    {
        public EntityId Target, Owner; public float Factor; public int LastAdd, Prev; public bool Live = true; public int EndAt = -1; public string EndWhy;
        public bool Spawned, Added;
        /// <summary>FrostFactor after the previous update (retail LastFrostFactor) and the tick the decay delay restarted.</summary>
        public float Last; public int ResetAt;
    }

    public static class Frost
    {
        public static readonly Dictionary<EntityId, FrostMeter> Meters = new Dictionary<EntityId, FrostMeter>();
        /// <summary>target -> (Frozen start, expiry) in world ms; ByScript = applied by a kit script (a recorded spawn seen this tick does not block
        /// the script that applies it: the gate creates recorded objects before the tick's hits).</summary>
        public sealed class FrozenState { public int Start, End; public bool ByScript; }
        public static readonly Dictionary<EntityId, FrozenState> FrozenUntil = new Dictionary<EntityId, FrozenState>();
        static int now;
        public static void Reset() { Meters.Clear(); FrozenUntil.Clear(); lastWorldMillis = int.MinValue; lastWorld = null; }
        static int lastWorldMillis = int.MinValue; static WeakReference lastWorld;
        /// <summary>A new match drops every meter and Frozen record of the previous one (entity ids repeat across matches): a different
        /// IKitContext instance (one per MatchSim / per gate replay) or a world clock that runs backwards. A replay gate also resets explicitly;
        /// a live host or the drill runner (fresh MatchSim per scenario) relies on this.</summary>
        public static void World(IKitContext ctx)
        {
            bool other = lastWorld != null && !ReferenceEquals(lastWorld.Target, ctx);
            if (other || ctx.NowMillis < lastWorldMillis) { Meters.Clear(); FrozenUntil.Clear(); }
            if (lastWorld == null || other) lastWorld = new WeakReference(ctx);
            lastWorldMillis = ctx.NowMillis;
        }
        public static void Clock(IKitContext ctx) { World(ctx); now = ctx.NowMillis; }
        public static bool IsFrozen(EntityId t) { FrozenState f; return FrozenUntil.TryGetValue(t, out f) && now < f.End && (f.Start < now || f.ByScript); }
        public static bool IsFrozenAt(IKitContext ctx, EntityId t) { World(ctx); now = ctx.NowMillis; return IsFrozen(t); }
        public static bool Chilled(IKitContext ctx, EntityId t) { World(ctx); FrostMeter m; if (!Meters.TryGetValue(t, out m) || !m.Live || !m.Added || m.EndAt >= 0) return false; Advance(ctx, m); return m.Live; }
        public static float Factor(IKitContext ctx, EntityId t) { return Chilled(ctx, t) ? Meters[t].Factor : 0; }

        /// <summary>The meter's own update (retail FrostDebuff tick), run once per world tick before any of that tick's adds, whatever order the
        /// host runs scripts in (measured: the update sees an add one tick late). A changed FrostFactor (an add since the last update) is clamped
        /// to MaxFrost and restarts the delay; otherwise it decays by FrostDecay * frame once FrostDecayDelay passed since the restart.</summary>
        public static void Advance(IKitContext ctx, FrostMeter m)
        {
            if (!m.Added || ctx.NowMillis <= m.Prev) return;
            var d = AlysiaKit.Data;
            if (Math.Abs(m.Factor - m.Last) > 1e-6f) { m.Factor = Math.Min(m.Factor, d.MaxFrost); m.ResetAt = ctx.NowMillis; }
            else
            {
                int since = ctx.NowMillis - m.ResetAt;
                bool decay = AlysiaKit.Measured.DecayAtDelay ? since >= d.DecayDelay * 1000f - 0.5f : since > d.DecayDelay * 1000f + 0.5f;
                if (decay) m.Factor = Math.Max(0, m.Factor - d.Decay * (ctx.NowMillis - m.Prev) / 1000f);
            }
            m.Last = m.Factor; m.Prev = ctx.NowMillis;
            if (m.Factor <= 1e-6f) { m.Live = false; m.EndWhy = "Thawed"; }
        }

        /// <summary>Add chill. A new meter is an ApplyBuff of FrostDebuff (Duration = MaxFrost, Amount = the first FrostFactor).</summary>
        public static void Add(IKitContext ctx, KitObject o, CharacterView target, float amount, string note = null)
        {
            var d = AlysiaKit.Data;
            if (amount <= 0 || !d.TakesDebuffs(target) || IsFrozenAt(ctx, target.Id)) return;
            FrostMeter m;
            if (Meters.TryGetValue(target.Id, out m) && m.Live && m.Added && m.EndAt < 0) Advance(ctx, m);
            if (m == null || !m.Live || !m.Added || m.EndAt >= 0)
            {
                if (m == null || !m.Live || m.EndAt >= 0) Meters[target.Id] = m = new FrostMeter { Target = target.Id, Owner = o.Owner, Factor = 0, Prev = ctx.NowMillis };
                m.Prev = ctx.NowMillis;
                m.Factor = 0;
                AlysiaData.Buff(ctx, o, target.Id, d.FrostDebuff.Id, d.MaxFrost, note ?? "Chill", amount);
            }
            m.Factor += amount; m.LastAdd = ctx.NowMillis; m.Added = true;
        }

        /// <summary>Frozen escalation: Frozen buff (Duration, shell = ShieldAmount on the application) and the meter ends.</summary>
        public static void Freeze(IKitContext ctx, KitObject o, CharacterView target, float duration, float shell, string note, bool meterEndsSameTick = false)
        {
            var d = AlysiaKit.Data;
            if (!d.TakesDebuffs(target) || IsFrozenAt(ctx, target.Id)) return;
            AlysiaData.Buff(ctx, o, target.Id, d.Frozen.Id, duration, note, shell);
            AlysiaData.Shield(ctx, o, target.Id, shell, duration, "Frozen shell");
            FrozenUntil[target.Id] = new FrozenState { Start = ctx.NowMillis, End = ctx.NowMillis + (int)Math.Round(duration * 1000), ByScript = true };
            FrostMeter m;
            if (Meters.TryGetValue(target.Id, out m) && m.Live) { m.EndAt = ctx.NowMillis + (AlysiaKit.Measured.MeterEndsTickAfterFreeze && !meterEndsSameTick ? 1 : 0); m.EndWhy = "Frozen"; }
        }
    }

    public static class AlysiaKit
    {
        public static AlysiaData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by AlysiaGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>The meter of a target that gets Frozen is removed on the tick after the freeze (ColdSnap 3/3) instead of the same tick.</summary>
            public static bool MeterEndsTickAfterFreeze = true;
            /// <summary>Decay starts on the first tick with now - lastAdd >= FrostDecayDelay (else: strictly greater).</summary>
            public static bool DecayAtDelay = true;
            /// <summary>Ice Lance freezes (StunDebuffType) a target whose meter is already full before the hit (Applications A4 escalation).</summary>
            public static bool LanceFreezesFullMeter = false;
            /// <summary>IceBreaker: Ice Lance on a Frozen target removes the Frozen (no shell absorption) and deals its full damage.</summary>
            public static bool IceBreakerShatters = true;
            /// <summary>SnowConeChannel ticks: TickOnImpact k*D/(n-1), first tick on spawn+1 (7 ticks over 1.2 s).</summary>
            public static bool ConeSkipsSpawnTick = true;
            /// <summary>Cone half-angle = Angle (30) if true, Angle/2 if false.</summary>
            public static bool ConeAngleIsHalf = true;
            /// <summary>Avalanche corridor length = Range from the statue start (else from the Avalanche Position).</summary>
            public static bool AvalancheFromStatue = true;
            /// <summary>Avalanche corridor half width = Width/2 + body radius (else Width/2).</summary>
            public static bool AvalancheAddsBody = true;
            /// <summary>Snowboard chills enemies around the owner on the tick after the travel spawn (measured 26/26 spawn+1).</summary>
            public static bool SnowboardChillSpawnPlusOne = true;
            /// <summary>Arctic Wind wall travels Range over StopAge (7.5 m in 0.5 s, then stops) instead of Speed 3.5 (measured: knockback targets sit
            /// 5.4 m past the Speed-based centre).</summary>
            public static bool WallSpeedFromRange = true;
            /// <summary>Arctic Wind contact also chills (Frost 0.625 constant). Measured 0/3: no FrostDebuff spawns at wall knockbacks.</summary>
            public static bool WallChills = false;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new AlysiaData(cat);
            Scripts.AddRange(new KitScript[] {
                new FrostDebuffScript(Data), new FrozenScript(Data), new SplinterScript(Data), new IceLanceScript(Data), new ColdSnapThrowScript(Data),
                new ColdSnapAreaScript(Data), new SingleTargetScript(Data), new GlacialPrismScript(Data), new SnowboardScript(Data), new SnowConeScript(Data), new AvalancheScript(Data),
                new PolarBarrierScript(Data), new IceBlockScript(Data), new FractalSplinterScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    static class Ticks
    {
        /// <summary>Retail Ticks component (Effects B7, as in the Ashka/Lucie kits): TickOnImpact k*D/(n-1) else (k+1)*D/n; a tick fires on the
        /// world tick where age + frame >= its time (one-frame look-ahead).</summary>
        public static int Due(KitObject o, IKitContext ctx, float duration, int count, bool onImpact, bool skipSpawnTick)
        {
            return KitTicks.Due(o, ctx, duration, count, onImpact, skipSpawnTick);   // shared implementation (KitApi)
        }
    }

    // ---------------------------------------------------------------- Chill meter / Frozen
    /// <summary>FrostDebuff (meter): decay per tick (clamp to MaxFrost, then FrostDecay*frame after FrostDecayDelay); removed at 0 or on Frozen.
    /// The slow (MaxSlow * SlowCurve(FrostFactor)) is the Effects fold (change request: a curve-driven slow modification).</summary>
    public sealed class FrostDebuffScript : KitScript
    {
        readonly AlysiaData d;
        public FrostDebuffScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FrostDebuff" }; } }
        public override string Mechanism { get { return "Chill meter: FrostFactor += hit Frost (unclamped on the hit tick); later ticks clamp to MaxFrost 1, decay 0.25/s after 0.5 s; ends at 0 or when Frozen"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Frost.World(ctx);
            FrostMeter m;
            if (!Frost.Meters.TryGetValue(o.Target, out m) || !m.Live)
                { Frost.Meters[o.Target] = m = new FrostMeter { Target = o.Target, Owner = o.Owner, Factor = 0, LastAdd = ctx.NowMillis, Prev = ctx.NowMillis }; o.Scratch["unpredicted"] = true; }
            m.Spawned = true; m.Prev = ctx.NowMillis;
            o.Scratch["meter"] = m;
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            var m = o.Get<FrostMeter>("meter", null); if (m == null || o.Get("done", false)) return;
            if (m.EndAt >= 0 && ctx.NowMillis >= m.EndAt) { m.Live = false; AlysiaData.End(ctx, o, m.EndWhy ?? "Frozen"); return; }
            if (!m.Added) { if (ctx.NowMillis > m.Prev) { m.Factor = m.Last = o.State.Float("FrostFactor", 0); m.Added = true; m.ResetAt = m.Prev = ctx.NowMillis; } }   // a meter no script predicted: adopt the synced value once, predict its decay from here
            else Frost.Advance(ctx, m);
            o.State["PredictedFrostFactor"] = m.Factor;
            if (!m.Live && m.EndWhy == "Thawed") AlysiaData.End(ctx, o, "Thawed");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var m = o.Get<FrostMeter>("meter", null); if (m == null) return;
            m.Live = false; FrostMeter cur; if (Frost.Meters.TryGetValue(o.Target, out cur) && cur == m) Frost.Meters.Remove(o.Target);
        }
    }

    /// <summary>Frozen (shared Buffs template, Duration from the applier, ShieldAmount = the applier's shell 20): hard CC (Effects CC flags); the
    /// shell absorbs hit damage, periodic/area damage bypasses it (measured: SnowCone ticks and ColdSnapArea pulses lower Health under a full
    /// shell). Ends on Duration, shell break (-194620140) or IceBreaker. Blocks new chill while live.</summary>
    public sealed class FrozenScript : KitScript
    {
        readonly AlysiaData d;
        public FrozenScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Frozen" }; } }
        public override string Mechanism { get { return "Frozen: hard CC + 20 shell (applier ShieldAmount); blocks chill while live; ends on Duration/shell break/IceBreaker"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Frost.World(ctx); Frost.FrozenState f;
            if (!Frost.FrozenUntil.TryGetValue(o.Target, out f) || f.End <= ctx.NowMillis)
                Frost.FrozenUntil[o.Target] = new Frost.FrozenState { Start = o.SpawnMillis, End = o.SpawnMillis + (int)Math.Round(o.State.Float("Duration", 3) * 1000) };
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { Frost.FrozenUntil.Remove(o.Target); }
    }

    // ---------------------------------------------------------------- Frost Bolt (Splinter chain)
    /// <summary>Generic Projectile flight (SplinterAbility / SplinterSecondAbility chain is the Cast pipeline's AbilityNext). Hit: Damage 15
    /// (+BonusDamage 2 on a chilled target), EnergyGain 7, and Frost 0.2 only on an already chilled target (measured: unchilled hits spawn no meter).
    /// FrozenMuse (+BonusDamage, FrozenMuseBuff) unverified.</summary>
    public sealed class SplinterScript : KitScript
    {
        readonly AlysiaData d;
        public SplinterScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Splinter" }; } }
        public override string Mechanism { get { return "Projectile flight; hit: Damage 15 (+2 chilled), EnergyGain 7, Frost 0.2 only when already chilled"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool chilled = Frost.Chilled(ctx, target.Id);
            float dmg = o.Type.Single("Damage") + (chilled ? o.Type.Single("BonusDamage") : 0);
            if (o.State.Bool("IsEmpowered") && ctx.HasRite(o.Owner, d.FrozenMuse.Id)) dmg += d.FrozenMuse.Single("BonusDamage");
            AlysiaData.Damage(ctx, o, target.Id, dmg);
            if (!d.TakesDebuffs(target)) return;
            AlysiaData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (chilled) Frost.Add(ctx, o, target, o.Type.Single("Frost"));
        }
    }

    /// <summary>EX-rite Fractal Frost Bolt (FractalUpgrade, no v410 evidence): DamageList/EnergyList by split, Frost on chilled, splits into
    /// FractionCount ObjectType at +-Angle up to MaxSplits.</summary>
    public sealed class FractalSplinterScript : KitScript
    {
        readonly AlysiaData d;
        public FractalSplinterScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FractalSplinter", "FractalSplinterSecond" }; } }
        public override string Mechanism { get { return "Projectile flight; hit: DamageList/EnergyList[Splits], Frost on chilled; spawns FractionCount splits at +-Angle (unverified)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            int k = o.State.Int("Splits", 0);
            double[] dl = o.Type.FloatList("DamageList"), el = o.Type.FloatList("EnergyList");
            bool chilled = Frost.Chilled(ctx, target.Id);
            AlysiaData.Damage(ctx, o, target.Id, (float)(k < dl.Length ? dl[k] : 0) + (chilled ? o.Type.Single("BonusDamage") : 0), "unverified");
            if (!d.TakesDebuffs(target)) return;
            AlysiaData.Energy(ctx, o, (float)(k < el.Length ? el[k] : 0));
            if (chilled) Frost.Add(ctx, o, target, o.Type.Single("Frost"), "unverified");
            if (k >= o.Type.Int("MaxSplits")) return;
            var dir = V2.Norm(o.State.Vec("Direction")); float ang = o.Type.Single("Angle") * (float)Math.PI / 180f;
            foreach (var s in new[] { -1, 1 })
            {
                float ca = (float)Math.Cos(ang * s), sa = (float)Math.Sin(ang * s);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = o.Type.TypeId("ObjectType"), Position = at, Direction = new Vector2(dir.X * ca - dir.Y * sa, dir.X * sa + dir.Y * ca), Amount = k + 1, Cause = o.Id, Note = "split (unverified)" });
            }
        }
    }

    // ---------------------------------------------------------------- Ice Lance
    /// <summary>Projectile flight (ProjectileRules exception: consumed by the first champion hit despite PiercingProjectile). Hit: Damage 22
    /// (+FrostDamageBonus 6 on a chilled target), EnergyGain 8, Frost 0.375 (creates the meter). IceBreaker (measured once): on a Frozen target
    /// the Frozen is removed and the full damage lands. CryogenicLance (+BonusChill, AreaRadius) and PiercingLance unverified.</summary>
    public sealed class IceLanceScript : KitScript
    {
        readonly AlysiaData d;
        public IceLanceScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "IceLance" }; } }
        public override string Mechanism { get { return "Projectile flight (consumed by first hit); hit: Damage 22 (+6 chilled), EnergyGain 8, Frost 0.375; IceBreaker shatters Frozen"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            o.Scratch["hitTarget"] = target.Id;
            o.Scratch["hitPos"] = target.Position;
            bool chilled = Frost.Chilled(ctx, target.Id); float before = Frost.Factor(ctx, target.Id);
            if (Frost.IsFrozenAt(ctx, target.Id) && AlysiaKit.Measured.IceBreakerShatters && ctx.HasRite(o.Owner, d.IceBreaker.Id))
            {
                ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target.Id, TypeId = d.Frozen.Id, Cause = o.Id, Note = "IceBreaker" });
                Frost.FrozenUntil.Remove(target.Id);
            }
            float dmg = o.Type.Single("Damage") + (chilled ? o.Type.Single("FrostDamageBonus") : 0) + (ctx.HasRite(o.Owner, d.IceBreaker.Id) ? d.IceBreaker.Single("BonusDamage") : 0);
            AlysiaData.Damage(ctx, o, target.Id, dmg);
            if (!d.TakesDebuffs(target)) return;
            AlysiaData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (AlysiaKit.Measured.LanceFreezesFullMeter && before >= d.MaxFrost - 1e-4f)
            { Frost.Freeze(ctx, o, target, d.Frozen.Single("Duration", 3), d.FrostDebuff.Single("DebuffShield"), "Lance escalation"); return; }
            float chill = o.Type.Single("Frost") + (ctx.HasRite(o.Owner, d.CryogenicLance.Id) ? d.CryogenicLance.Single("BonusChill") : 0);
            Frost.Add(ctx, o, target, chill);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            // CryogenicLanceUpgrade: chills enemies within AreaRadius (2.0 + SpellCollisionRadius) on Hit, RangeEnd, and Wall
            // (v409 census: 49 hits + 53 range/wall ends; splash FrostFactor = IceLance.Frost 0.375; direct target already got 0.625 in OnHit).
            if (reason != KitRemoveReason.Hit && reason != KitRemoveReason.RangeEnd && reason != KitRemoveReason.Wall) return;
            if (!ctx.HasRite(o.Owner, d.CryogenicLance.Id)) return;
            var hitTarget = o.Get("hitTarget", default(EntityId));
            Vector2 at;
            if (o.Scratch.ContainsKey("hitPos")) at = o.Get("hitPos", default(Vector2));
            else if (o.Component is Projectile) at = ((Projectile)o.Component).Position;
            else
            {
                var sp = o.State.Vec("StartPosition"); var dir = V2.Norm(o.State.Vec("Direction"));
                float rng = o.State.Float("Range", o.Type.Single("Range"));
                at = sp + dir * Math.Min(rng, o.Type.Single("Speed") * o.AgeSeconds(ctx.NowMillis));
            }
            float r = d.CryogenicLance.Single("AreaRadius");
            float chill = o.Type.Single("Frost");
            foreach (var c in ctx.Characters)
            {
                if (c.Id == hitTarget || !AlysiaData.Enemy(c, o.Team) || !d.TakesDebuffs(c)) continue;
                if (V2.Dist(AlysiaData.Pos(ctx, c), at) > r + c.SpellCollisionRadius) continue;
                Frost.Add(ctx, o, c, chill, "CryogenicLance");
            }
        }
    }

    // ---------------------------------------------------------------- Flash Freeze (ColdSnap) + Snowstorm area
    /// <summary>Throw landing (Strikes, TimeUntilHit 0.8; ColdSnapArea spawn is Strikes T9). Bespoke on landing at TargetPosition within Radius
    /// (+ SpellCollisionRadius, post-move poses): enemies take Damage 18 and EnergyGain 5 each; a chilled enemy is Frozen (DebuffType2,
    /// DebuffDuration2 3, shell DebuffShield 20) and loses the meter, else it gets DebuffFrost 0.625; a Frozen enemy takes damage only.
    /// ArcticCloak: GlacialPrism (ShieldAmount 16) on allies inside, owner included.</summary>
    public sealed class ColdSnapThrowScript : KitScript
    {
        readonly AlysiaData d;
        public ColdSnapThrowScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ColdSnapThrow", "CrystalGardenBlizzardThrow" }; } }
        public override string Mechanism { get { return "Throw landing; Radius: Damage 18 + EnergyGain 5 per enemy; chilled -> Frozen 3 s / 20 shell, else Frost 0.625; ArcticCloak prism shield 16 on allies"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.State.Float("Radius", o.Type.Single("Radius"));
            bool cloak = ctx.HasRite(o.Owner, d.ArcticCloak.Id);
            foreach (var c in ctx.Characters)
            {
                if (c.IsDead || c.IsUnHitable) continue;
                var p = AlysiaData.Pos(ctx, c);
                if (V2.Dist(p, at) > r + c.SpellCollisionRadius) continue;
                if (c.Team == o.Team)
                {
                    if (cloak && d.TakesDebuffs(c)) AlysiaData.Buff(ctx, o, c.Id, d.ArcticCloak.TypeId("BuffType"), 0, "ArcticCloak");
                    continue;
                }
                bool frozen = Frost.IsFrozenAt(ctx, c.Id), chilled = Frost.Chilled(ctx, c.Id);
                AlysiaData.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                if (!d.TakesDebuffs(c)) continue;
                AlysiaData.Energy(ctx, o, o.Type.Single("EnergyGain"));
                if (frozen) continue;
                if (chilled) Frost.Freeze(ctx, o, c, o.Type.Single("DebuffDuration2"), o.Type.Single("DebuffShield"), "Freeze");
                else Frost.Add(ctx, o, c, o.Type.Single("DebuffFrost"));
            }
        }
    }

    /// <summary>AreaObject (Ticks: TickCount 5 over Duration 2.5, (k+1)*D/n with the one-frame look-ahead, LastTick removal on the 5th). Each
    /// pulse: enemies inside Radius (+ body, pre-move pose) take Damage 2 (bypasses the Frozen shell) and DebuffFactor 0.125 chill (also
    /// starts a meter). Frozen enemies take the damage only.</summary>
    public sealed class ColdSnapAreaScript : KitScript
    {
        readonly AlysiaData d;
        public ColdSnapAreaScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ColdSnapArea", "CrystalGardenBlizzardArea" }; } }
        public override string Mechanism { get { return "Area Ticks (k+1)*2.5/5 with look-ahead: enemies inside Radius take Damage 2 + chill 0.125; LastTick on the 5th"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            int n = o.Type.Int("TickCount"); float dur = o.Type.Single("Duration");
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), false);
            var at = o.State.Vec("Position"); float r = o.State.Float("Radius", o.Type.Single("Radius"));
            for (int i = 0; i < fire; i++)
                foreach (var c in ctx.Characters)
                {
                    if (!AlysiaData.Enemy(c, o.Team) || V2.Dist(c.Position, at) > r + c.SpellCollisionRadius) continue;
                    AlysiaData.Damage(ctx, o, c.Id, o.Type.Single("Damage"), "pulse");
                    Frost.Add(ctx, o, c, o.Type.Single("DebuffFactor"), "pulse");
                }
            if (o.Get("ticks", 0) >= n) AlysiaData.End(ctx, o, "LastTick");
        }
    }

    // ---------------------------------------------------------------- Glacial Prism / Ice Block SingleTarget selector
    /// <summary>SingleTarget cast objects (never networked on the wire): select the nearest alive targetable ally to the cursor within
    /// MaxRange (AllowSelfCast) and apply ApplyBuffType (GlacialPrism / IceBlock), then remove self silently.</summary>
    public sealed class SingleTargetScript : KitScript
    {
        readonly AlysiaData d;
        public SingleTargetScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "GlacialPrismSingleTarget", "IceBlockSingleTarget" }; } }
        public override string Mechanism { get { return "SingleTarget ally selector: nearest alive ally to cursor within MaxRange (AllowSelfCast) gets ApplyBuffType"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            int buffId = o.Type.TypeId("ApplyBuffType");
            if (buffId == 0) { AlysiaData.End(ctx, o, "noBuff"); return; }
            bool allowSelf = o.Type.Bool("AllowSelfCast", true);
            float maxR = o.Type.Single("MaxRange", 15f);
            Vector2 op; if (!ctx.TryPosition(o.Owner, out op)) { AlysiaData.End(ctx, o, "noOwner"); return; }
            var cursor = o.State.Has("AimPoint") ? o.State.Vec("AimPoint") : o.State.Vec("Position");
            EntityId best = default(EntityId); float bd = float.MaxValue;
            foreach (var c in ctx.Characters)
            {
                if (!AlysiaData.Ally(c, o.Team) || !d.TakesDebuffs(c)) continue;
                if (!allowSelf && c.Id == o.Owner) continue;
                if (maxR > 0 && V2.Dist(c.Position, op) > maxR + c.SpellCollisionRadius) continue;
                float dc = V2.Dist(c.Position, cursor);
                if (dc < bd) { bd = dc; best = c.Id; }
            }
            if (best.IsNone && allowSelf) best = o.Owner;
            if (!best.IsNone) AlysiaData.Buff(ctx, o, best, buffId, 0, o.Type.Name);
            AlysiaData.End(ctx, o, "applied");
        }
    }

    // ---------------------------------------------------------------- Glacial Prism / Arctic Cloak / Crystalline Lattice / Arctic Blast / Figure Skating
    /// <summary>Buff (Duration 1.4, applied by GlacialPrismSingleTarget ApplyBuffType or ColdSnap ArcticCloak). Shield on spawn: ShieldAmount of
    /// the applier (SingleTarget 24, ArcticCloak 16) + CrystallineLattice BonusHealth 14. Ends on Duration (payload 1985281927) or shell break
    /// (-194620140); either way it bursts: enemies within Radius 2.5 (ArcticBlast: Radius 3 and Damage 14) get Frost 0.375. FigureSkating:
    /// GradualHaste (HasteFactor 0.5, Duration 1.4) on the recipient.</summary>
    public sealed class GlacialPrismScript : KitScript
    {
        readonly AlysiaData d;
        public GlacialPrismScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "GlacialPrism" }; } }
        public override string Mechanism { get { return "Shield on spawn (SingleTarget 24 / ArcticCloak 16, +Lattice 14); burst on expiry or break: Frost 0.375 in Radius 2.5 (ArcticBlast 3 m + 14 dmg); FigureSkating haste"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            float amt = o.AbilityType == d.ColdSnapAbility ? d.ArcticCloak.Single("ShieldAmount") : d.Single.Single("ShieldAmount");
            if (ctx.HasRite(o.Owner, d.CrystallineLattice.Id)) amt += d.CrystallineLattice.Single("BonusHealth");
            AlysiaData.Shield(ctx, o, o.Target, amt, o.State.Float("Duration", o.Type.Single("Duration")), o.AbilityType == d.ColdSnapAbility ? "ArcticCloak" : "Prism");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted") return;
            Vector2 at; if (!ctx.TryPosition(o.Target, out at)) return;
            bool blast = ctx.HasRite(o.Owner, d.ArcticBlast.Id);
            float r = blast ? d.ArcticBlast.Single("Radius") : o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!AlysiaData.Enemy(c, o.Team) || V2.Dist(AlysiaData.Pos(ctx, c), at) > r + c.SpellCollisionRadius) continue;
                if (blast) AlysiaData.Damage(ctx, o, c.Id, d.ArcticBlast.Single("Damage"), "ArcticBlast");
                Frost.Add(ctx, o, c, o.Type.Single("Frost"), "prism burst");
            }
        }
    }

    // ---------------------------------------------------------------- Snowboard
    /// <summary>TravelBuff motion is the Movement component (MinRange 4 .. MaxRange 9, Duration 0.6, unhittable while travelling). Bespoke: on the
    /// tick after the spawn (measured) enemies within Radius 2.2 of the owner get FrostFactor 0.375 chill. KnockbackType/Range (2.5, 0.25 s),
    /// FrostNova root (Immobilize, RootDuration 1.75) and LastMinuteAdjustment recast are unverified (never recorded in v410).</summary>
    public sealed class SnowboardScript : KitScript
    {
        readonly AlysiaData d;
        public SnowboardScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Snowboard", "LastMinute" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); spawn+1: chill FrostFactor 0.375 on enemies within Radius 2.2 of the owner; FrostNova root (unverified)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("chilled", false)) return;
            if (AlysiaKit.Measured.SnowboardChillSpawnPlusOne && ctx.NowMillis <= o.SpawnMillis) return;
            o.Scratch["chilled"] = true;
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            float r = o.Type.Single("Radius");
            bool nova = ctx.HasRite(o.Owner, d.FrostNova.Id);
            foreach (var c in ctx.Characters)
            {
                if (!AlysiaData.Enemy(c, o.Team) || V2.Dist(c.Position, at) > r + c.SpellCollisionRadius) continue;
                Frost.Add(ctx, o, c, o.Type.Single("FrostFactor"), "Snowboard");
                if (nova && d.TakesDebuffs(c)) AlysiaData.Buff(ctx, o, c.Id, d.FrostNova.TypeId("RootDebuff"), d.FrostNova.Single("RootDuration"), "FrostNova (unverified)");
            }
        }
    }

    // ---------------------------------------------------------------- EX Flash Freeze: Snow Cone channel
    /// <summary>Channeling buff on the owner (Duration 1.2, TickCount 7, TickOnImpact: k*D/(n-1), first tick spawn+1). Each tick: enemies in the
    /// cone (synced Direction, Range 6.2 + body, half-angle Angle 30) take Damage 3 (bypasses the Frozen shell) and Frost 0.26; a tick that brings
    /// the meter to MaxFrost freezes instead (StunDebuffType Frozen, StunDebuffDuration 3, shell StunDebuffShield 20).</summary>
    public sealed class SnowConeScript : KitScript
    {
        readonly AlysiaData d;
        public SnowConeScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SnowConeChannel" }; } }
        public override string Mechanism { get { return "Channel ticks k*1.2/6 from spawn+1: cone (Range 6.2, half-angle 30): Damage 3 + Frost 0.26; meter >= 1 -> Frozen 3 s / 20 shell"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            int n = o.Type.Int("TickCount"); float dur = o.Type.Single("Duration");
            int fire = Ticks.Due(o, ctx, dur, n, true, AlysiaKit.Measured.ConeSkipsSpawnTick);
            if (fire == 0) return;
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            var dir = V2.Norm(o.State.Vec("Direction")); float range = o.Type.Single("Range");
            float half = o.Type.Single("Angle") * (AlysiaKit.Measured.ConeAngleIsHalf ? 1 : 0.5f);
            for (int i = 0; i < fire; i++)
                foreach (var c in ctx.Characters)
                {
                    if (!AlysiaData.Enemy(c, o.Team)) continue;
                    var v = c.Position - at; float dist = V2.Len(v);
                    if (dist > range + c.SpellCollisionRadius) continue;
                    if (dist > 1e-3f && RetailGeometryAngle(v, dir) > half) continue;
                    AlysiaData.Damage(ctx, o, c.Id, o.Type.Single("Damage"), "cone tick");
                    if (Frost.IsFrozenAt(ctx, c.Id) || !d.TakesDebuffs(c)) continue;
                    float f = o.Type.Single("Frost");
                    float cur = Frost.Factor(ctx, c.Id);
                    // measured (1 freeze): a tick on a full meter freezes; otherwise the cone adds Frost clamped to MaxFrost (synced 1, not 1.04)
                    if (cur >= d.MaxFrost - 1e-4f) Frost.Freeze(ctx, o, c, o.Type.Single("StunDebuffDuration"), o.Type.Single("StunDebuffShield"), "Cone freeze", true);
                    else Frost.Add(ctx, o, c, Math.Min(f, d.MaxFrost - cur), "cone");
                }
        }
        static float RetailGeometryAngle(Vector2 a, Vector2 b)
        {
            double c = V2.Dot(V2.Norm(a), V2.Norm(b)); c = Math.Max(-1, Math.Min(1, c)); return (float)(Math.Acos(c) * 180 / Math.PI);
        }
    }

    // ---------------------------------------------------------------- Ultimate: Avalanche
    /// <summary>BaseObject (no family): spawns AvalancheStatue (ObjectType, StatueCount 1) at Position + Direction * ForwardOffset (-2) that
    /// travels for the statue Duration 0.9; on the end tick (both removed) enemies inside the corridor from the statue start along Direction,
    /// length Range 14, half width Width/2 (+ body) take Damage 35 and Frozen (DebuffType, DebuffDuration 3, shell DebuffShield 20; meter
    /// removed). WinterIsComing (+FreezeDurationBonus) unverified.</summary>
    public sealed class AvalancheScript : KitScript
    {
        readonly AlysiaData d;
        public AvalancheScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Avalanche" }; } }
        public override string Mechanism { get { return "Ultimate: corridor (Range 14 x Width 4 from the statue start) on the statue end tick: Damage 35 + Frozen 3 s / 20 shell"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var dir = V2.Norm(o.State.Vec("Direction")); var pos = o.State.Vec("Position");
            var start = AlysiaKit.Measured.AvalancheFromStatue ? pos + dir * o.Type.Single("ForwardOffset") : pos;
            float len = o.Type.Single("Range"), half = o.Type.Single("Width") / 2;
            float freeze = o.Type.Single("DebuffDuration") + (ctx.HasRite(o.Owner, d.WinterIsComing.Id) ? d.WinterIsComing.Single("FreezeDurationBonus") : 0);
            foreach (var c in ctx.Characters)
            {
                if (!AlysiaData.Enemy(c, o.Team)) continue;
                var p = AlysiaData.Pos(ctx, c); var v = p - start;
                float along = V2.Dot(v, dir), side = Math.Abs(V2.Dot(v, V2.Right(dir)));
                float body = AlysiaKit.Measured.AvalancheAddsBody ? c.SpellCollisionRadius : 0;
                if (along < -body || along > len + body || side > half + body) continue;
                AlysiaData.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                Frost.Freeze(ctx, o, c, freeze, o.Type.Single("DebuffShield"), "Avalanche");
            }
        }
    }

    // ---------------------------------------------------------------- Arctic Wind wall (PolarBarrierProjectileAlt)
    /// <summary>Living projectile (PolarBarrierHelper fans Count 1 at Angle; IceEncompassing 3). Bespoke: while age <= CanHitDuration 0.9, the first
    /// contact with each enemy (SpellCollisionRadius 1 + body around its synced position) gives Knockback (KnockbackMaxRange 3.5, Duration 0.3)
    /// along the wall Direction and Frost 0.625. Position = StartPosition + Direction * Speed * min(age, StopAge).</summary>
    public sealed class PolarBarrierScript : KitScript
    {
        readonly AlysiaData d;
        public PolarBarrierScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PolarBarrierProjectileAlt", "PolarBarrierProjectileAltShorter", "PolarBarrierProjectile" }; } }
        public override string Mechanism { get { return "Living wall: first contact per enemy within 0.9 s: Knockback 3.5 m / 0.3 s along Direction + Frost 0.625"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            float age = o.AgeSeconds(ctx.NowMillis);
            if (age > o.Type.Single("CanHitDuration", 99)) return;
            var dir = V2.Norm(o.State.Vec("Direction"));
            float stop = o.Type.Single("StopAge", 99);
            if (ctx.NowMillis <= o.SpawnMillis) return;
            var at = AlysiaKit.Measured.WallSpeedFromRange && stop < 99 ? o.State.Vec("StartPosition") + dir * o.State.Float("Range", o.Type.Single("Range")) * Math.Min(age / stop, 1f)
                : o.State.Vec("StartPosition") + dir * o.Type.Single("Speed") * Math.Min(age, stop);
            float r = o.State.Float("SpellCollisionRadius", 1f);
            var hit = o.Get<HashSet<EntityId>>("hit", null); if (hit == null) o.Scratch["hit"] = hit = new HashSet<EntityId>();
            foreach (var c in ctx.Characters)
            {
                if (!AlysiaData.Enemy(c, o.Team) || hit.Contains(c.Id) || !d.TakesDebuffs(c)) continue;
                var p = AlysiaData.Pos(ctx, c);
                if (V2.Dist(p, at) > r + c.SpellCollisionRadius) continue;
                hit.Add(c.Id);
                if (o.Type.Single("Damage") > 0) AlysiaData.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                AlysiaData.Knock(ctx, o, new CharacterView { Id = c.Id, Team = c.Team, Position = p, SpellCollisionRadius = c.SpellCollisionRadius }, dir,
                    o.Type.TypeId("KnockbackType"), o.Type.Single("KnockbackMaxRange"), o.Type.Single("KnockbackDuration"));
                if (AlysiaKit.Measured.WallChills) Frost.Add(ctx, o, c, o.Type.Single("Frost"), "wall");
            }
        }
    }

    // ---------------------------------------------------------------- EX Glacial Prism: Ice Block
    /// <summary>Buff on an ally (IceBlockSingleTarget; Duration 2.8, Ticks 5): HealingPerTick 6 per tick ((k+1)*D/n); damage immunity (BuffResistance,
    /// Effects); on expiry enemies within Radius 2 get Frost 0.5 and Knockback (KnockbackValue 0.7 m, 0.2 s). One v410 sighting.</summary>
    public sealed class IceBlockScript : KitScript
    {
        readonly AlysiaData d;
        public IceBlockScript(AlysiaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "IceBlock" }; } }
        public override string Mechanism { get { return "Ticks heal HealingPerTick 6 x5 over 2.8 s; expiry: Frost 0.5 + small knockback in Radius 2 (one sighting)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount"); float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            for (int i = 0; i < fire; i++) AlysiaData.Heal(ctx, o, o.Target, o.Type.Single("HealingPerTick"), "IceBlock tick");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            Vector2 at; if (!ctx.TryPosition(o.Target, out at)) return;
            foreach (var c in ctx.Characters)
            {
                if (!AlysiaData.Enemy(c, o.Team) || V2.Dist(AlysiaData.Pos(ctx, c), at) > o.Type.Single("Radius") + c.SpellCollisionRadius) continue;
                Frost.Add(ctx, o, c, o.Type.Single("Frost"), "IceBlock (unverified)");
            }
        }
    }
}
