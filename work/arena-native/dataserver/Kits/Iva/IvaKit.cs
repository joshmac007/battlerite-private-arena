// Iva kit scripts on the data-driven host. NOTE: Iva's retail folder is Characters\Engineer (champion type Engineer, 842211418 = roster
// ledger Iva id). Only the bespoke residue lives here: flights, pierce lists and bounce holds (Projectile component), the Jet Pack leap
// (Movement TravelBuff), knockback motion (Movement Knockback), buff timing / stat folds (Effects), the Tractor Beam pull motion
// (TractorBuff, Movement) and ammo / recast / ability swaps (Cast pipeline: BoomstickRecharge, UTurnRecastBuff) come from the family
// components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are switches in IvaKit.Measured,
// settled by IvaGate on the v409 recordings (gameplay identical to v410; outputs/Data host - Iva kit gate.json).
//
// Install: IvaKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Iva
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Engineer.</summary>
    public sealed class IvaData
    {
        public const string Folder = @"Characters\Engineer";
        public readonly RetailCatalog Cat;
        public readonly RetailType Boomstick, RocketLauncher, FlameThrowerChannel, OilDebuff, BurningOilDebuff, JetPack, MachineGunChannel, MachineGunProjectile,
            OilBlaster, OilBlasterMachineGun, OilBlasterBuff, TazerProjectile, ConductorTazerProjectile, ConductorTazerProjectileSecond, TazerSpellBlock, TazerDebuff,
            ConcussionShot, TractorBeam, TractorBeamMoving, TractorBuff, Zap, UTurnRecastBuff;
        public readonly RetailType Gunge, UTurn, RocketBoosters, HeavyRocket, Boom, Stockpile, BlastShield, Hyperspeed, DurableShield, Conductor, IgnitingSpark,
            EMP, TractorPulse, AllSystems, FlipTheSwitch, OilBlind, OilBlasterRite;
        public readonly int JetPackAbility, JetPackUTurnAbility, BoomstickAbility, RocketAbility, FlameThrowerAbility, TazerAbility, ConductorTazerAbility, ZapAbility, TractorAbility, MachineGunAbility;

        public IvaData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Boomstick = T("BoomstickProjectile"); RocketLauncher = T("RocketLauncher"); FlameThrowerChannel = T("FlameThrowerChannel"); OilDebuff = T("OilDebuff");
            BurningOilDebuff = T("BurningOilDebuff"); JetPack = T("JetPack"); MachineGunChannel = T("MachineGunChannel"); MachineGunProjectile = T("MachineGunProjectile");
            OilBlaster = T("OilBlaster"); OilBlasterMachineGun = T("OilBlasterMachineGun"); OilBlasterBuff = T("OilBlasterBuff");
            TazerProjectile = T("TazerProjectile"); ConductorTazerProjectile = T("ConductorTazerProjectile"); ConductorTazerProjectileSecond = T("ConductorTazerProjectileSecond");
            TazerSpellBlock = T("TazerSpellBlock"); TazerDebuff = T("TazerDebuff"); ConcussionShot = T("ConcussionShot");
            TractorBeam = T("TractorBeam"); TractorBeamMoving = T("TractorBeamMoving"); TractorBuff = T("TractorBuff"); Zap = T("Zap"); UTurnRecastBuff = T("UTurnRecastBuff");
            Gunge = T("GungeUpgrade"); UTurn = T("UTurnUpgrade"); RocketBoosters = T("RocketBoostersUpgrade"); HeavyRocket = T("HeavyRocketUpgrade"); Boom = T("BoomUpgrade");
            Stockpile = T("StockpileNewUpgrade"); BlastShield = T("BlastShieldUpgradeEngi"); Hyperspeed = T("HyperspeedUpgrade"); DurableShield = T("DurableShieldNewUpgrade");
            Conductor = T("ConductorUpgrade"); IgnitingSpark = T("IgnitingSparkUpgrade"); EMP = T("EMPUpgrade"); TractorPulse = T("TractorPulseUpgrade");
            AllSystems = T("AllSystemsOperationalUpgrade"); FlipTheSwitch = T("FlipTheSwitchUpgrade"); OilBlind = T("OilBlindUpgrade"); OilBlasterRite = T("OilBlasterUpgrade");
            JetPackAbility = T("JetPackAbility").Id; JetPackUTurnAbility = T("JetPackUTurnAbility").Id; BoomstickAbility = T("BoomstickAbility").Id; RocketAbility = T("RocketLauncherAbility").Id;
            FlameThrowerAbility = T("FlameThrowerAbility").Id; TazerAbility = T("TazerAbility").Id; ConductorTazerAbility = T("ConductorTazerAbility").Id; ZapAbility = T("ZapAbility").Id;
            TractorAbility = T("TractorBeamAbility").Id; MachineGunAbility = T("MachineGunAbility").Id;
        }

        /// <summary>EnergyGain applies to hits on characters (champions, ArenaDummy), not to objects with Health (Freya kit finding).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public static KitBuffView? BuffOf(IKitContext ctx, EntityId target, int typeId) { foreach (var b in ctx.BuffsOn(target)) if (b.TypeId == typeId) return b; return null; }

        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount <= 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount, CharacterView? target = null, string note = null)
        {
            if (target.HasValue && !IsCharacter(target.Value)) return;
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id, Note = note });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration, string note = null, float amount = 0)
        {
            if (typeId == 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Remove(IKitContext ctx, KitObject o, EntityId target, KitBuffView b, string note)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = b.TypeId, Subject = b.Id, Cause = o.Id, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, int typeId, float range, float duration, Vector2 dir, string note = null)
        {
            if (typeId == 0 || range <= 0) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = typeId, Duration = duration,
                Position = target.Position + d * range, Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        /// <summary>Oil duration with the Gunge rite (+BonusDuration).</summary>
        public float OilDuration(IKitContext ctx, EntityId owner, float baseDuration) { return baseDuration + (ctx.HasRite(owner, Gunge.Id) ? Gunge.Single("BonusDuration") : 0); }
        /// <summary>Oil ignition: an oiled target (live OilDebuff from any Iva) takes BurningOilDebuff and loses the oil.</summary>
        public bool Ignite(IKitContext ctx, KitObject o, EntityId target, string note)
        {
            var oil = BuffOf(ctx, target, OilDebuff.Id);
            if (!oil.HasValue || IgnitedThisTick(ctx, target)) return false;
            Buff(ctx, o, target, BurningOilDebuff.Id, BurningOilDebuff.Single("Duration"), note);
            if (IvaKit.Measured.IgniteConsumesOil) Remove(ctx, o, target, oil.Value, "ignited (" + note + ")");
            return true;
        }
        readonly Dictionary<EntityId, int> ignited = new Dictionary<EntityId, int>();
        bool IgnitedThisTick(IKitContext ctx, EntityId target) { int t; if (ignited.TryGetValue(target, out t) && t == ctx.NowMillis) return true; ignited[target] = ctx.NowMillis; return false; }
    }

    public static class IvaKit
    {
        public static IvaData Data { get; private set; }
        /// <summary>Host hook (until IKitWorld exposes it): ability type the character is casting this tick (synced CastingAbilityType; 0 = not casting).
        /// Tazer on a casting target applies TazerSpellBlock.CastTriggeredBuff (TazerDebuff) at once.</summary>
        public static Func<IKitContext, EntityId, int> CastingAbility;
        public static int CastingOf(IKitContext ctx, EntityId id) { var f = CastingAbility; return f == null ? 0 : f(ctx, id); }
        /// <summary>Host hook: ability type the character is casting after this tick's cast update (0 = none). With CastingAbility (previous tick) it
        /// tells a cast that ended this tick (released) from one still running.</summary>
        public static Func<IKitContext, EntityId, int> CastingAbilityNow;
        public static int CastingNowOf(IKitContext ctx, EntityId id) { var f = CastingAbilityNow; return f == null ? CastingOf(ctx, id) : f(ctx, id); }
        /// <summary>The character's cast ended this tick (was casting on the previous tick, not after this tick's update).</summary>
        public static bool CastEnded(IKitContext ctx, EntityId id) { return CastingOf(ctx, id) != 0 && CastingNowOf(ctx, id) == 0; }
        /// <summary>Host hook: ability type the character released this tick (an object it owns spawned with that AbilityType; 0 = none).</summary>
        public static Func<IKitContext, EntityId, int> ReleasedAbility;
        public static int ReleasedOf(IKitContext ctx, EntityId id) { var f = ReleasedAbility; return f == null ? 0 : f(ctx, id); }
        /// <summary>The cast trigger condition (IvaKit.Measured.Trigger: 0 = casting (previous tick), 1 = cast ended this tick, 2 = ability released this tick).</summary>
        public static bool Triggered(IKitContext ctx, EntityId id, int mode)
        {
            return mode == 0 ? CastingOf(ctx, id) != 0 : mode == 1 ? CastEnded(ctx, id) : ReleasedOf(ctx, id) != 0;
        }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by IvaGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Igniting an oiled target removes the OilDebuff.</summary>
            public static bool IgniteConsumesOil = true;
            /// <summary>Rocket: the AoEDamage ring hits enemies other than the direct target within AreaRadius of the impact.</summary>
            public static bool RocketAreaOnOthers = true;
            /// <summary>Rocket explodes (AoE) at range end / wall too.</summary>
            public static bool RocketExplodesAtEnd = true;
            /// <summary>Rocket: area targets are knocked back too (away from the impact point).</summary>
            public static bool RocketAreaKnockback = true;
            /// <summary>Rocket EnergyGain once per enemy hit (direct + area) instead of once per rocket.</summary>
            public static bool RocketEnergyPerTarget = false;
            /// <summary>Flamethrower cone half-angle = Angle (else Angle / 2, measured: 123/127 vs 120/128 flame checks).</summary>
            public static bool FlameHalfAngle = false;
            /// <summary>Flamethrower ticks skip the spawn tick.</summary>
            public static bool FlameSkipSpawnTick = true;
            /// <summary>Burning Oil: Damage per tick (else Damage / TickCount).</summary>
            public static bool BurnDamagePerTick = true;
            /// <summary>Jet Pack oils enemies within Radius (+ body) of Iva's path while flying (else on landing only).</summary>
            public static bool JetOilAlongPath = true;
            /// <summary>Jet Pack oil contact adds the target's SpellCollisionRadius to Radius (measured: no; centre distance (post-move) &lt;= Radius 0.8).</summary>
            public static bool JetOilBodyRadius = false;
            /// <summary>Jet Pack oil lands this many world ticks after the post-move contact tick.</summary>
            public static int JetOilLagTicks = 0;
            /// <summary>Extra contact radius for the Jet Pack oil (m).</summary>
            public static float JetOilExtraRadius = 0f;
            /// <summary>OilBlaster rite: OilBlasterBuff is granted on the Jet Pack landing (removal tick), not at the jump.</summary>
            public static bool OilBlasterBuffOnLanding = true;
            /// <summary>Conductor Tazer applies its SlowFactor / SlowDuration slow (data constants; measured: no Slow spawn on any hit).</summary>
            public static bool TazerSlow = false;
            /// <summary>IgnitingSpark Damage is dealt when TazerDebuff lands (TazerDebuff.UpgradeIgnitingSpark; measured: 8 damage on the stun tick,
            /// 0 on Tazer hits that only spell-block), not on the Tazer hit.</summary>
            public static bool SparkDamageOnStun = true;
            /// <summary>TazerSpellBlock fires TazerDebuff when its holder is casting (holder's previous-tick CastingAbilityType, from the tick after spawn).</summary>
            public static bool SpellBlockTriggers = true;
            /// <summary>Boom BonusDamage applies to the Rocket AoEDamage too.</summary>
            public static bool BoomOnArea = true;
            /// <summary>Tractor Beam: the TractorBuff is applied from the tick after the beam spawns.</summary>
            public static bool TractorSkipSpawnTick = true;
            /// <summary>Machine Gun pierce falloff: k-th pierced target takes Damage x (1 - DamageReduction)^k.</summary>
            public static bool MachineGunFalloff = true;
            /// <summary>Tazer on a target whose cast ends this tick applies TazerDebuff at once instead of the spell block.</summary>
            public static bool TazerStunsCaster = true;
            /// <summary>Tazer hit: the target gets TazerDebuff at once when (0) it was casting on the previous tick, (1) its cast ended this tick, (2) it
            /// released an ability this tick.</summary>
            public static int HitTrigger = 1;
            /// <summary>TazerSpellBlock fires TazerDebuff when its holder (0) is casting, (1) ends a cast, (2) releases an ability (from the tick after spawn).</summary>
            public static int BlockTrigger = 2;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(IvaKit).Assembly.GetTypes())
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
            Data = new IvaData(cat);
            Scripts.AddRange(new KitScript[] {
                new BoomstickScript(Data), new RocketScript(Data), new FlameThrowerScript(Data), new BurningOilScript(Data), new JetPackScript(Data),
                new OilBlasterScript(Data), new TazerScript(Data), new TazerDebuffScript(Data), new TazerSpellBlockScript(Data), new ConcussionShotScript(Data), new TractorBeamScript(Data), new ZapScript(Data),
                new MachineGunProjectileScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Boomstick (primary)
    /// <summary>Four pellets per shot (BoomstickFireHelper fan, Count 4 / Angle 12; the helper is not on the wire). Flight = Projectile
    /// (consumed by the first hit). Bespoke: Damage + EnergyGain per pellet hit.</summary>
    public sealed class BoomstickScript : KitScript
    {
        readonly IvaData d;
        public BoomstickScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BoomstickProjectile" }; } }
        public override string Mechanism { get { return "pellet flight (Projectile); hit Damage + EnergyGain"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || o.Get("hit", false)) return; o.Scratch["hit"] = true;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
        }
    }

    // ---------------------------------------------------------------- Rocket Launcher
    /// <summary>Projectile flight. Bespoke: direct hit Damage (+Boom BonusDamage) + EnergyGain + knockback (KnockbackType/Range/Duration along
    /// the flight); AoEDamage to other enemies within AreaRadius; an oiled target is ignited (BurningOilDebuff, oil consumed); HeavyRocket rite:
    /// SlowDebuff SlowDuration on the direct target, SlowDurationMinor on area targets.</summary>
    public sealed class RocketScript : KitScript
    {
        readonly IvaData d;
        public RocketScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RocketLauncher" }; } }
        public override string Mechanism { get { return "Projectile flight; direct Damage (+Boom) + EnergyGain + knockback; AoEDamage within AreaRadius; ignites oil; HeavyRocket slows"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (o.Get("done", false)) return; o.Scratch["done"] = true;
            var dir = o.State.Vec("Direction");
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.Boom.Id) ? d.Boom.Single("BonusDamage") : 0);
            d.Damage(ctx, o, target.Id, dmg);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            d.Knockback(ctx, o, target, o.Type.TypeId("KnockbackType"), o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"), dir);
            d.Ignite(ctx, o, target.Id, "Rocket");
            if (ctx.HasRite(o.Owner, d.HeavyRocket.Id)) d.Buff(ctx, o, target.Id, d.HeavyRocket.TypeId("SlowDebuff"), d.HeavyRocket.Single("SlowDuration"), "HeavyRocket");
            Area(ctx, o, at, target.Id);
        }
        void Area(IKitContext ctx, KitObject o, Vector2 at, EntityId exclude)
        {
            if (!IvaKit.Measured.RocketAreaOnOthers) return;
            foreach (var c in ctx.Characters)
            {
                if (c.Id == exclude || !IvaData.Enemy(c, o.Team) || V2.Dist(c.Position, at) > o.Type.Single("AreaRadius") + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c.Id, o.Type.Single("AoEDamage") + (IvaKit.Measured.BoomOnArea && ctx.HasRite(o.Owner, d.Boom.Id) ? d.Boom.Single("BonusDamage") : 0), "area");
                if (IvaKit.Measured.RocketEnergyPerTarget) d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
                if (IvaKit.Measured.RocketAreaKnockback) d.Knockback(ctx, o, c, o.Type.TypeId("KnockbackType"), o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"), V2.Dist(c.Position, at) > 1e-3f ? c.Position - at : o.State.Vec("Direction"), "area");
                d.Ignite(ctx, o, c.Id, "Rocket area");
                if (ctx.HasRite(o.Owner, d.HeavyRocket.Id)) d.Buff(ctx, o, c.Id, d.HeavyRocket.TypeId("SlowDebuff"), d.HeavyRocket.Single("SlowDurationMinor"), "HeavyRocket minor");
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (o.Get("done", false) || !IvaKit.Measured.RocketExplodesAtEnd) return;
            if (reason != KitRemoveReason.RangeEnd && reason != KitRemoveReason.Wall) return;
            o.Scratch["done"] = true;
            Vector2 at = o.Scratch.ContainsKey("endPos") ? (Vector2)o.Scratch["endPos"] : o.State.Vec("StartPosition") + V2.Norm(o.State.Vec("Direction")) * o.State.Float("Range", o.Type.Single("Range"));
            Area(ctx, o, at, default(EntityId));
        }
    }

    // ---------------------------------------------------------------- Flamethrower (EX primary)
    /// <summary>Channel buff (Channeling + Ticks; energy = Cast). Bespoke: TickCount ticks over Duration (TickOnImpact): enemies inside the cone
    /// (Range, Angle) along the synced channel Direction take Damage; an oiled target is ignited (ConsumeBuff -> BuffType BurningOilDebuff).</summary>
    public sealed class FlameThrowerScript : KitScript
    {
        readonly IvaData d;
        public FlameThrowerScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FlameThrowerChannel" }; } }
        public override string Mechanism { get { return "channel ticks (TickCount over Duration, TickOnImpact): cone Range/Angle Damage; ignites oil (ConsumeBuff -> BuffType)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int fire = KitTicks.Due(o, ctx, o.State.Float("Duration", o.Type.Single("Duration")), o.Type.Int("TickCount"), o.Type.Bool("TickOnImpact"), IvaKit.Measured.FlameSkipSpawnTick);
            if (fire == 0) return;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var dir = V2.Norm(o.State.Vec("Direction"));
            float half = IvaKit.Measured.FlameHalfAngle ? o.Type.Single("Angle") : o.Type.Single("Angle") / 2;
            for (int i = 0; i < fire; i++)
                foreach (var c in ctx.Characters)
                {
                    if (!IvaData.Enemy(c, o.Team)) continue;
                    var to = c.Position - p; float dist = V2.Len(to);
                    if (dist > o.Type.Single("Range") + c.SpellCollisionRadius) continue;
                    if (dist > 1e-3f && Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(to / dist, dir)))) * 180 / Math.PI > half + Math.Atan2(c.SpellCollisionRadius, dist) * 180 / Math.PI) continue;
                    d.Damage(ctx, o, c.Id, o.Type.Single("Damage"), "tick " + KitTicks.Done(o));
                    d.Ignite(ctx, o, c.Id, "Flamethrower");
                }
        }
    }

    /// <summary>Burning Oil (Ticks buff on the ignited target, owner Iva): TickCount ticks over Duration, Damage each.</summary>
    public sealed class BurningOilScript : KitScript
    {
        readonly IvaData d;
        public BurningOilScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BurningOilDebuff" }; } }
        public override string Mechanism { get { return "Ticks buff: TickCount Damage ticks over Duration on the holder"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount"); float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            int fire = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            float per = IvaKit.Measured.BurnDamagePerTick ? o.Type.Single("Damage") : o.Type.Single("Damage") / Math.Max(1, n);
            for (int i = 0; i < fire; i++) d.Damage(ctx, o, o.Target, per, "burn " + KitTicks.Done(o));
        }
    }

    // ---------------------------------------------------------------- Jet Pack
    /// <summary>TravelBuff leap (Movement; MinRange..MaxRange). Bespoke: enemies within Radius of Iva during the flight get OilDebuff for
    /// OilDuration (+Gunge BonusDuration); RocketBoosters rite: RocketBoostersBuff (Haste RocketBoostersFactor) for RocketBoostersDuration on the
    /// landing; OilBlaster rite: OilBlasterBuff on the jump (empowers the next Boomstick into OilBlaster); UTurn: UTurnRecastBuff (Cast pipeline).</summary>
    public sealed class JetPackScript : KitScript
    {
        readonly IvaData d;
        public JetPackScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "JetPack" }; } }
        public override string Mechanism { get { return "TravelBuff leap; enemies under the flight get OilDebuff (OilDuration+Gunge); RocketBoosters haste on landing; OilBlasterBuff (rite)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (!IvaKit.Measured.OilBlasterBuffOnLanding && ctx.HasRite(o.Owner, d.OilBlasterRite.Id)) d.Buff(ctx, o, o.Owner, d.OilBlasterBuff.Id, d.OilBlasterBuff.Single("Duration"), "OilBlaster");
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (!IvaKit.Measured.JetOilAlongPath) return;
            Oil(ctx, o);
        }
        void Oil(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var done = o.Get<HashSet<EntityId>>("oiled", null); if (done == null) o.Scratch["oiled"] = done = new HashSet<EntityId>();
            // contact history: post-move contact flags per tick; the oil lands JetOilLagTicks world ticks after the contact tick (measured)
            var hist = o.Get<Dictionary<EntityId, List<bool>>>("contact", null); if (hist == null) o.Scratch["contact"] = hist = new Dictionary<EntityId, List<bool>>();
            int lag = Math.Max(0, IvaKit.Measured.JetOilLagTicks);
            foreach (var c in ctx.Characters)
            {
                if (c.Team == o.Team) continue;
                Vector2 cp; if (!ctx.TryPosition(c.Id, out cp)) cp = c.Position;
                bool touch = IvaData.Enemy(c, o.Team) && V2.Dist(cp, p) <= o.Type.Single("Radius") + (IvaKit.Measured.JetOilBodyRadius ? c.SpellCollisionRadius : 0) + IvaKit.Measured.JetOilExtraRadius;
                List<bool> h; if (!hist.TryGetValue(c.Id, out h)) hist[c.Id] = h = new List<bool>();
                h.Add(touch);
                if (done.Contains(c.Id) || !IvaData.Enemy(c, o.Team) || h.Count <= lag || !h[h.Count - 1 - lag]) continue;
                done.Add(c.Id);
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), d.OilDuration(ctx, o.Owner, o.Type.Single("OilDuration")), "Oil");
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Interrupted) return;
            if (!IvaKit.Measured.JetOilAlongPath) Oil(ctx, o);
            if (IvaKit.Measured.OilBlasterBuffOnLanding && ctx.HasRite(o.Owner, d.OilBlasterRite.Id)) d.Buff(ctx, o, o.Owner, d.OilBlasterBuff.Id, d.OilBlasterBuff.Single("Duration"), "OilBlaster");
            if (ctx.HasRite(o.Owner, d.RocketBoosters.Id)) d.Buff(ctx, o, o.Owner, d.RocketBoosters.TypeId("RocketBoostersBuff"), d.RocketBoosters.Single("RocketBoostersDuration"), "RocketBoosters", d.RocketBoosters.Single("RocketBoostersFactor"));
        }
    }

    // ---------------------------------------------------------------- Oil Blaster (OilBlaster rite: empowered Boomstick)
    /// <summary>Area melee cone (Strikes Melee: Radius, Angle; hit list = TargetsHit). Bespoke: each enemy hit gets OilDebuff for OilDuration
    /// (+Gunge); the OilBlasterBuff that empowered the cast is consumed.</summary>
    public sealed class OilBlasterScript : KitScript
    {
        readonly IvaData d;
        public OilBlasterScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "OilBlaster", "OilBlasterMachineGun" }; } }
        public override string Mechanism { get { return "area melee cone; enemy hit: OilDebuff OilDuration (+Gunge); consumes OilBlasterBuff"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.Type.Id != d.OilBlaster.Id) return;
            var b = IvaData.BuffOf(ctx, o.Owner, d.OilBlasterBuff.Id);
            if (b.HasValue) d.Remove(ctx, o, o.Owner, b.Value, "OilBlaster used");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), d.OilDuration(ctx, o.Owner, o.Type.Single("OilDuration")), "Oil");
        }
    }

    // ---------------------------------------------------------------- Tazer (TazerProjectile / Conductor)
    /// <summary>Bouncing projectile (Projectile; BounceDelay hold for the Conductor bounce). Bespoke per enemy hit: EnergyGain, Slow (Conductor:
    /// SlowFactor / SlowDuration), TazerSpellBlock for SilenceBlockBuffDuration (a target that casts during it gets TazerDebuff for
    /// SilenceBlockDuration: generic CastTriggeredEffect; a target already casting gets it at once); Conductor: the first hit bounces
    /// (ConductorTazerProjectileSecond from the target) to the nearest other enemy within BounceTargetingRange; IgnitingSpark rite: Damage +
    /// ignites oil.</summary>
    public sealed class TazerScript : KitScript
    {
        readonly IvaData d;
        public TazerScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TazerProjectile", "ConductorTazerProjectile", "ConductorTazerProjectileSecond" }; } }
        public override string Mechanism { get { return "bouncing flight; hit EnergyGain + Slow + TazerSpellBlock (casting target: TazerDebuff); Conductor bounce to the nearest enemy; IgnitingSpark damage + ignite"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            if (IvaKit.Measured.TazerSlow && o.Type.Single("SlowFactor") > 0) d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffTypeSlow") != 0 ? o.Type.TypeId("BuffTypeSlow") : d.Cat.Find("Slow").Id, o.Type.Single("SlowDuration"), "Slow", o.Type.Single("SlowFactor"));
            var sbt = o.Type.TypeRef("BuffTypeSpellBlock");
            if (sbt != null)
            {
                if (IvaKit.Measured.TazerStunsCaster && IvaKit.Triggered(ctx, target.Id, IvaKit.Measured.HitTrigger))
                    d.Buff(ctx, o, target.Id, sbt.TypeId("CastTriggeredBuff"), o.Type.Single("SilenceBlockDuration"), "TazerDebuff (target casting " + IvaKit.CastingOf(ctx, target.Id) + ")");
                else d.Buff(ctx, o, target.Id, sbt.Id, o.Type.Single("SilenceBlockBuffDuration"), "SpellBlock");
            }
            if (ctx.HasRite(o.Owner, d.IgnitingSpark.Id))
            {
                d.Ignite(ctx, o, target.Id, "IgnitingSpark");
                if (!IvaKit.Measured.SparkDamageOnStun) d.Damage(ctx, o, target.Id, d.IgnitingSpark.Single("Damage"), "IgnitingSpark");
            }
            if (o.Type.Id == d.ConductorTazerProjectile.Id && o.Type.Int("MaximumHits", 1) > 1)
            {
                CharacterView? next = null; float best = o.Type.Single("BounceTargetingRange");
                foreach (var c in ctx.Characters)
                    if (c.Id != target.Id && IvaData.Enemy(c, o.Team) && d.IsCharacter(c) && V2.Dist(c.Position, target.Position) <= best) { best = V2.Dist(c.Position, target.Position); next = c; }
                if (next.HasValue)
                {
                    var bdir = V2.Norm(next.Value.Position - target.Position);
                    var bproj = o.Type.TypeRef("ProjectileType"); var bdef = bproj != null ? ProjectileDef.For(bproj) : null;
                    var bstart = bdef != null ? target.Position + bdir * bdef.SpawnOffset.Y + V2.Right(bdir) * bdef.SpawnOffset.X : target.Position;   // retail n=15: p50 fwd=1.00 (SpawnOffset.Y=1.00)
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = next.Value.Id, TypeId = o.Type.TypeId("ProjectileType"), Position = bstart, Direction = bdir, Cause = o.Id, AbilityType = o.AbilityType, Note = "bounce" }.With("FiredFrom", target.Id));
                }
            }
        }
    }

    /// <summary>TazerDebuff (stun; from a Tazer hit on a casting target or the TazerSpellBlock cast trigger). Bespoke: IgnitingSpark rite deals
    /// IgnitingSpark Damage to the holder when it lands (TazerDebuff.UpgradeIgnitingSpark).</summary>
    public sealed class TazerDebuffScript : KitScript
    {
        readonly IvaData d;
        public TazerDebuffScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TazerDebuff" }; } }
        public override string Mechanism { get { return "stun buff; IgnitingSpark: Damage on landing"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (IvaKit.Measured.SparkDamageOnStun && ctx.HasRite(o.Owner, d.IgnitingSpark.Id)) d.Damage(ctx, o, o.Target, d.IgnitingSpark.Single("Damage"), "IgnitingSpark stun");
        }
    }

    /// <summary>TazerSpellBlock (CastTriggeredEffect, SilenceBlockBuffDuration): when the holder starts a cast while it lives, the holder gets
    /// CastTriggeredBuff (TazerDebuff) for the Tazer's SilenceBlockDuration and the block ends (Triggered). This is the generic
    /// CastTriggeredEffect rule, scripted here on Iva's type until Effects owns it.</summary>
    public sealed class TazerSpellBlockScript : KitScript
    {
        readonly IvaData d;
        public TazerSpellBlockScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TazerSpellBlock" }; } }
        public override string Mechanism { get { return "CastTriggeredEffect: holder casts -> TazerDebuff SilenceBlockDuration, block removed"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (!IvaKit.Measured.SpellBlockTriggers || o.Get("fired", false) || ctx.NowMillis <= o.SpawnMillis) return;
            if (!IvaKit.Triggered(ctx, o.Target, IvaKit.Measured.BlockTrigger)) return;
            o.Scratch["fired"] = true;
            d.Buff(ctx, o, o.Target, o.Type.TypeId("CastTriggeredBuff"), d.ConductorTazerProjectile.Single("SilenceBlockDuration"), "cast trigger (casting " + IvaKit.CastingOf(ctx, o.Target) + ")");
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = o.Id, Cause = o.Id, Note = KitRemoveReason.Triggered });
        }
    }

    /// <summary>Concussion Shot (EX Tazer): projectile; hit Damage + BuffType (Incapacitate) for IncapacitateDuration. No v409 cast seen.</summary>
    public sealed class ConcussionShotScript : KitScript
    {
        readonly IvaData d;
        public ConcussionShotScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ConcussionShot" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage + Incapacitate IncapacitateDuration (EMP / IgnitingSpark hooks not modelled)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || o.Get("hit", false)) return; o.Scratch["hit"] = true;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("IncapacitateDuration"), "Incapacitate");
        }
    }

    // ---------------------------------------------------------------- Tractor Beam
    /// <summary>Beam channel (Beam: Length, Radius; Duration). Bespoke: the first enemy along the beam gets TractorBuff (pull toward Iva at
    /// TractorFactor until StopDistance: Movement); TractorPulse rite: BuffType for BuffDuration on the pulled target at the end.</summary>
    public sealed class TractorBeamScript : KitScript
    {
        readonly IvaData d;
        public TractorBeamScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TractorBeam", "TractorBeamMoving" }; } }
        public override string Mechanism { get { return "beam channel; first enemy along Length gets TractorBuff (pull = Movement)"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var dir = V2.Norm(o.State.Vec("Direction"));
            // one TractorBuff at a time (owner's live buff on any target)
            foreach (var c in ctx.Characters) foreach (var b in ctx.BuffsOn(c.Id)) if (b.TypeId == d.TractorBuff.Id && b.Owner == o.Owner) return;
            if (o.Get("pendingAt", 0) == ctx.NowMillis) return;
            if (IvaKit.Measured.TractorSkipSpawnTick && ctx.NowMillis <= o.SpawnMillis) return;
            CharacterView? best = null; float bestT = float.MaxValue;
            foreach (var c in ctx.Characters)
            {
                if (!IvaData.Enemy(c, o.Team)) continue;
                Vector2 cp; if (!ctx.TryPosition(c.Id, out cp)) cp = c.Position;
                var to = cp - p; float t = V2.Dot(to, dir);
                if (t < 0 || t > o.Type.Single("Length") + c.SpellCollisionRadius) continue;
                float perp = V2.Len(to - dir * t);
                if (perp > o.Type.Single("Radius") + c.SpellCollisionRadius) continue;
                if (t < bestT) { bestT = t; best = c; }
            }
            if (!best.HasValue) return;
            o.Scratch["pendingAt"] = ctx.NowMillis;
            d.Buff(ctx, o, best.Value.Id, o.Type.TypeId("BuffType"), 0, "Tractor");
        }
    }

    // ---------------------------------------------------------------- Zap (shield)
    /// <summary>Zap buff on the chosen ally (cast pipeline SingleTarget picks the holder). Bespoke on spawn: Shield ShieldAmount (+DurableShield
    /// BonusHealth on self / AllyBonusHealth on an ally); Haste / Hyperspeed / BlastShield hooks are Effects / Rites.</summary>
    public sealed class ZapScript : KitScript
    {
        readonly IvaData d;
        public ZapScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Zap" }; } }
        public override string Mechanism { get { return "shield buff on the holder: ShieldAmount (+DurableShield)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            float amt = o.Type.Single("ShieldAmount");
            if (ctx.HasRite(o.Owner, d.DurableShield.Id)) amt += o.Target == o.Owner ? d.DurableShield.Single("DurableShieldBonusHealth") : d.DurableShield.Single("DurableShieldAllyBonusHealth");
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Target, Amount = amt, Duration = o.State.Float("Duration", o.Type.Single("Duration")), Cause = o.Id, AbilityType = o.AbilityType, Note = "Zap" });
        }
    }

    // ---------------------------------------------------------------- Machine Gun (ultimate)
    /// <summary>Piercing bullets spawned by MachineGunChannel (TickCount over Duration on TickCurve; the spawns come from the channel, replay seed).
    /// Bespoke per pierced enemy k: Damage x (1 - DamageReduction)^k.</summary>
    public sealed class MachineGunProjectileScript : KitScript
    {
        readonly IvaData d;
        public MachineGunProjectileScript(IvaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MachineGunProjectile" }; } }
        public override string Mechanism { get { return "piercing bullet; per target Damage x (1-DamageReduction)^k"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            int k = o.Get("hits", 0); o.Scratch["hits"] = k + 1;
            float dmg = o.Type.Single("Damage");
            if (IvaKit.Measured.MachineGunFalloff) dmg *= (float)Math.Pow(1 - o.Type.Single("DamageReduction"), k);
            d.Damage(ctx, o, target.Id, dmg, "pierce " + k);
        }
    }
}
