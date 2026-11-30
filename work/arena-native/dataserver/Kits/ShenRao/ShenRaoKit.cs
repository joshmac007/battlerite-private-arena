// Shen Rao kit scripts on the data-driven host. NOTE: Shen Rao's retail folder is Characters\DragonLord (champion type DragonLord,
// 2139904082 = roster ledger Shen Rao id). Only the bespoke residue lives here: projectile flight / pierce lists (Projectile component),
// throw landings (Strikes Throw), Ascension / Grand Arrival / Relocate leaps (Movement TravelBuff), knockback motion (Movement), buff
// timing and stat folds (Effects) and ability swaps / recasts (Cast pipeline, Rites) come from the family components. Every number is a
// retail constant read from Gameplay.go.bin by name; measured rules are switches in ShenRaoKit.Measured, settled by ShenRaoGate on the
// v409 recordings (gameplay identical to v410; outputs/Data host - ShenRao kit gate.json).
//
// Install: ShenRaoKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using MathCore;

namespace DataHost.Kits.ShenRao
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\DragonLord.</summary>
    public sealed class ShenRaoData
    {
        public const string Folder = @"Characters\DragonLord";
        public readonly RetailCatalog Cat;
        public readonly RetailType ShockBlast, StormBolt, StormStruckDebuff, EyewallDebuff, LightningBolt, LightningBoltSecond, AscensionTravelBuff, AscensionBuff,
            DragonRoar, DragonRoarSecond, DragonRoarMagnitude, DismissalDirectional, DismissalArea, Dominion, DominionFortify, DragonStormBuff, DragonStormBarrage,
            JetStream, SoaringThunder, SoaringThunderSecond, FlamingPearlsBuff, Retort, GrandArrival, RelocateTravelBuff, UntouchableBuff,
            FlamingPearlsProjectile, FlamingPearlsPreFire, DragonForceSystem;
        public readonly RetailType Subdue, Entertainment, Majesty, Magnitude, Eyewall, HeavenlyGrace, Untouchable, Daunt, DragonForce;
        public readonly int SubdueRite, EntertainmentRite, MajestyRite, MagnitudeRite, EyewallRite, HeavenlyGraceRite, UntouchableRite, DauntRite, DragonForceRite, RetortRite;

        public ShenRaoData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            ShockBlast = T("ShockBlast"); StormBolt = T("StormBolt"); StormStruckDebuff = T("StormStruckDebuff"); EyewallDebuff = T("EyewallDebuff");
            LightningBolt = T("LightningBolt"); LightningBoltSecond = T("LightningBoltSecond"); AscensionTravelBuff = T("AscensionTravelBuff"); AscensionBuff = T("AscensionBuff");
            DragonRoar = T("DragonRoar"); DragonRoarSecond = T("DragonRoarSecond"); DragonRoarMagnitude = T("DragonRoarMagnitude");
            DismissalDirectional = T("DismissalDirectional"); DismissalArea = T("DismissalArea"); Dominion = T("Dominion"); DominionFortify = T("DominionFortify");
            DragonStormBuff = T("DragonStormBuff"); DragonStormBarrage = T("DragonStormBarrage"); JetStream = T("JetStream");
            SoaringThunder = T("SoaringThunder"); SoaringThunderSecond = T("SoaringThunderSecond"); FlamingPearlsBuff = T("FlamingPearlsBuff"); Retort = T("Retort");
            GrandArrival = T("GrandArrival"); RelocateTravelBuff = T("RelocateTravelBuff"); UntouchableBuff = T("UntouchableBuff");
            FlamingPearlsProjectile = T("FlamingPearlsProjectile"); FlamingPearlsPreFire = T("FlamingPearlsPreFire"); DragonForceSystem = T("DragonForce");
            Subdue = T("SubdueUpgrade"); SubdueRite = Subdue.Id;
            Entertainment = T("EntertainmentUpgrade"); EntertainmentRite = Entertainment.Id;
            Majesty = T("MajestyUpgrade"); MajestyRite = Majesty.Id;
            Magnitude = T("MagnitudeUpgrade"); MagnitudeRite = Magnitude.Id;
            Eyewall = T("EyewallUpgrade"); EyewallRite = Eyewall.Id;
            HeavenlyGrace = T("HeavenlyGraceUpgrade"); HeavenlyGraceRite = HeavenlyGrace.Id;
            Untouchable = T("UntouchableUpgrade"); UntouchableRite = Untouchable.Id;
            Daunt = T("DauntUpgrade"); DauntRite = Daunt.Id;
            DragonForce = T("DragonForceUpgrade"); DragonForceRite = DragonForce.Id;
            RetortRite = T("RetortUpgrade").Id;
        }

        /// <summary>EnergyGain applies to hits on characters (champions, ArenaDummy), not to objects with Health (Freya kit finding).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public static bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }

        public void Damage(IKitContext ctx, KitObject o, CharacterView target, float amount, string note = null)
        {
            if (amount <= 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target.Id, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount, CharacterView? target = null)
        {
            if (target.HasValue && !IsCharacter(target.Value)) return;
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration, string note = null, float amount = 0)
        {
            if (typeId == 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, EntityId target, Vector2 from, int typeId, float range, float duration, Vector2 dir, string note = null)
        {
            if (typeId == 0 || range <= 0) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration,
                Position = from + d * range, Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        /// <summary>Owner -> world clock of the last pearl grant (one FlamingPearlsBuff per tick, ForceCharges 1).</summary>
        readonly Dictionary<EntityId, int> pearlGrantMs = new Dictionary<EntityId, int>();
        /// <summary>DragonForce rite: an enemy character hit by any Shen Rao ability except DragonForce.ForceExceptionType (ShockBlast) grants
        /// ForceBuffType (FlamingPearlsBuff, Duration 4.5) when the owner holds none (ForceCharges 1).</summary>
        public void GrantPearl(IKitContext ctx, KitObject o, CharacterView target)
        {
            if (!ShenRaoKit.Measured.DragonForcePearls || !ctx.HasRite(o.Owner, DragonForceRite) || target.Team == o.Team) return;
            if (!ShenRaoKit.Measured.PearlFromObjectHits && !IsCharacter(target)) return;
            if (o.Type.Id == DragonForceSystem.TypeId("ForceExceptionType")) return;
            int bt = DragonForceSystem.TypeId("ForceBuffType", FlamingPearlsBuff.Id);
            int last; if (pearlGrantMs.TryGetValue(o.Owner, out last) && last == ctx.NowMillis) return;
            int live = ctx.BuffsOn(o.Owner).Count(b => b.TypeId == bt);
            if (ShenRaoKit.PearlConsumedAt(o.Owner, ctx.NowMillis)) live = Math.Max(0, live - 1);
            if (live >= DragonForceSystem.Int("ForceCharges", 1)) return;
            pearlGrantMs[o.Owner] = ctx.NowMillis;
            Buff(ctx, o, o.Owner, bt, FlamingPearlsBuff.Single("Duration"), "DragonForce pearl");
        }
        /// <summary>Unit push from <paramref name="center"/> to <paramref name="p"/>; <paramref name="fallback"/> when they coincide.</summary>
        public static Vector2 Away(Vector2 center, Vector2 p, Vector2 fallback)
        {
            var d = p - center; return V2.Len(d) > 1e-4f ? V2.Norm(d) : (V2.Len(fallback) > 1e-4f ? V2.Norm(fallback) : new Vector2(1, 0));
        }
    }

    public static class ShenRaoKit
    {
        public static ShenRaoData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        static readonly Dictionary<EntityId, int> pearlConsumedMs = new Dictionary<EntityId, int>();
        /// <summary>True when a ShockBlast consumed the owner's pearl on this tick (a buff mirror may still list it).</summary>
        public static bool PearlConsumedAt(EntityId owner, int ms) { int m; return pearlConsumedMs.TryGetValue(owner, out m) && m == ms; }
        internal static void MarkPearlConsumed(EntityId owner, int ms) { pearlConsumedMs[owner] = ms; }

        /// <summary>Measured switches (settled by ShenRaoGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Shock Blast hit grants the owner its BuffType (FlamingPearlsBuff) for the buff's Duration.</summary>
            public static bool ShockBlastGrantsPearl = false;
            /// <summary>DragonForce: non-ShockBlast enemy hits grant FlamingPearlsBuff when none is live (see ShenRaoData.GrantPearl).</summary>
            public static bool DragonForcePearls = true;
            /// <summary>DragonForce pearls are also granted by hits on non-character objects with Health (measured: StormBolt hit on an object granted one).</summary>
            public static bool PearlFromObjectHits = true;
            /// <summary>A ShockBlast cast while the owner holds FlamingPearlsBuff consumes it (removal without payload on the ShockBlast spawn tick) and
            /// fires one hidden FlamingPearlsProjectile (not on the wire) along the ShockBlast Direction after FlamingPearlsPreFire.Duration.</summary>
            public static bool ShockBlastFiresPearl = true;
            /// <summary>Pearl hit grants FlamingPearlsProjectile.EnergyGain (measured: pearl hits raise Energy by 0).</summary>
            public static bool PearlEnergy = false;
            /// <summary>Pearl delivery: 0 = hidden FlamingPearlsProjectile after the PreFire delay; 1 = burst where the carrying ShockBlast ends.</summary>
            public static int PearlMode = 1;
            /// <summary>Pearl burst radius: 0 = FlamingPearlsBuff.PearlTriggerRadius (1.75), 1 = ShockBlast.Radius (0.65), 2 = PearlRadius (0.45).</summary>
            public static int PearlBurstRadius = 1;
            /// <summary>The ShockBlast's direct target is not hit by the pearl burst.</summary>
            public static bool PearlBurstSkipsDirect = true;
            /// <summary>Pearl hit applies FlamingPearlsBuff.DebuffType (Slow DebuffFactor / DebuffDuration).</summary>
            public static bool PearlSlow = false;
            /// <summary>Majesty: Shock Blast +BonusDamage while the owner holds Majesty.BuffCondition (DominionFortify).</summary>
            public static bool MajestyBonus = true;
            /// <summary>Dragon Roar outer ring (DragonRoarSecond / Magnitude) skips targets the inner ring of the same cast already hit.</summary>
            public static bool OuterRingSkipsInner = false;
            /// <summary>Magnitude: outer ring pulls each target to the centre (stop CenterOffset short), KnockbackType for KnockbackDuration.</summary>
            public static bool MagnitudePull = true;
            /// <summary>Lightning Bolt knockback is pushed from the landing centre (else along the throw direction Start -&gt; Target).</summary>
            public static bool BoltPushFromCentre = false;
            /// <summary>Dismissal: enemy cone radius. 0 = DismissalArea.Radius, 1 = DismissalDirectional.Radius, 2 = DismissalPoof.Radius.</summary>
            public static int DismissalRadius = 1;
            /// <summary>Dismissal knocks enemies back along the area Direction (else away from the area Position).</summary>
            public static bool DismissalPushAlongDirection = true;
            /// <summary>Dominion heals Healing / TickCount per tick (else Healing per tick).</summary>
            public static bool DominionHealSplit = true;
            /// <summary>DominionFortify is applied on the tick after the area spawns with Duration = area Duration - age.</summary>
            public static bool FortifyRemaining = true;
            /// <summary>Ascension: AscensionBuff (TravelBuff BuffType) is applied when the leap ends (removal tick).</summary>
            public static bool AscensionBuffOnLanding = true;
            /// <summary>Storm Bolt energy is granted on a hit (EnergyGain).</summary>
            public static bool StormBoltEnergy = true;
            /// <summary>Dragon Storm barrage projectiles grant no energy (ultimate).</summary>
            public static bool BarrageEnergy = false;
            /// <summary>Magnitude pull stops CenterOffset + the target SpellCollisionRadius short of the centre.</summary>
            public static bool MagnitudeStopAtRadius = true;
            /// <summary>Dismissal knockback hits give DismissalDirectional.EnergyGain.</summary>
            public static bool DismissalEnergy = true;
            /// <summary>DominionFortify Duration is floored to 0.01 s (synced 2.96 for 3 - one frame).</summary>
            public static bool FortifyQuantize = true;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(ShenRaoKit).Assembly.GetTypes())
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
            Data = new ShenRaoData(cat);
            Scripts.AddRange(new KitScript[] {
                new ShockBlastScript(Data), new StormBoltScript(Data), new LightningBoltScript(Data), new AscensionTravelScript(Data),
                new DragonRoarScript(Data), new DragonRoarOuterScript(Data), new DismissalAreaScript(Data), new DominionScript(Data),
                new DragonStormBarrageScript(Data), new FlamingPearlScript(Data), new JetStreamScript(Data), new SoaringThunderScript(Data), new RetortScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Shock Blast (M1)
    /// <summary>Flight = Projectile component (consumed by the first hit). Bespoke: Damage + EnergyGain; Majesty +BonusDamage while the owner holds
    /// DominionFortify (the Dominion swap to DominionShockBlastAbility casts the same ShockBlast).</summary>
    public sealed class ShockBlastScript : KitScript
    {
        readonly ShenRaoData d;
        public ShockBlastScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShockBlast" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage+EnergyGain; Majesty +BonusDamage under DominionFortify"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            o.Scratch["majesty"] = ShenRaoKit.Measured.MajestyBonus && ctx.HasRite(o.Owner, d.MajestyRite) && ShenRaoData.HasLiveBuff(ctx, o.Owner, d.Majesty.TypeId("BuffCondition"));
            if (!ShenRaoKit.Measured.ShockBlastFiresPearl) return;
            foreach (var b in ctx.BuffsOn(o.Owner))
            {
                if (b.TypeId != d.FlamingPearlsBuff.Id) continue;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = b.TypeId, Subject = b.Id, Cause = o.Id, Note = "pearl fired" });
                ShenRaoKit.MarkPearlConsumed(o.Owner, ctx.NowMillis);
                o.Scratch["pearl"] = true;
                if (ShenRaoKit.Measured.PearlMode == 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = o.Owner, TypeId = d.FlamingPearlsProjectile.Id, Position = o.State.Vec("StartPosition"),
                    Direction = V2.Norm(o.State.Vec("Direction")), Duration = d.FlamingPearlsPreFire.Single("Duration"), Cause = o.Id, AbilityType = o.AbilityType,
                    Note = "pearl (hidden projectile, fires after FlamingPearlsPreFire.Duration)" });
                break;
            }
        }
        /// <summary>PearlMode 1: the pearl rides the ShockBlast and bursts where it ends (hit point, wall, or range end), dealing
        /// FlamingPearlsBuff.Damage to enemies within the burst radius (the directly hit target excluded when PearlBurstSkipsDirect).</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (ShenRaoKit.Measured.PearlMode != 1 || !o.Get("pearl", false)) return;
            var start = o.State.Vec("StartPosition"); var dir = V2.Norm(o.State.Vec("Direction"));
            float range = o.State.Float("Range", o.Type.Single("Range")), speed = o.Type.Single("Speed");
            Vector2 at = o.Get("hit", false) ? o.Get("hitAt", start) : start + dir * Math.Min(range, speed * o.AgeSeconds(ctx.NowMillis));
            EntityId direct = o.Get("hitTarget", default(EntityId));
            float r;
            switch (ShenRaoKit.Measured.PearlBurstRadius)
            {
                case 1: r = o.Type.Single("Radius"); break;
                case 2: r = d.FlamingPearlsBuff.Single("PearlRadius"); break;
                default: r = d.FlamingPearlsBuff.Single("PearlTriggerRadius"); break;
            }
            foreach (var c in ctx.Characters)
            {
                if (!ShenRaoData.Enemy(c, o.Team)) continue;
                if (ShenRaoKit.Measured.PearlBurstSkipsDirect && c.Id == direct) continue;
                if (V2.Dist(c.Position, at) > r + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c, d.FlamingPearlsBuff.Single("Damage"), "pearl burst");
            }
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (o.Get("hit", false)) return; o.Scratch["hit"] = true; o.Scratch["hitAt"] = at; o.Scratch["hitTarget"] = target.Id;
            if (target.Team == o.Team) return;
            bool maj = o.Get("majesty", false);
            d.Damage(ctx, o, target, o.Type.Single("Damage") + (maj ? d.Majesty.Single("BonusDamage") : 0), maj ? "Majesty" : null);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            if (ShenRaoKit.Measured.ShockBlastGrantsPearl) d.Buff(ctx, o, o.Owner, o.Type.TypeId("BuffType"), 0, "pearl");
        }
    }

    // ---------------------------------------------------------------- Storm Bolt (M2)
    /// <summary>Flight = Projectile (consumed). Bespoke: Damage + EnergyGain + StormStruckDebuff BuffDuration (Eyewall rite: EyewallDebuff);
    /// Entertainment heals the owner Healing per hit.</summary>
    public sealed class StormBoltScript : KitScript
    {
        readonly ShenRaoData d;
        public StormBoltScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "StormBolt" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage+EnergyGain, StormStruckDebuff BuffDuration; Entertainment heal"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (o.Get("hit", false)) return; o.Scratch["hit"] = true;
            if (target.Team == o.Team) return;
            d.Damage(ctx, o, target, o.Type.Single("Damage")); d.GrantPearl(ctx, o, target);
            if (ShenRaoKit.Measured.StormBoltEnergy) d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "StormStruck");
            if (ctx.HasRite(o.Owner, d.EntertainmentRite)) d.Heal(ctx, o, o.Owner, d.Entertainment.Single("Healing"), "Entertainment");
        }
    }

    // ---------------------------------------------------------------- Lightning Bolt (Ascension recast)
    /// <summary>Throw landing = Strikes Throw (Radius at TargetPosition, TimeUntilHit 0.45). Bespoke per enemy: Damage + EnergyGain, Knockback
    /// KnockbackRange / KnockbackDuration away from the landing centre; Subdue rite: Slow DebuffFactor for DebuffDuration.</summary>
    public sealed class LightningBoltScript : KitScript
    {
        readonly ShenRaoData d;
        public LightningBoltScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "LightningBolt", "LightningBoltSecond" }; } }
        public override string Mechanism { get { return "Throw landing; per enemy Damage+EnergyGain, Knockback from the centre; Subdue Slow"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!ShenRaoData.Enemy(target, o.Team)) return;
            var t = o.Type;
            d.Damage(ctx, o, target, t.Single("Damage")); d.GrantPearl(ctx, o, target);
            d.Energy(ctx, o, t.Single("EnergyGain"), target);
            var start = o.State.Vec("StartPosition");
            var dir = ShenRaoKit.Measured.BoltPushFromCentre ? ShenRaoData.Away(at, target.Position, at - start) : (at - start);
            d.Knockback(ctx, o, target.Id, target.Position, t.TypeId("KnockbackType"), t.Single("KnockbackRange"), t.Single("KnockbackDuration"), dir);
            if (ctx.HasRite(o.Owner, d.SubdueRite)) d.Buff(ctx, o, target.Id, d.Subdue.TypeId("DebuffType"), d.Subdue.Single("DebuffDuration"), "Slow", d.Subdue.Single("DebuffFactor"));
        }
    }

    // ---------------------------------------------------------------- Ascension leap
    /// <summary>TravelBuff leap = Movement. Bespoke: the leap end applies BuffType (AscensionBuff, the airborne state that swaps in Lightning Bolt)
    /// on the owner for its Duration.</summary>
    public sealed class AscensionTravelScript : KitScript
    {
        readonly ShenRaoData d;
        public AscensionTravelScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AscensionTravelBuff", "RelocateTravelBuff" }; } }
        public override string Mechanism { get { return "TravelBuff leap (Movement); landing applies AscensionBuff (BuffType) Duration"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!ShenRaoKit.Measured.AscensionBuffOnLanding) return;
            var bt = o.Type.TypeRef("BuffType"); if (bt == null) return;
            d.Buff(ctx, o, o.Owner, bt.Id, bt.Single("Duration"), "landing");
        }
    }

    // ---------------------------------------------------------------- Dragon Roar (inner ring)
    /// <summary>Throw landing (Radius 0.9, TimeUntilHit 0.6). Bespoke per enemy: Damage + EnergyGain + DebuffType (Silence) DebuffDuration.
    /// Records the hit list for the outer ring of the same cast.</summary>
    public sealed class DragonRoarScript : KitScript
    {
        internal static readonly Dictionary<string, HashSet<EntityId>> InnerHits = new Dictionary<string, HashSet<EntityId>>();
        internal static string Key(KitObject o) { return o.Owner + "@" + o.SpawnMillis; }
        readonly ShenRaoData d;
        public DragonRoarScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DragonRoar" }; } }
        public override string Mechanism { get { return "Throw landing; per enemy Damage+EnergyGain, DebuffType (Silence) DebuffDuration"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!ShenRaoData.Enemy(target, o.Team)) return;
            HashSet<EntityId> s; if (!InnerHits.TryGetValue(Key(o), out s)) InnerHits[Key(o)] = s = new HashSet<EntityId>(); s.Add(target.Id);
            d.Damage(ctx, o, target, o.Type.Single("Damage")); d.GrantPearl(ctx, o, target);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "inner");
        }
    }

    /// <summary>Dragon Roar outer ring: DragonRoarSecond (or DragonRoarMagnitude with the Magnitude rite), throw landing at TimeUntilHit 1.0.
    /// Bespoke per enemy: Damage + EnergyGain + DebuffType (Immobilize) DebuffDuration; Magnitude pulls the target to the centre.</summary>
    public sealed class DragonRoarOuterScript : KitScript
    {
        readonly ShenRaoData d;
        public DragonRoarOuterScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DragonRoarSecond", "DragonRoarMagnitude" }; } }
        public override string Mechanism { get { return "Throw landing; per enemy Damage+EnergyGain, DebuffType (Immobilize); Magnitude pull to the centre"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!ShenRaoData.Enemy(target, o.Team)) return;
            if (ShenRaoKit.Measured.OuterRingSkipsInner)
            {
                HashSet<EntityId> s;
                if (DragonRoarScript.InnerHits.TryGetValue(DragonRoarScript.Key(o), out s) && s.Contains(target.Id)) return;
            }
            d.Damage(ctx, o, target, o.Type.Single("Damage")); d.GrantPearl(ctx, o, target);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "outer");
            if (ShenRaoKit.Measured.MagnitudePull && o.Type.Name == "DragonRoarMagnitude")
            {
                var m = d.Magnitude; float off = m.Single("CenterOffset");
                var to = at - target.Position; float dist = V2.Len(to);
                if (ShenRaoKit.Measured.MagnitudeStopAtRadius) off += target.SpellCollisionRadius;
                if (dist > off) d.Knockback(ctx, o, target.Id, target.Position, m.TypeId("KnockbackType"), dist - off, m.Single("KnockbackDuration"), to, "Magnitude pull");
            }
        }
    }

    // ---------------------------------------------------------------- Dismissal
    /// <summary>DismissalDirectional (DirectionalShield, host) ends into DismissalArea at Position/Direction. Bespoke on the area spawn: owner self
    /// knockback SelfKnockbackType (SelfKnockbackRange / Duration) backwards; enemies in the cone (Radius, Angle) are knocked back
    /// DismissalDirectional.KnockbackRange / KnockbackDuration and give EnergyGain.</summary>
    public sealed class DismissalAreaScript : KitScript
    {
        readonly ShenRaoData d;
        public DismissalAreaScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DismissalArea" }; } }
        public override string Mechanism { get { return "area spawn: self knockback backwards; enemies in the cone knocked back KnockbackRange + EnergyGain"; } }
        float Radius()
        {
            switch (ShenRaoKit.Measured.DismissalRadius)
            {
                case 0: return d.DismissalArea.Single("Radius");
                case 2: return d.DismissalArea.TypeRef("ObjectType") != null ? d.DismissalArea.TypeRef("ObjectType").Single("Radius") : 3.2f;
                default: return d.DismissalDirectional.Single("Radius");
            }
        }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var t = o.Type; var pos = o.State.Vec("Position"); var dir = V2.Norm(o.State.Vec("Direction"));
            if (V2.Len(dir) < 0.5f) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = o.Owner, TypeId = t.TypeId("SelfKnockbackType"), Duration = t.Single("SelfKnockbackDuration"),
                Direction = dir * -1f, Amount = t.Single("SelfKnockbackRange"), Cause = o.Id, AbilityType = o.AbilityType, Note = "self" });
            var dd = d.DismissalDirectional; float r = Radius(), ang = t.Single("Angle", 80);
            foreach (var c in ctx.Characters)
            {
                if (!ShenRaoData.Enemy(c, o.Team)) continue;
                if (!RetailGeometryCone(pos, r, dir, ang, c.Position, c.SpellCollisionRadius)) continue;
                var push = ShenRaoKit.Measured.DismissalPushAlongDirection ? dir : ShenRaoData.Away(pos, c.Position, dir);
                d.Knockback(ctx, o, c.Id, c.Position, dd.TypeId("KnockbackType"), dd.Single("KnockbackRange"), dd.Single("KnockbackDuration"), push, "Dismissal");
                if (ShenRaoKit.Measured.DismissalEnergy) d.Energy(ctx, o, dd.Single("EnergyGain"), c);
            }
        }
        static bool RetailGeometryCone(Vector2 pos, float radius, Vector2 dir, float angleDeg, Vector2 c, float cr)
        {
            var v = c - pos; float dist = V2.Len(v);
            if (dist > radius + cr) return false;
            if (dist < 1e-4f) return true;
            float cos = V2.Dot(v, dir) / dist; float a = (float)(Math.Acos(Math.Max(-1, Math.Min(1, cos))) * 180 / Math.PI);
            float slack = dist > 0 ? (float)(Math.Asin(Math.Min(1, cr / dist)) * 180 / Math.PI) : 0;
            return a <= angleDeg * 0.5f + slack;
        }
    }

    // ---------------------------------------------------------------- Dominion (EX)
    /// <summary>Ticks area (Duration 3, TickCount 4, TickOnImpact) at the synced Position, Radius 2.7. Bespoke: each tick heals allies inside
    /// (Healing / TickCount); allies inside get BuffType DominionFortify (Duration = remaining area time) on the tick after the spawn.</summary>
    public sealed class DominionScript : KitScript
    {
        readonly ShenRaoData d;
        public DominionScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Dominion" }; } }
        public override string Mechanism { get { return "Ticks heal allies in Radius (Healing/TickCount); DominionFortify on allies inside (remaining Duration)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            var t = o.Type; var pos = o.State.Vec("Position"); float r = o.State.Float("Radius", t.Single("Radius"));
            float dur = t.Single("Duration"); int n = t.Int("TickCount", 4);
            int due = KitTicks.Due(o, ctx, dur, n, t.Bool("TickOnImpact"), false);
            float per = ShenRaoKit.Measured.DominionHealSplit ? t.Single("Healing") / n : t.Single("Healing");
            for (int k = 0; k < due; k++)
                foreach (var c in ctx.Characters)
                    if (ShenRaoData.Ally(c, o.Team) && V2.Dist(c.Position, pos) <= r + c.SpellCollisionRadius && d.IsCharacter(c)) d.Heal(ctx, o, c.Id, per, "Dominion");
            bool fortifyNow = ShenRaoKit.Measured.FortifyRemaining ? ctx.NowMillis > o.SpawnMillis && !o.Get("fortified", false) : !o.Get("fortified", false);
            if (fortifyNow)
            {
                o.Scratch["fortified"] = true;
                float rem = ShenRaoKit.Measured.FortifyRemaining ? dur - o.AgeSeconds(ctx.NowMillis) : dur;
                if (ShenRaoKit.Measured.FortifyQuantize) rem = (float)Math.Floor(rem * 100 + 1e-3) / 100f;
                foreach (var c in ctx.Characters)
                    if (ShenRaoData.Ally(c, o.Team) && V2.Dist(c.Position, pos) <= r + c.SpellCollisionRadius && d.IsCharacter(c)) d.Buff(ctx, o, c.Id, t.TypeId("BuffType"), rem, "Fortify");
            }
        }
    }

    // ---------------------------------------------------------------- Dragon Storm barrage (ultimate)
    /// <summary>Piercing flight = Projectile. Bespoke per pierced enemy: Damage + Slow (DebuffType) DebuffFactor / DebuffDuration; no energy.</summary>
    public sealed class DragonStormBarrageScript : KitScript
    {
        readonly ShenRaoData d;
        public DragonStormBarrageScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DragonStormBarrage" }; } }
        public override string Mechanism { get { return "piercing Projectile; per enemy Damage + Slow DebuffFactor/DebuffDuration"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!ShenRaoData.Enemy(target, o.Team)) return;
            HashSet<EntityId> s = o.Get<HashSet<EntityId>>("pierced", null); if (s == null) o.Scratch["pierced"] = s = new HashSet<EntityId>();
            if (!s.Add(target.Id)) return;
            var t = o.Type;
            d.Damage(ctx, o, target, t.Single("Damage")); d.GrantPearl(ctx, o, target);
            if (ShenRaoKit.Measured.BarrageEnergy) d.Energy(ctx, o, t.Single("EnergyGain"), target);
            d.Buff(ctx, o, target.Id, t.TypeId("DebuffType"), t.Single("DebuffDuration"), "Slow", t.Single("DebuffFactor"));
        }
    }

    // ---------------------------------------------------------------- Jet Stream (EX space; not seen in the v409 recordings)
    /// <summary>Piercing flight = Projectile; per enemy Knockback KnockbackRange / KnockbackDuration along the flight; on spawn the owner is pushed
    /// back SelfKnockbackRange / SelfKnockbackDuration (SelfKnockbackType).</summary>
    public sealed class JetStreamScript : KitScript
    {
        readonly ShenRaoData d;
        public JetStreamScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "JetStream" }; } }
        public override string Mechanism { get { return "piercing Projectile; per enemy Knockback along the flight; owner self knockback backwards on spawn"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var t = o.Type; var dir = V2.Norm(o.State.Vec("Direction")); if (V2.Len(dir) < 0.5f) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = o.Owner, TypeId = t.TypeId("SelfKnockbackType"), Duration = t.Single("SelfKnockbackDuration"),
                Direction = dir * -1f, Amount = t.Single("SelfKnockbackRange"), Cause = o.Id, AbilityType = o.AbilityType, Note = "self" });
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!ShenRaoData.Enemy(target, o.Team)) return;
            var t = o.Type;
            d.Damage(ctx, o, target, t.Single("Damage"));
            d.Knockback(ctx, o, target.Id, target.Position, t.TypeId("KnockbackType"), t.Single("KnockbackRange"), t.Single("KnockbackDuration"), o.State.Vec("Direction"));
        }
    }

    // ---------------------------------------------------------------- Soaring Thunder (EX Dragon Roar; not seen in the v409 recordings)
    /// <summary>Throw landings: SoaringThunder (Damage) then SoaringThunderSecond (Damage + DebuffType Stun DebuffDuration).</summary>
    public sealed class SoaringThunderScript : KitScript
    {
        readonly ShenRaoData d;
        public SoaringThunderScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SoaringThunder", "SoaringThunderSecond" }; } }
        public override string Mechanism { get { return "Throw landings; Damage (+ DebuffType Stun on the second)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!ShenRaoData.Enemy(target, o.Team)) return;
            d.Damage(ctx, o, target, o.Type.Single("Damage")); d.GrantPearl(ctx, o, target);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "Stun");
        }
    }

    // ---------------------------------------------------------------- Retort (Dismissal rite; not seen)
    public sealed class RetortScript : KitScript
    {
        readonly ShenRaoData d;
        public RetortScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Retort" }; } }
        public override string Mechanism { get { return "piercing Projectile; per enemy Damage + Slow DebuffFactor/DebuffDuration"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!ShenRaoData.Enemy(target, o.Team)) return;
            HashSet<EntityId> s = o.Get<HashSet<EntityId>>("pierced", null); if (s == null) o.Scratch["pierced"] = s = new HashSet<EntityId>();
            if (!s.Add(target.Id)) return;
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "Slow", o.Type.Single("DebuffFactor"));
        }
    }
    // ---------------------------------------------------------------- DragonForce pearl (hidden projectile)
    /// <summary>FlamingPearlsProjectile fired by a ShockBlast cast that consumed a FlamingPearlsBuff (not on the wire; the host runs it as a
    /// Projectile with the type's Speed / Range). Bespoke: first enemy hit takes FlamingPearlsBuff.Damage (measured: no energy, no slow).</summary>
    public sealed class FlamingPearlScript : KitScript
    {
        readonly ShenRaoData d;
        public FlamingPearlScript(ShenRaoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FlamingPearlsProjectile" }; } }
        public override string Mechanism { get { return "hidden Projectile (fired by ShockBlast with a pearl); hit Damage (FlamingPearlsBuff.Damage)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (o.Get("hit", false)) return; o.Scratch["hit"] = true;
            if (target.Team == o.Team) return;
            d.Damage(ctx, o, target, d.FlamingPearlsBuff.Single("Damage"), "pearl");
            if (ShenRaoKit.Measured.PearlEnergy) d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            if (ShenRaoKit.Measured.PearlSlow) d.Buff(ctx, o, target.Id, d.FlamingPearlsBuff.TypeId("DebuffType"), d.FlamingPearlsBuff.Single("DebuffDuration"), "Slow", d.FlamingPearlsBuff.Single("DebuffFactor"));
        }
    }
}