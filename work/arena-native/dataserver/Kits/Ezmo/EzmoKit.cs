// Ezmo kit scripts on the data-driven host. NOTE: Ezmo's retail folder is Characters\Stormcaller (champion type Stormcaller, 1377055301 =
// the ledger id). Only the bespoke residue lives here: flights (Projectile component), the Shackle / Grimoire throws (Strikes Throw; the
// Grimoire throw creates GrimoireOfChaosArea), Displace motion (Movement TravelBuff + RecastBuff), Arcane Fire ammo (ArcaneFireRecharge,
// cast pipeline), buff timing and stat folds come from the family components. Every number is a retail constant read from Gameplay.go.bin
// by name; rules settled on the replays are marked "measured" (outputs/Data host - Ezmo kit gate.json, v409 replays: Ezmo has no v410
// recording; v409 gameplay data is identical, see Data host - v409 round trip.json).
//
// Install: EzmoKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Ezmo
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Stormcaller.</summary>
    public sealed class EzmoData
    {
        public const string Folder = @"Characters\Stormcaller";
        public readonly RetailCatalog Cat;
        public readonly RetailType ArcaneFire, ArcaneFireDuplicate, TomeOfDestruction, ShackleDebuff;
        public readonly int ExhaustRite, ExhaustDebuff, ExhaustMimicDebuff, ExhaustTriggeredDebuff, ExhaustTrigger; public readonly float ExhaustDuration;
        public readonly int FaceMeltRite, FaceMeltDebuff; public readonly float FaceMeltDamage;
        public readonly int UndermineRite, UndermineDebuff; public readonly float UndermineDuration, UndermineFactor;
        public readonly int CollapseRite; public readonly float CollapseMin, CollapseMax;
        public readonly int DisruptionRite, DisruptionDebuff; public readonly float DisruptionMin, DisruptionMax;
        public readonly int KeepAwayRite; public readonly float KeepAwayFactor;
        public readonly int WarlocksGripRite; public readonly float WarlocksGripRangeBonus;
        public readonly int WreakHavocRite, WreakHavocBuff; public readonly float WreakHavocDuration;
        public readonly int WhizzRite, WhizzBuff; public readonly float WhizzDuration, WhizzFactor;
        public readonly int TomeOfRestorationRite, TomeOfRestorationBuff; public readonly float TomeOfRestorationRadius;
        public readonly int GrimoireOfDeathRite; public readonly float GrimoireOfDeathDamage;
        /// <summary>Exhaust chains (ArcaneFireScript): per (owner, target, chain buff) hit count while the chain buff lives.</summary>
        public readonly Dictionary<ExhaustKey, ExhaustChain> Exhaust = new Dictionary<ExhaustKey, ExhaustChain>();

        public EzmoData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            ArcaneFire = T("ArcaneFire"); ArcaneFireDuplicate = T("ArcaneFireDuplicate"); TomeOfDestruction = T("TomeOfDestruction"); ShackleDebuff = T("ShackleDebuff");
            var ex = T("ExhaustUpgrade"); ExhaustRite = ex.Id; ExhaustDebuff = ex.TypeId("ExhaustDebuff"); ExhaustMimicDebuff = ex.TypeId("ExhaustMimicDebuff");
            ExhaustTriggeredDebuff = ex.TypeId("ExhaustTiggeredDebuff"); ExhaustTrigger = ex.Int("ExhaustTriggerValue"); ExhaustDuration = ex.Single("ExhaustDuration");
            var fm = T("FaceMeltUpgrade"); FaceMeltRite = fm.Id; FaceMeltDamage = fm.Single("FaceMeltDamage"); FaceMeltDebuff = fm.TypeId("FaceMeltDebuff");
            var um = T("UndermineUpgrade"); UndermineRite = um.Id; UndermineDebuff = um.TypeId("UndermineDebuff"); UndermineDuration = um.Single("UndermineDuration"); UndermineFactor = um.Single("UndermineFactor");
            var co = T("CollapseUpgrade"); CollapseRite = co.Id; CollapseMin = co.Single("MinDamageBonus"); CollapseMax = co.Single("MaxDamageBonus");
            var di = T("DisruptionUpgrade"); DisruptionRite = di.Id; DisruptionDebuff = di.TypeId("DisruptionDebuff"); DisruptionMin = di.Single("MinDuration"); DisruptionMax = di.Single("MaxDuration");
            var ka = T("KeepAwayUpgrade"); KeepAwayRite = ka.Id; KeepAwayFactor = ka.Single("BonusFactor");
            var wg = T("WarlocksGripUpgrade"); WarlocksGripRite = wg.Id; WarlocksGripRangeBonus = wg.Single("WarlocksGripRangeBonus");
            var wh = T("WreakHavocUpgrade"); WreakHavocRite = wh.Id; WreakHavocBuff = wh.TypeId("WreakHavocBuff"); WreakHavocDuration = wh.Single("WreakHavocDuration");
            var wz = T("WhizzUpgrade"); WhizzRite = wz.Id; WhizzBuff = wz.TypeId("WhizzBuff"); WhizzDuration = wz.Single("WhizzDuration"); WhizzFactor = wz.Single("WhizzFactor");
            var tr = T("TomeOfRestorationUpgrade"); TomeOfRestorationRite = tr.Id; TomeOfRestorationBuff = tr.TypeId("BuffType"); TomeOfRestorationRadius = tr.Single("Radius");
            var gd = T("GrimoireOfDeathUpgrade"); GrimoireOfDeathRite = gd.Id; GrimoireOfDeathDamage = gd.Single("BonusDamage");
        }

        /// <summary>Champion or ArenaDummy (energy and debuffs land on characters, not on Living objects).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy")); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }
        public static Vector2 PoseOf(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }
        public static bool HasBuff(IKitContext ctx, EntityId target, int type, EntityId owner = default(EntityId))
        {
            if (type == 0) return false;
            foreach (var b in ctx.BuffsOn(target)) if (b.TypeId == type && (owner.IsNone || b.Owner == owner)) return true;
            return false;
        }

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
        /// <summary>Knockback to an absolute point (Position = TargetPosition; Direction/Amount = the displacement from <paramref name="from"/>).
        /// Note "ToPoint": the host uses Position as the TargetPosition instead of P0 + Direction x Amount.</summary>
        public static void KnockbackTo(IKitContext ctx, KitObject o, EntityId target, int type, Vector2 from, Vector2 to, float duration, string note = "ToPoint")
        {
            var d = new Vector2(to.X - from.X, to.Y - from.Y); float len = V2.Len(d);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Position = to,
                Direction = len > 1e-4f ? V2.Norm(d) : default(Vector2), Amount = len, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public static Vector2 ProjectilePos(KitObject o)
        {
            var p = o.Component as Projectile; if (p != null) return p.Position;
            return o.State.Vec("Position");
        }
    }

    public static class EzmoKit
    {
        public static EzmoData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by EzmoGate on the v409 replays; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>ArcaneFireDuplicate (Tome of Destruction copy, Damage 4) grants the inherited EnergyGain 4 (else none).</summary>
            public static bool DuplicateEnergy = false;
            /// <summary>Energy only for hits on characters (champions / dummies), not Living objects.</summary>
            public static bool EnergyOnCharactersOnly = true;
            /// <summary>FaceMelt bonus damage on a target holding ShackleDebuff (any owner) for Arcane Fire and Chaos Grip hits.</summary>
            public static bool FaceMeltOnShackled = true;
            /// <summary>Chaos Grip damage = lerp(MinDamage, MaxDamage, ChargeupFraction) (else by synced Range between MinRange and MaxRange).</summary>
            public static bool GripDamageByCharge = true;
            /// <summary>Chaos Grip pull destination: 0 = projectile StartPosition + Direction x TargetRange, 1 = owner's current pose + Direction x TargetRange,
            /// 2 = owner's current pose + unit(target - owner) x TargetRange, 3 = owner's current pose + current aim x TargetRange,
            /// 4 = StartPosition + current aim x TargetRange, 5-7 = cursor-point variants (AimLength), 8 = StartPosition + unit(target pre-move - StartPosition)
            /// x TargetRange (measured winner 42/54; 0: 27/54), 9 = same with the post-move target pose, 10 = toward the projectile position.</summary>
            public static float GripDestination = 8;
            /// <summary>KeepAway rite: TargetRange x (1 + BonusFactor).</summary>
            public static bool KeepAwayScalesTargetRange = true;
            /// <summary>KeepAway rite: Chaos Grip pushes the target away instead of pulling it: 0 = off (pull to the usual destination), 1 = target +
            /// flight Direction x TargetRange x (1 + BonusFactor), 2 = target + (target - Ezmo) direction x the same distance (v410 261130-053559:
            /// |TargetPosition - P0| = 4.79 = 4 x 1.2 on every grip).</summary>
            public static float KeepAwayPush = 1;
            /// <summary>Exhaust (measured): two independent counters per (Ezmo, target): ArcaneFire hits (ExhaustDebuff) and ArcaneFireDuplicate hits
            /// (ExhaustMimicDebuff). The first hit of a chain creates its buff, further hits count while that buff lives, and the
            /// ExhaustTriggerValue-th hit applies ExhaustTiggeredDebuff (GradualSlow) for ExhaustDuration (the chain buff ends the same tick).
            /// False = the first model (count = live Exhaust buffs + 1, one buff per hit).</summary>
            public static bool ExhaustChains = true;
            /// <summary>Exhaust also stacks on Living objects (RiteOfMap objects).</summary>
            public static bool ExhaustOnObjects = true;
            /// <summary>The ExhaustTriggerValue-th hit slows only characters (a RiteOfMap object keeps the chain but gets no GradualSlow).</summary>
            public static bool ExhaustSlowCharactersOnly = true;
            /// <summary>Shackle hits every enemy within Radius of TargetPosition (else only the nearest).</summary>
            public static bool ShackleHitsAll = true;
            /// <summary>Shackle lands on the removal tick's post-move poses (else pre-move).</summary>
            public static bool ShacklePostMove = true;
            /// <summary>Tome of Destruction spawn knockback: Duration = KnockbackDuration x remaining distance / KnockbackRange (else KnockbackDuration).</summary>
            public static bool TomeDurationScales = true;
            /// <summary>Tome of Destruction knockback radius also adds the target's SpellCollisionRadius.</summary>
            public static bool TomeRadiusAddsCollision = false;
            /// <summary>Grimoire of Chaos explosion knockback = KnockbackRange from the area centre (TargetPosition = centre + unit x range) (else target + unit x range).</summary>
            public static bool GrimoireKnockbackFromCentre = false;
            /// <summary>Grimoire surge debuff on the area's first tick after its spawn (else the spawn tick).</summary>
            public static bool SurgeOnFirstTick = true;
            /// <summary>Grimoire surge debuff also on enemies entering the radius later (each tick, once per enemy) (else only the first tick).</summary>
            public static bool SurgeContinuous = true;
            /// <summary>Surge (pull link) radius in metres, measured (no constant names it; 4.5: 42/50, 5: 46/50, 5.5: 44/50 recalled); 0 = ExplosionRadius 3 (31/50).</summary>
            public static float SurgeRadius = 5;
            /// <summary>Grimoire explosion damages / knocks back only enemies holding this area's surge debuff (else every enemy within ExplosionRadius).</summary>
            public static bool ExplosionOnSurgedOnly = false;
            /// <summary>Tome of Destruction knockback uses the shared input-influence rule (host plans it like any push: Direction/Amount) (else an exact point).</summary>
            public static bool TomeInputInfluence = true;
            /// <summary>TomeOfRestoration HoT goes to allies as they come within Radius of the tome (each tick, once per ally) (else at the tome's spawn).</summary>
            public static bool RestorationContinuous = true;
            /// <summary>ArcaneFireDuplicate spawn is predicted from ArcaneFire spawns while TomeOfDestruction is live.</summary>
            public static bool PredictDuplicateSpawn = true;
            /// <summary>Duplicate direction: 0 = toward the bolt's aim point (StartPosition + Direction x Range), 1 = parallel to the bolt,
            /// 2 = toward the owner's position + Direction x Range.</summary>
            public static float DuplicateAim = 3;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(EzmoKit).Assembly.GetTypes())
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
            Data = new EzmoData(cat);
            Scripts.AddRange(new KitScript[] {
                new ArcaneFireScript(Data), new ChaosGripScript(Data), new ShackleScript(Data), new DisplaceScript(Data),
                new TomeOfDestructionScript(Data), new GrimoireOfChaosAreaScript(Data), new SiphonLifeScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Arcane Fire (ArcaneFire; ArcaneFireDuplicate = Tome copy)
    /// <summary>Projectile flight. Hit (enemy): Damage + EnergyGain (+FaceMelt on a Shackled target); Exhaust stacks (GradualSlow on the
    /// ExhaustTriggerValue-th hit). While the owner holds TomeOfDestruction, an ArcaneFire spawn also fires DuplicateProjectile from the tome.</summary>
    public sealed class ArcaneFireScript : KitScript
    {
        readonly EzmoData d;
        public ArcaneFireScript(EzmoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ArcaneFire", "ArcaneFireDuplicate" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage+EnergyGain (+FaceMelt on Shackled); Exhaust stacks -> GradualSlow; Tome: DuplicateProjectile from the tome"; } }
        bool IsDuplicate(KitObject o) { return o.Type.Id == d.ArcaneFireDuplicate.Id; }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (IsDuplicate(o) || !EzmoKit.Measured.PredictDuplicateSpawn) return;
            int dupBuff = o.Type.TypeId("DuplicateBuff"), dup = o.Type.TypeId("DuplicateProjectile");
            var tome = ctx.ObjectsOn(o.Owner, dupBuff).FirstOrDefault();
            Vector2 tp; bool have = false; tp = default(Vector2);
            if (tome != null) { tp = tome.State.Vec("Position"); have = true; }
            if (!have || dup == 0) return;
            // the copy aims at the main bolt's aim point (StartPosition + Direction x Range) and starts SpawnOffset.y behind the tome
            float range = o.State.Float("Range", o.Type.Single("Range")); var bolt = V2.Norm(o.State.Vec("Direction"));
            var aim = o.State.Vec("StartPosition") + bolt * range; int mode = (int)EzmoKit.Measured.DuplicateAim;
            Vector2 me; if (mode == 2 && ctx.TryPosition(o.Owner, out me)) aim = me + bolt * range;
            KitObject champ;
            if (mode == 3 && ctx.TryObject(o.Owner, out champ) && champ.State.Float("AimLength", 0) > 0 && ctx.TryPosition(o.Owner, out me))
            {
                // the cursor point: owner pose + AimDirection x AimLength (synced Aiming state; host exposes the champion through IKitWorld.TryObject)
                var ad = champ.State.Vec("AimDirection"); if (V2.Len(ad) < 0.1f) ad = bolt;
                aim = me + V2.Norm(ad) * champ.State.Float("AimLength", 0);
            }
            var dir = mode == 1 ? bolt : V2.Norm(aim - tp); RetailType dt = d.Cat.Get(dup); var off = default(Vector2); if (dt != null) { var so = dt.Vector2("SpawnOffset"); off = V2.Make(so.X, so.Y); }
            var start = tp + dir * off.Y + V2.Right(dir) * off.X;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = dup, Position = start, Direction = dir, Cause = o.Id, AbilityType = o.AbilityType, Note = "TomeDuplicate" });
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ch = d.IsCharacter(target);
            float dmg = o.Type.Single("Damage");
            if (EzmoKit.Measured.FaceMeltOnShackled && ctx.HasRite(o.Owner, d.FaceMeltRite) && EzmoData.HasBuff(ctx, target.Id, d.FaceMeltDebuff)) dmg += d.FaceMeltDamage;
            EzmoData.Damage(ctx, o, target.Id, dmg);
            if ((ch || !EzmoKit.Measured.EnergyOnCharactersOnly) && (!IsDuplicate(o) || EzmoKit.Measured.DuplicateEnergy)) EzmoData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (!(ch || EzmoKit.Measured.ExhaustOnObjects) || !ctx.HasRite(o.Owner, d.ExhaustRite)) return;
            int chainBuff = IsDuplicate(o) ? d.ExhaustMimicDebuff : d.ExhaustDebuff;
            if (!EzmoKit.Measured.ExhaustChains)
            {
                int live = ctx.BuffsOn(target.Id).Count(b => b.Owner == o.Owner && (b.TypeId == d.ExhaustDebuff || b.TypeId == d.ExhaustMimicDebuff));
                if (live + 1 >= d.ExhaustTrigger) EzmoData.Buff(ctx, o, target.Id, d.ExhaustTriggeredDebuff, d.ExhaustDuration, 0, "Exhaust");
                else EzmoData.Buff(ctx, o, target.Id, chainBuff, 0, 0, "ExhaustStack");
                return;
            }
            // chain state per (owner, target, chain buff type); the chain lives as long as its buff (created by the host at StartMillis)
            var key = new ExhaustKey { Owner = o.Owner, Target = target.Id, Type = chainBuff };
            ExhaustChain c; bool have = d.Exhaust.TryGetValue(key, out c);
            bool liveBuff = false;
            foreach (var b in ctx.BuffsOn(target.Id))
                if (b.TypeId == chainBuff && b.Owner == o.Owner)
                {
                    liveBuff = true;
                    // a live chain buff this script did not start (or a newer one): count from 1
                    if (!have || (b.CreateMillis != c.StartMillis && c.StartMillis != ctx.NowMillis)) { c = new ExhaustChain { StartMillis = b.CreateMillis, Count = 1 }; have = true; }
                }
            bool pendingThisTick = have && c.StartMillis == ctx.NowMillis;
            if (!liveBuff && !pendingThisTick)
            {
                c = new ExhaustChain { StartMillis = ctx.NowMillis, Count = 0 };
                if (d.ExhaustTrigger > 1) EzmoData.Buff(ctx, o, target.Id, chainBuff, 0, 0, "ExhaustStack");
            }
            c.Count++;
            if (c.Count >= d.ExhaustTrigger) { if (ch || !EzmoKit.Measured.ExhaustSlowCharactersOnly) EzmoData.Buff(ctx, o, target.Id, d.ExhaustTriggeredDebuff, d.ExhaustDuration, 0, "Exhaust"); d.Exhaust.Remove(key); }
            else d.Exhaust[key] = c;
        }
    }
    public struct ExhaustKey { public EntityId Owner, Target; public int Type; }
    public sealed class ExhaustChain { public int StartMillis, Count; }

    // ---------------------------------------------------------------- Chaos Grip
    /// <summary>Charged projectile. Hit (enemy): Damage lerp(MinDamage, MaxDamage, ChargeupFraction) (+Collapse lerp(Min, Max)DamageBonus, +FaceMelt),
    /// EnergyGain; Knockback (type 39, KnockbackDuration) to the point TargetRange in front of Ezmo along the throw Direction; Disruption:
    /// DisruptionDebuff (Silence) for lerp(MinDuration, MaxDuration, ChargeupFraction).</summary>
    public sealed class ChaosGripScript : KitScript
    {
        readonly EzmoData d;
        public ChaosGripScript(EzmoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ChaosGrip" }; } }
        public override string Mechanism { get { return "Projectile; hit Damage lerp(Min,Max,charge) (+Collapse, FaceMelt) + EnergyGain; pull to Start + Direction x TargetRange (0.5 s); Disruption Silence lerp(0.3,0.6)"; } }
        public static float Charge(KitObject o)
        {
            if (EzmoKit.Measured.GripDamageByCharge) return Math.Max(0, Math.Min(1, o.State.Float("ChargeupFraction", 0)));
            float min = o.Type.Single("MinRange"), max = o.Type.Single("MaxRange"), r = o.State.Float("Range", min);
            return max > min ? Math.Max(0, Math.Min(1, (r - min) / (max - min))) : 0;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ch = d.IsCharacter(target); float k = Charge(o);
            float dmg = o.Type.Single("MinDamage") + (o.Type.Single("MaxDamage") - o.Type.Single("MinDamage")) * k;
            if (ctx.HasRite(o.Owner, d.CollapseRite)) dmg += d.CollapseMin + (d.CollapseMax - d.CollapseMin) * k;
            if (EzmoKit.Measured.FaceMeltOnShackled && ctx.HasRite(o.Owner, d.FaceMeltRite) && EzmoData.HasBuff(ctx, target.Id, d.FaceMeltDebuff)) dmg += d.FaceMeltDamage;
            EzmoData.Damage(ctx, o, target.Id, dmg);
            if (ch || !EzmoKit.Measured.EnergyOnCharactersOnly) EzmoData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (!ch) return;
            float tr = o.Type.Single("TargetRange") * (EzmoKit.Measured.KeepAwayScalesTargetRange && ctx.HasRite(o.Owner, d.KeepAwayRite) ? 1 + d.KeepAwayFactor : 1);
            var dir = V2.Norm(o.State.Vec("Direction")); Vector2 owner; if (!ctx.TryPosition(o.Owner, out owner)) owner = o.State.Vec("StartPosition");
            Vector2 dest; int mode = (int)EzmoKit.Measured.GripDestination;
            var aim = ctx.AimOf(o.Owner); var ad = aim.HasValue && V2.Len(aim.Value) > 0.1f ? V2.Norm(aim.Value) : dir;
            KitObject champ; float aimLen = ctx.TryObject(o.Owner, out champ) && champ.Type != null ? champ.State.Float("AimLength", 0) : 0;
            var cad = champ != null && V2.Len(champ.State.Vec("AimDirection")) > 0.1f ? V2.Norm(champ.State.Vec("AimDirection")) : ad;
            if (mode == 8) dest = o.State.Vec("StartPosition") + V2.Norm(target.Position - o.State.Vec("StartPosition")) * tr;
            else if (mode == 9) dest = o.State.Vec("StartPosition") + V2.Norm(EzmoData.PoseOf(ctx, target) - o.State.Vec("StartPosition")) * tr;
            else if (mode == 10) dest = o.State.Vec("StartPosition") + V2.Norm(at - o.State.Vec("StartPosition")) * tr;
            else if (mode == 5 && aimLen > 0) dest = owner + cad * aimLen;
            else if (mode == 6 && aimLen > 0) dest = owner + cad * Math.Min(aimLen, tr);
            else if (mode == 7 && aimLen > 0) dest = o.State.Vec("StartPosition") + dir * Math.Min(aimLen, tr);
            else if (mode == 3) dest = owner + ad * tr;
            else if (mode == 4) dest = o.State.Vec("StartPosition") + ad * tr;
            else if (mode == 1) dest = owner + dir * tr;
            else if (mode == 2) dest = owner + V2.Norm(target.Position - owner) * tr;
            else dest = o.State.Vec("StartPosition") + dir * tr;
            int kp = (int)EzmoKit.Measured.KeepAwayPush;
            if (kp > 0 && ctx.HasRite(o.Owner, d.KeepAwayRite))
            {
                var away = kp == 1 ? dir : V2.Len(target.Position - owner) > 1e-4f ? V2.Norm(target.Position - owner) : dir;
                dest = target.Position + away * tr;
            }
            EzmoData.KnockbackTo(ctx, o, target.Id, o.Type.TypeId("KnockbackType"), target.Position, dest, o.Type.Single("KnockbackDuration"));
            if (ctx.HasRite(o.Owner, d.DisruptionRite))
                EzmoData.Buff(ctx, o, target.Id, d.DisruptionDebuff, d.DisruptionMin + (d.DisruptionMax - d.DisruptionMin) * k, 0, "Disruption");
        }
    }

    // ---------------------------------------------------------------- Shackle (Throw)
    /// <summary>Throw (TimeUntilHit 0.3). Landing on the removal tick: enemy within Radius (+SpellCollisionRadius) of TargetPosition takes Damage,
    /// owner EnergyGain, BuffType (ShackleDebuff, Immobilize) for Duration; Undermine: UndermineDebuff (Weaken UndermineFactor) for UndermineDuration.</summary>
    public sealed class ShackleScript : KitScript
    {
        readonly EzmoData d;
        public ShackleScript(EzmoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Shackle" }; } }
        public override string Mechanism { get { return "Throw landing (removal tick): enemy in Radius of TargetPosition: Damage + EnergyGain + ShackleDebuff Duration; Undermine Weaken"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Removed || reason == KitRemoveReason.Interrupted) return;
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            var hits = new List<CharacterView>(); CharacterView best = default(CharacterView); float bd = float.MaxValue;
            foreach (var c in ctx.Characters)
            {
                if (!EzmoData.Enemy(c, o.Team)) continue;
                var p = EzmoKit.Measured.ShacklePostMove ? EzmoData.PoseOf(ctx, c) : c.Position; float dist = V2.Dist(p, at);
                if (dist > r + c.SpellCollisionRadius) continue;
                hits.Add(c); if (dist < bd) { bd = dist; best = c; }
            }
            if (hits.Count == 0) return;
            if (!EzmoKit.Measured.ShackleHitsAll) { hits.Clear(); hits.Add(best); }
            foreach (var c in hits)
            {
                bool ch = d.IsCharacter(c);
                EzmoData.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                if (ch || !EzmoKit.Measured.EnergyOnCharactersOnly) EzmoData.Energy(ctx, o, o.Type.Single("EnergyGain"));
                if (!ch) continue;
                EzmoData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("Duration"), 0, "Shackle");
                if (ctx.HasRite(o.Owner, d.UndermineRite)) EzmoData.Buff(ctx, o, c.Id, d.UndermineDebuff, d.UndermineDuration, d.UndermineFactor, "Undermine");
            }
        }
    }

    // ---------------------------------------------------------------- Displace (TravelBuff; DisplaceRecast)
    /// <summary>TravelBuff teleport (Movement). Bespoke: the travel's end gives WreakHavoc's WreakHavocBuff (WreakHavocDuration) and Whizz's
    /// WhizzBuff (GradualHaste WhizzFactor, WhizzDuration) to Ezmo.</summary>
    public sealed class DisplaceScript : KitScript
    {
        readonly EzmoData d;
        public DisplaceScript(EzmoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Displace", "DisplaceRecast" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); end: WreakHavocBuff 2.5 s (WreakHavoc), GradualHaste 0.5 / 2 s (Whizz) on Ezmo"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Removed || reason == KitRemoveReason.Interrupted) return;
            if (ctx.HasRite(o.Owner, d.WreakHavocRite)) EzmoData.Buff(ctx, o, o.Owner, d.WreakHavocBuff, d.WreakHavocDuration, 0, "WreakHavoc");
            if (ctx.HasRite(o.Owner, d.WhizzRite)) EzmoData.Buff(ctx, o, o.Owner, d.WhizzBuff, d.WhizzDuration, d.WhizzFactor, "Whizz");
        }
    }

    // ---------------------------------------------------------------- Tome of Destruction
    /// <summary>Buff on Ezmo with a Position (the tome). Spawn: enemies within KnocbackRadius of Position are pushed to KnockbackRange from it
    /// (type 39; Duration scaled by the remaining distance, measured); TomeOfRestoration: BuffType (HoT) to allies within Radius.</summary>
    public sealed class TomeOfDestructionScript : KitScript
    {
        readonly EzmoData d;
        public TomeOfDestructionScript(EzmoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TomeOfDestruction" }; } }
        public override string Mechanism { get { return "tome buff at Position; spawn: push enemies within KnocbackRadius to KnockbackRange (duration x remaining/range); TomeOfRestoration HoT to allies in Radius"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var at = o.State.Vec("Position"); float rad = o.Type.Single("KnocbackRadius"), range = o.Type.Single("KnockbackRange"), dur = o.Type.Single("KnockbackDuration");
            int kb = o.Type.TypeId("KnockbackType");
            foreach (var c in ctx.Characters)
            {
                if (!EzmoData.Enemy(c, o.Team)) continue;
                var p = c.Position; float dist = V2.Dist(p, at);
                if (dist > rad + (EzmoKit.Measured.TomeRadiusAddsCollision ? c.SpellCollisionRadius : 0)) continue;
                var u = dist > 1e-4f ? V2.Norm(p - at) : V2.Norm(o.State.Vec("Direction"));
                var dest = at + u * range;
                float kd = EzmoKit.Measured.TomeDurationScales ? dur * Math.Max(0, range - dist) / range : dur;
                // TomeInputInfluence: a plain push (Direction x remaining distance) that the host plans with the shared input-influence rule
                EzmoData.KnockbackTo(ctx, o, c.Id, kb, p, dest, kd, EzmoKit.Measured.TomeInputInfluence ? null : "ToPoint");
            }
            if (!EzmoKit.Measured.RestorationContinuous) Restore(ctx, o);
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (EzmoKit.Measured.RestorationContinuous && ctx.NowMillis > o.SpawnMillis) Restore(ctx, o);
        }
        void Restore(IKitContext ctx, KitObject o)
        {
            if (!ctx.HasRite(o.Owner, d.TomeOfRestorationRite)) return;
            var given = o.Get<HashSet<EntityId>>("restored", null); if (given == null) o.Scratch["restored"] = given = new HashSet<EntityId>();
            var at = o.State.Vec("Position");
            foreach (var c in ctx.Characters)
                if (EzmoData.Ally(c, o.Team) && d.IsCharacter(c) && !given.Contains(c.Id) && V2.Dist(c.Position, at) <= d.TomeOfRestorationRadius + c.SpellCollisionRadius)
                { given.Add(c.Id); EzmoData.Buff(ctx, o, c.Id, d.TomeOfRestorationBuff, 0, 0, "TomeOfRestoration"); }
        }
    }

    // ---------------------------------------------------------------- Grimoire of Chaos (ultimate)
    /// <summary>AreaObject created by GrimoireOfChaosThrow (Strikes Throw). First tick: BuffType (GrimoireOfChaosSurgeDebuff, the pull link) on
    /// enemies within ExplosionRadius; removal: Damage (+GrimoireOfDeath BonusDamage) to enemies within ExplosionRadius and a knockback
    /// KnockbackRange / KnockbackDuration away from the centre.</summary>
    public sealed class GrimoireOfChaosAreaScript : KitScript
    {
        readonly EzmoData d;
        public GrimoireOfChaosAreaScript(EzmoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "GrimoireOfChaosArea" }; } }
        public override string Mechanism { get { return "area: first tick SurgeDebuff (pull link) on enemies within ExplosionRadius; removal: Damage 50 (+GrimoireOfDeath 10) + knockback 3.5/0.25 from the centre"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("surged", false) && !EzmoKit.Measured.SurgeContinuous) return;
            if (EzmoKit.Measured.SurgeOnFirstTick && ctx.NowMillis <= o.SpawnMillis) return;
            o.Scratch["surged"] = true;
            var given = o.Get<HashSet<EntityId>>("surge", null); if (given == null) o.Scratch["surge"] = given = new HashSet<EntityId>();
            var at = o.State.Vec("Position"); float r = EzmoKit.Measured.SurgeRadius > 0 ? EzmoKit.Measured.SurgeRadius : o.Type.Single("ExplosionRadius");
            foreach (var c in ctx.Characters)
                if (EzmoData.Enemy(c, o.Team) && d.IsCharacter(c) && !given.Contains(c.Id) && V2.Dist(c.Position, at) <= r + c.SpellCollisionRadius)
                { given.Add(c.Id); EzmoData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), 0, 0, "Surge"); }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Removed) return;
            var at = o.State.Vec("Position"); float r = o.Type.Single("ExplosionRadius");
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.GrimoireOfDeathRite) ? d.GrimoireOfDeathDamage : 0);
            float range = o.Type.Single("KnockbackRange"), dur = o.Type.Single("KnockbackDuration"); int kb = o.Type.TypeId("KnockbackType");
            foreach (var c in ctx.Characters)
            {
                if (!EzmoData.Enemy(c, o.Team)) continue;
                var p = EzmoData.PoseOf(ctx, c); if (V2.Dist(p, at) > r + c.SpellCollisionRadius) continue;
                if (EzmoKit.Measured.ExplosionOnSurgedOnly && !ctx.BuffsOn(c.Id).Any(b => b.TypeId == o.Type.TypeId("BuffType") && b.Owner == o.Owner)) continue;
                EzmoData.Damage(ctx, o, c.Id, dmg);
                if (!d.IsCharacter(c)) continue;
                var u = V2.Dist(p, at) > 1e-4f ? V2.Norm(p - at) : new Vector2(1, 0);
                EzmoData.KnockbackTo(ctx, o, c.Id, kb, p, (EzmoKit.Measured.GrimoireKnockbackFromCentre ? at : p) + u * range, dur, EzmoKit.Measured.GrimoireKnockbackFromCentre ? "ToPoint" : null);
            }
        }
    }

    // ---------------------------------------------------------------- Siphon Life (EX Arcane Fire)
    /// <summary>Channel (Ticks: TickCount over Duration, not on impact). Each tick: the nearest enemy within Range inside the Angle cone along
    /// Direction takes Damage; Ezmo heals Healing.</summary>
    public sealed class SiphonLifeScript : KitScript
    {
        readonly EzmoData d;
        public SiphonLifeScript(EzmoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SiphonLifeChannel" }; } }
        public override string Mechanism { get { return "channel Ticks 8 / 1.75 s: nearest enemy in Range 5 / Angle 15 cone: Damage 4, Ezmo Healing 4"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount"); float dur = o.Type.Single("Duration");
            int fire = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            if (fire == 0) return;
            Vector2 me; if (!ctx.TryPosition(o.Owner, out me)) return;
            var dir = V2.Norm(o.State.Vec("Direction")); float range = o.Type.Single("Range"), cosA = (float)Math.Cos(o.Type.Single("Angle") * Math.PI / 180);
            CharacterView best = default(CharacterView); float bd = float.MaxValue; bool found = false;
            foreach (var c in ctx.Characters)
            {
                if (!EzmoData.Enemy(c, o.Team)) continue;
                var v = c.Position - me; float dist = V2.Len(v);
                if (dist - c.SpellCollisionRadius > range) continue;
                if (dist > 1e-3f && V2.Dot(v, dir) / dist < cosA && Math.Abs(V2.Dot(v, V2.Right(dir))) > c.SpellCollisionRadius) continue;
                if (dist < bd) { bd = dist; best = c; found = true; }
            }
            if (!found) return;
            for (int i = 0; i < fire; i++)
            {
                EzmoData.Damage(ctx, o, best.Id, o.Type.Single("Damage"), "siphon");
                EzmoData.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "siphon");
            }
        }
    }
}
