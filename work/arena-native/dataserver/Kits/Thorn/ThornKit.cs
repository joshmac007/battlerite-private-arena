// Thorn (retail folder Characters\Thorn) kit scripts on the data-driven host. Only the bespoke residue lives here; projectile
// flight, melee shapes, travel motion, buff timing and stat folds come from the family components. Every number is a retail
// constant read from Gameplay.go.bin by name; measured rules are marked "measured" with the gate that settles them
// (outputs/Data host - Thorn kit gate.json, ThornGate.exe on the v410 recording 261124-055058, the only one with a Thorn).
// Rules ported from the per-ability host (work/arena-native/TeamArena*.cs, combat/StockThorn*.cs) are marked "ported" and are
// kept only where the gate confirms them.
//
// Install: ThornKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Thorn
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name.</summary>
    public sealed class ThornData
    {
        public readonly RetailCatalog Cat;
        public readonly int Barbs, Entangle, LesserEntangle, ControlBuff, ExtendedControlBuff, GripKnockback, Burrow, FlyingStun, RegrowthBuff, HuskBuff;
        public readonly int SinisterSapRite, StranglingGraspRite, WhiplashRite, NoEscapeRite, LurkerRite, SubterraneanRite, ParasiticStemsRite,
            BranchOutRite, RegrowthRite, CreepingRootsRite, FearsomeUprootalRite, HamstringRite, NeurotoxinRite, AcupunctureRite, BrambleRite, TreacherousRite;
        public readonly float SapDamage, SapHealing, SapCooldown, GraspRadius, GraspDuration, WhipRecastDuration, NoEscapeDuration, NoEscapeDescent,
            LurkerBonus, SubterraneanEnergy, StemsDamage, StemsHealing, BranchOutDamage, CreepingRadius, UprootalShield, AcupunctureCooldown;
        public readonly int GraspDebuff, WhipRecastBuff, WhipRecastAbility, WhipRecastSlot, CreepingProjectile, UprootalShieldBuff, EntangleAbility, HuskAbility;

        public ThornData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(@"Characters\Thorn", StringComparison.Ordinal)) ?? cat.Find(n);
            Barbs = T("Barbs").Id; Entangle = T("EntanglingRootsBuff").Id; LesserEntangle = T("LesserEntanglingRoots").Id;
            ControlBuff = T("RootClawControlBuff").Id; ExtendedControlBuff = T("RootClawExtendedControlBuff").Id; GripKnockback = T("RootClawControlBuff").TypeId("KnockbackType");
            var burrow = T("BurrowAlternate"); Burrow = burrow.Id; FlyingStun = burrow.TypeId("DebuffType");
            RegrowthBuff = T("RegrowthBuff").Id; HuskBuff = T("BarbedHuskBuff").Id;
            var sap = T("SinisterSapUpgrade"); SinisterSapRite = sap.Id; SapDamage = sap.Single("Damage"); SapHealing = sap.Single("BonusHealing"); SapCooldown = sap.Single("CooldownReduction");
            EntangleAbility = sap.TypeId("AbilityType");
            var grasp = T("StranglingGraspUpgrade"); StranglingGraspRite = grasp.Id; GraspRadius = grasp.Single("Radius"); GraspDuration = grasp.Single("RootDuration"); GraspDebuff = grasp.TypeId("DebuffType");
            var whip = T("WhiplashUpgrade"); WhiplashRite = whip.Id; WhipRecastBuff = whip.TypeId("RecastBuff"); WhipRecastAbility = whip.TypeId("RecastAbility");
            WhipRecastDuration = whip.Single("RecastDuration"); WhipRecastSlot = whip.Int("RecastSlotId");
            var ne = T("NoEscapeUpgrade"); NoEscapeRite = ne.Id; NoEscapeDuration = ne.Single("DurationModifier"); NoEscapeDescent = ne.Single("DescentModifier");
            var lurk = T("LurkerUpgrade"); LurkerRite = lurk.Id; LurkerBonus = lurk.Single("BonusDuration");
            var sub = T("SubterraneanUpgrade"); SubterraneanRite = sub.Id; SubterraneanEnergy = sub.Single("BonusEnergy");
            var ps = T("ParasiticStemsUpgrade"); ParasiticStemsRite = ps.Id; StemsDamage = ps.Single("BonusDamage"); StemsHealing = ps.Single("BonusHealing");
            var bo = T("BranchOutUpgrade"); BranchOutRite = bo.Id; BranchOutDamage = bo.Single("BonusDamage");
            RegrowthRite = T("RegrowthUpgrade").Id;
            var cr = T("CreepingRootsUpgrade"); CreepingRootsRite = cr.Id; CreepingRadius = cr.Single("Radius"); CreepingProjectile = cr.TypeId("ProjectileType");
            var fu = T("FearsomeUprootalUpgrade"); FearsomeUprootalRite = fu.Id; UprootalShield = fu.Single("ShieldAmount"); UprootalShieldBuff = fu.TypeId("ShieldType");
            HamstringRite = T("HamstringBriarsUpgrade").Id; NeurotoxinRite = T("NeurotoxinUpgrade").Id;
            var acu = T("AcupunctureUpgrade"); AcupunctureRite = acu.Id; AcupunctureCooldown = acu.Single("CooldownReduction"); HuskAbility = acu.TypeId("AbilityType");
            BrambleRite = T("BrambleScrambleUpgrade").Id; TreacherousRite = T("TreacherousRootsUpgrade").Id;
        }

        public bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable && !(ThornKit.Measured.SkipImmaterial && c.IsImmaterial); }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }
        /// <summary>Champion (Character template) as opposed to ArenaDummy (Destructible) or the RiteOfBones orb (RiteObject).</summary>
        public static bool IsCharacter(IKitContext ctx, CharacterView c) { RetailType t; return c.TypeId == 0 || !ctx.Catalog.TryGet(c.TypeId, out t) || t.Is("Character"); }

        /// <summary>BurrowAlternate Duration for an owner (Lurker BonusDuration; NoEscape DurationModifier when triggered by Dead Roots).
        /// Rite constants (Rites engine); v410: 2.25 = 1.75 + 0.5 (cast), 1.75 = 1.75 - 0.5 + 0.5 (No Escape).</summary>
        public float BurrowDuration(IKitContext ctx, EntityId owner, bool noEscape)
        {
            float d = Cat.Get(Burrow).Single("Duration");
            if (ctx.HasRite(owner, LurkerRite)) d += LurkerBonus;
            if (noEscape) d += NoEscapeDuration;
            return d;
        }
    }

    public static class ThornKit
    {
        public static ThornData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by ThornGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Ticks of a buff or channel are not evaluated on its spawn tick (first TickOnImpact tick lands at spawn+1; Ashka gate rule).</summary>
            public static bool ChannelSkipsSpawnTick = true;
            /// <summary>Barbs / Whiplash / Entangle per-tick amount = constant / TickCount (Barbs: 4 pulses of -1.5 = Damage 6 / 4).
            /// False = the constant every tick (Ignite rule).</summary>
            public static bool TickAmountIsTotal = true;
            /// <summary>Dead Roots trail: DamagePerTick = Damage every tick (ported TeamArenaDeadRoots: TickDamage = Damage).</summary>
            public static bool TrailDamageIsPerTick = true;
            /// <summary>Dead Roots trail Slow: a pulse re-creates the Slow only when the target carries none from this owner (ported: refresh).</summary>
            public static bool TrailSlowRefreshes = true;
            /// <summary>Root grip pull distance: |owner - target| - (owner + target SpellCollisionRadius), capped at KnockbackRange (ported TeamArenaGrip).
            /// False: |owner - target| - KnockbackRules.PullStopDistance.</summary>
            public static bool GripStopsAtRadii = true;
            /// <summary>Evil Clutch pull distance: |owner - target| - IntededDistance (ported TeamArenaClutch).</summary>
            public static bool ClutchPullToIntended = true;
            /// <summary>Whiplash pulses hit a target at most once per pulse (every pulse re-tests the radius).</summary>
            public static bool WhipHitsEveryPulse = true;
            /// <summary>Entangling Roots Shield (ShieldAmount) is granted to the rooted target.</summary>
            public static bool EntangleShieldOnTarget = true;
            /// <summary>Root Claw EnergyGain only for hits on champions (not ArenaDummy / orb).</summary>
            public static bool MeleeEnergyOnlyFromCharacters = true;
            /// <summary>RootClawThird Healing only for hits on champions.</summary>
            public static bool GripHealOnlyFromCharacters = true;
            /// <summary>Channel projectiles start from the owner pose after this tick's motion (fired in OnMoved).</summary>
            public static bool VolleyFiresPostMove = true;
            /// <summary>Evil Clutch hand timers use the plain age (no one-frame look-ahead): measured, constant 0.75 m = one 22 m/s step error with it.</summary>
            public static bool ClutchNoLookAhead = true;
            /// <summary>Evil Clutch (oracle-findings 9, retail hand script): the DespawnRange test runs at the start of the frame, before the hand moves
            /// (destroyed without moving or hitting); false = test after this frame's move. Measured false: before-move despawn ends the hand one tick
            /// after the recorded removal (EvilClutch endTickRecall 1/32 vs 28/32 after-move), i.e. the kit's hand is one frame step behind the retail one.</summary>
            public static bool ClutchDespawnBeforeMove = false;
            /// <summary>Evil Clutch pull distance and direction from the post-move owner and target poses (knockback emitted in OnMoved).</summary>
            public static bool ClutchPullPostMove = true;
            /// <summary>Immaterial characters (IsImmaterial) are not hit.</summary>
            public static bool SkipImmaterial = true;
            /// <summary>Evil Clutch pull direction = the hand's heading (ported TeamArenaClutch) instead of target -> owner.</summary>
            public static bool ClutchPullAlongHand = true;
            /// <summary>Root Claw grip only on champions (Character template); false = any hit target (ArenaDummy included).</summary>
            public static bool GripOnlyCharacters = false;
            /// <summary>RootClawThird Healing goes to the owner (false: allies in the hit list; measured 0/7 owner Health rises).</summary>
            public static bool GripHealsOwner = false;
            /// <summary>Ticks fire when age + frame >= time - TickEpsilonMs (Ashka rule 0.5 ms).</summary>
            public static float TickEpsilonMs = 0.5f;
            /// <summary>Ticks look ahead by the previous frame (now - previous world clock) instead of the next one.</summary>
            public static bool TickLookAheadPrevFrame = false;
            /// <summary>Dead Roots path hits are not tested on the TravelBuff spawn tick (travel starts on the next tick).</summary>
            public static bool DeadRootsSkipSpawnTick = true;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new ThornData(cat);
            Scripts.AddRange(new KitScript[] {
                new RootClawScript(Data), new VolleyChannelScript(Data), new BarbProjectileScript(Data), new RootProjectileScript(Data),
                new BarbsScript(Data), new EntangleScript(Data), new EvilClutchScript(Data), new WhiplashScript(Data), new BurrowScript(Data),
                new DeadRootsScript(Data), new DeadRootsLineScript(Data), new RootNetworkScript(Data), new BarbedHuskScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }

        internal static float PerTick(float amount, int count) { return Measured.TickAmountIsTotal && count > 0 ? amount / count : amount; }
        /// <summary>Wire Duration precision: 0.01, truncated (Movement KnockbackGate: EvilClutch 0.3847 is sent as 0.38).</summary>
        internal static float Trunc2(float x) { return (float)(Math.Floor(x * 100 + 1e-3) / 100.0); }
    }

    static class Ticks
    {
        /// <summary>Retail Ticks component (Effects B7): TickOnImpact k*D/(n-1) (first at age 0) else (k+1)*D/n; a tick fires on the world tick
        /// where age + frame >= its time (the component looks ahead one frame). Same rule as the Ashka kit.</summary>
        public static int Due(KitObject o, IKitContext ctx, float duration, int count, bool onImpact, bool skipSpawnTick)
        {
            if (count <= 0) return 0;
            if (skipSpawnTick && ctx.NowMillis <= o.SpawnMillis) return 0;
            int prevFrame = KitTicks.PreviousFrameMillis(o, ctx);
            int frame = ThornKit.Measured.TickLookAheadPrevFrame ? prevFrame : ctx.FrameMillis;
            return KitTicks.Due(o, ctx, duration, count, onImpact, false, frame, ThornKit.Measured.TickEpsilonMs);   // shared implementation (KitApi)
        }
    }

    // ---------------------------------------------------------------- Root Claw chain (RootClaw, RootClawSecond, RootClawThird + Extended)
    /// <summary>Melee component (cone; RootClawThird UseLineCollision line) gives the hit list. Bespoke: Damage = DamageList[chain index]
    /// (Branch Out +BonusDamage on the extended grip), EnergyGain; Healing goes to allies in the hit list (measured: never on the owner); IsGrip: the first enemy hit (champion, ArenaDummy or orb; selection rule partly open) is gripped:
    /// DebuffType (RootClawControlBuff) on the owner with ObjectHit = target and its KnockbackType (RootClawKnockback) pulling the target
    /// toward the owner: distance d = min(KnockbackRange, |owner-target| - radii), Duration = KnockbackBaseDuration + KnockbackDurationPerDistance*d,
    /// LerpFactor = d / MaxLerpRange. A grip that catches nobody gives the owner the control buff when the claw ends (MeleeLifeTime).</summary>
    public sealed class RootClawScript : KitScript
    {
        readonly ThornData d;
        public RootClawScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RootClaw", "RootClawSecond", "RootClawThird", "RootClawExtended", "RootClawExtendedSecond", "RootClawExtendedThird" }; } }
        public override string Mechanism { get { return "Melee component hit list; hit: DamageList[chain index]+EnergyGain, Healing to allies hit; IsGrip: control buff on owner + RootClawKnockback pull (base+perDistance, LerpFactor); miss: control buff at claw end"; } }
        internal static int ChainIndex(RetailType t) { return t.Bool("IsGrip") ? 2 : t.Bool("SecondAbility") ? 1 : 0; }
        static bool Extended(RetailType t) { return t.Name.StartsWith("RootClawExtended", StringComparison.Ordinal); }

        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            var t = o.Type;
            if (target.Team == o.Team)
            {
                if (!ThornKit.Measured.GripHealsOwner && t.Single("Healing") > 0 && target.Id != o.Owner)
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target.Id, Amount = t.Single("Healing"), Cause = o.Id, Note = "ally (unverified)" });
                return;
            }
            int idx = ChainIndex(t);
            var list = t.FloatList("DamageList");
            float dmg = idx < list.Length ? (float)list[idx] : t.Single("Damage");
            if (idx == 2 && Extended(t) && ctx.HasRite(o.Owner, d.BranchOutRite)) dmg += d.BranchOutDamage;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target.Id, Amount = dmg, Cause = o.Id, AbilityType = o.AbilityType });
            bool champ = ThornData.IsCharacter(ctx, target);
            float gain = t.Single("EnergyGain");
            if (gain > 0 && (champ || !ThornKit.Measured.MeleeEnergyOnlyFromCharacters)) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = gain, Cause = o.Id });
            float heal = t.Single("Healing");
            if (heal > 0 && ThornKit.Measured.GripHealsOwner && (champ || !ThornKit.Measured.GripHealOnlyFromCharacters)) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = o.Owner, Amount = heal, Cause = o.Id });
            if (ctx.HasRite(o.Owner, d.RegrowthRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = d.RegrowthBuff, Cause = o.Id, Note = "Regrowth (unverified)" });
            if (!t.Bool("IsGrip") || o.Get("gripped", false) || (!champ && ThornKit.Measured.GripOnlyCharacters)) return;
            o.Scratch["gripped"] = true; o.State["GrippedTarget"] = target.Id;
            var control = t.TypeRef("DebuffType");
            Vector2 op; if (!ctx.TryPosition(o.Owner, out op)) op = target.Position;
            var gap = op - target.Position; float dist = V2.Len(gap);
            float radii = ThornKit.Measured.GripStopsAtRadii ? target.SpellCollisionRadius + OwnerRadius(ctx, o) : DataHost.Movement.KnockbackRules.PullStopDistance;
            float pull = Math.Min(control.Single("KnockbackRange"), dist - radii);
            var dir = dist > 1e-4f ? V2.Norm(gap) : Neg(ctx.AimOf(o.Owner) ?? new Vector2(1, 0));
            if (pull < 0) { dir = Neg(dir); pull = -pull; }
            float dur = ThornKit.Trunc2(control.Single("KnockbackBaseDuration") + control.Single("KnockbackDurationPerDistance") * pull);
            o.Scratch["lerp"] = Math.Min(1f, pull / control.Single("MaxLerpRange"));
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = control.Id, Duration = control.Single("Duration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "grip" });
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = control.TypeId("KnockbackType"), Duration = dur,
                Position = target.Position + dir * pull, Direction = dir, Amount = pull, Cause = o.Id, AbilityType = o.AbilityType, Note = "grip pull" });
        }
        static Vector2 Neg(Vector2 v) { return new Vector2(-v.X, -v.Y); }
        static float OwnerRadius(IKitContext ctx, KitObject o) { foreach (var c in ctx.Characters) if (c.Id == o.Owner) return c.SpellCollisionRadius; return 0.7f; }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!o.Type.Bool("IsGrip") || o.Get("gripped", false)) return;
            var control = o.Type.TypeRef("DebuffType");
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = control.Id, Duration = control.Single("Duration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "grip missed" });
        }
    }

    // ---------------------------------------------------------------- Dire Thorns / Thorn Barrage channels
    /// <summary>Channel buff on Thorn. Bespoke: each Ticks event (TickOnImpact, k*Duration/(TickCount-1), first on spawn+1) fires ProjectileType
    /// from the owner + SpawnOffset along the aim; synced Range = Range - SpawnOffset.y; LastTick removal (DestroyAfterTicks).</summary>
    public sealed class VolleyChannelScript : KitScript
    {
        readonly ThornData d;
        public VolleyChannelScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DireThornsChannel", "ThornBarrageChannel" }; } }
        public override string Mechanism { get { return "Channel buff; Ticks (TickOnImpact) each fire ProjectileType at owner+SpawnOffset along the aim; LastTick removal"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            int n = o.Type.Int("TickCount");
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact", true), ThornKit.Measured.ChannelSkipsSpawnTick);
            if (ThornKit.Measured.VolleyFiresPostMove) o.Scratch["pending"] = o.Get("pending", 0) + fire; else Fire(ctx, o, fire);
            if (o.Get("ticks", 0) >= n && o.Type.Bool("DestroyAfterTicks", true)) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "LastTick" }); }
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            int p = o.Get("pending", 0); if (p <= 0) return;
            o.Scratch["pending"] = 0; Fire(ctx, o, p);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Interrupted) return;
            int p = o.Get("pending", 0); if (p <= 0) return;
            o.Scratch["pending"] = 0; Fire(ctx, o, p);
        }
        void Fire(IKitContext ctx, KitObject o, int fire)
        {
            var proj = o.Type.TypeRef("ProjectileType");
            Vector2 pos; ctx.TryPosition(o.Owner, out pos);
            var aim = ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            for (int i = 0; i < fire; i++)
            {
                var def = ProjectileDef.For(proj);
                var start = pos + aim * def.SpawnOffset.Y + V2.Right(aim) * def.SpawnOffset.X;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = proj.Id, Position = start, Direction = aim, Amount = def.SyncedRange, Cause = o.Id, AbilityType = o.AbilityType });
            }
        }
    }

    /// <summary>Generic Projectile flight. Hit: Damage + EnergyGain + DebuffType (Barbs) on the enemy. Rites Neurotoxin (weaken) and
    /// Hamstring Briars (slow) have no v410 evidence (not equipped); Parasitic Stems is a Barbs constant change.</summary>
    public sealed class BarbProjectileScript : KitScript
    {
        readonly ThornData d;
        public BarbProjectileScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DireThornsProjectile", "ThornBarrageProjectile" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit: Damage+EnergyGain, DebuffType Barbs"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            EmitHit(ctx, o, target, o.Type);
        }
        internal static void EmitHit(IKitContext ctx, KitObject o, CharacterView target, RetailType t, string note = null)
        {
            float dmg = t.Single("Damage"), gain = t.Single("EnergyGain");
            if (dmg > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target.Id, Amount = dmg, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
            if (gain > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = gain, Cause = o.Id });
            int debuff = t.TypeId("DebuffType");
            if (debuff != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target.Id, TypeId = debuff, Cause = o.Id, AbilityType = o.AbilityType });
        }
    }

    /// <summary>Generic Projectile flight (EntanglingRootsProjectile: registered projectile exception "guideContact"). Hit: Damage + EnergyGain +
    /// DebuffType (EntanglingRootsBuff / LesserEntanglingRoots).</summary>
    public sealed class RootProjectileScript : KitScript
    {
        readonly ThornData d;
        public RootProjectileScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "EntanglingRootsProjectile", "CreepingRootsProjectile" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit: Damage+EnergyGain, DebuffType EntanglingRootsBuff"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            BarbProjectileScript.EmitHit(ctx, o, target, o.Type);
        }
    }

    // ---------------------------------------------------------------- Barbs (DoT + leech)
    /// <summary>Ticks (TickOnImpact False: (k+1)*Duration/TickCount) deal Damage/TickCount to the target and heal the owner Healing/TickCount
    /// (measured: 4 pulses of 1.5 at 1, 2, 3, 4 s); Parasitic Stems adds BonusDamage/BonusHealing (unverified); DestroyAfterTicks.</summary>
    public sealed class BarbsScript : KitScript
    {
        readonly ThornData d;
        public BarbsScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Barbs" }; } }
        public override string Mechanism { get { return "Ticks DoT: Damage/TickCount per (k+1)*D/n tick, Healing/TickCount to the owner; Parasitic Stems bonus"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            int n = o.Type.Int("TickCount");
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            bool stems = ctx.HasRite(o.Owner, d.ParasiticStemsRite);
            float dmg = o.Type.Single("Damage") + (stems ? d.StemsDamage : 0), heal = o.Type.Single("Healing") + (stems ? d.StemsHealing : 0);
            if (fire > 0)
            {
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = o.Target, Amount = ThornKit.PerTick(dmg, n) * fire, Cause = o.Id, AbilityType = o.AbilityType, Note = "tick" });
                if (heal > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = o.Owner, Amount = ThornKit.PerTick(heal, n) * fire, Cause = o.Id, Note = "leech" });
            }
            if (o.Get("ticks", 0) >= n) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "LastTick" }); }
        }
    }

    // ---------------------------------------------------------------- Entangling Roots
    /// <summary>Root buff on the enemy (Immobilize from the buff's flags = Effects fold). Bespoke: ShieldAmount granted to the rooted target
    /// (the root breaks when it is used up: BuffSystem removal "shield broken"); Ticks (TickOnImpact, first on spawn+1) heal the owner
    /// Healing/TickCount (+Sinister Sap BonusHealing/TickCount) and with Sinister Sap deal Sap Damage/TickCount to the target;
    /// Creeping Roots (unverified): a broken root fires CreepingRootsProjectile at every enemy within Radius.</summary>
    public sealed class EntangleScript : KitScript
    {
        readonly ThornData d;
        public EntangleScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "EntanglingRootsBuff", "LesserEntanglingRoots" }; } }
        public override string Mechanism { get { return "Root buff; ShieldAmount on the target; Ticks heal owner Healing/n (+Sap), Sinister Sap Damage/n to target; LastTick removal"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            float sh = o.Type.Single("ShieldAmount");
            if (sh > 0 && ThornKit.Measured.EntangleShieldOnTarget)
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Target, Amount = sh, Duration = o.Type.Single("Duration"), Cause = o.Id, Note = "root shield" });
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            int n = o.Type.Int("TickCount");
            int fire = Ticks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact", true), ThornKit.Measured.ChannelSkipsSpawnTick);
            bool sap = ctx.HasRite(o.Owner, d.SinisterSapRite) && !o.Type.Bool("LesserVersion");
            if (fire > 0)
            {
                float heal = o.Type.Single("Healing") + (sap ? d.SapHealing : 0);
                if (heal > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = o.Owner, Amount = ThornKit.PerTick(heal, n) * fire, Cause = o.Id, Note = "root heal" });
                if (sap) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = o.Target, Amount = ThornKit.PerTick(d.SapDamage, n) * fire, Cause = o.Id, AbilityType = o.AbilityType, Note = "Sinister Sap" });
            }
            if (o.Get("ticks", 0) >= n) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "LastTick" }); }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != "ShieldBroken" || o.Type.Bool("LesserVersion") || !ctx.HasRite(o.Owner, d.CreepingRootsRite)) return;
            Vector2 at; if (!ctx.TryPosition(o.Target, out at)) return;
            var cproj = d.Cat.Get(d.CreepingProjectile); var cdef = cproj != null ? ProjectileDef.For(cproj) : null;
            foreach (var c in ctx.Characters)
                if (c.Id != o.Target && ThornData.Enemy(c, o.Team) && V2.Dist(c.Position, at) <= d.CreepingRadius)
                {
                    var cdir = V2.Norm(c.Position - at);
                    var cstart = cdef != null ? at + cdir * cdef.SpawnOffset.Y + V2.Right(cdir) * cdef.SpawnOffset.X : at;
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.CreepingProjectile, Position = cstart, Direction = cdir, Cause = o.Id, Note = "Creeping Roots (unverified)" });
                }
        }
    }

    // ---------------------------------------------------------------- Evil Clutch (BaseObject hand)
    /// <summary>No component family (BaseObject). Bespoke, ported from TeamArenaClutch and checked here: the hand appears at its synced Position,
    /// waits PreWaitTime, then flies back to the owner at Speed; Strangling Grasp roots enemies within Radius of the hand when it starts back
    /// (DebuffType, RootDuration); enemies within Radius + SpellCollisionRadius of the hand are hit once: Damage, EnergyGain, KnockbackType pull
    /// toward the owner by |owner-target| - IntededDistance over KnockbackDurationPerRange per metre; the first hit opens the Whiplash recast
    /// (RecastBuff, RecastDuration); removed within DespawnRange of the owner.</summary>
    public sealed class EvilClutchScript : KitScript
    {
        readonly ThornData d;
        public EvilClutchScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "EvilClutch" }; } }
        public override string Mechanism { get { return "Hand at Position, PreWaitTime, returns at Speed; Strangling Grasp root at return start; contact: Damage+EnergyGain+pull (|owner-target|-IntededDistance, 0.08 s/m); Whiplash RecastBuff; DespawnRange removal"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { o.Scratch["pos"] = o.State.Vec("Position"); o.Scratch["last"] = ctx.NowMillis; }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            var t = o.Type; var pos = o.Get("pos", o.State.Vec("Position"));
            float age = (ctx.NowMillis - o.SpawnMillis + (ThornKit.Measured.ClutchNoLookAhead ? 0 : ctx.FrameMillis)) / 1000f;
            if (age < t.Single("PreWaitTime") - 0.0005f) return;
            Vector2 op; if (!ctx.TryPosition(o.Owner, out op)) return;
            if (!o.Get("returning", false))
            {
                o.Scratch["returning"] = true;
                if (ctx.HasRite(o.Owner, d.StranglingGraspRite))
                    foreach (var c in ctx.Characters)
                        if (ThornData.Enemy(c, o.Team) && V2.Dist(c.Position, pos) <= d.GraspRadius + c.SpellCollisionRadius)
                            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = d.GraspDebuff, Duration = d.GraspDuration, Cause = o.Id, AbilityType = o.AbilityType, Note = "Strangling Grasp" });
            }
            if (ThornKit.Measured.ClutchDespawnBeforeMove && V2.Dist(op, pos) <= t.Single("DespawnRange")) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "Despawn" }); return; }
            float step = t.Single("Speed") * ctx.FrameMillis / 1000f;
            var toOwner = op - pos; float dist = V2.Len(toOwner);
            var heading = dist > 1e-4f ? V2.Norm(toOwner) : new Vector2(0, 0);
            pos = pos + heading * Math.Min(dist, step);
            o.Scratch["pos"] = pos; o.State["Position"] = pos;
            var hit = o.Get<HashSet<EntityId>>("hit", null); if (hit == null) o.Scratch["hit"] = hit = new HashSet<EntityId>();
            float r = t.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!ThornData.Enemy(c, o.Team) || hit.Contains(c.Id) || V2.Dist(c.Position, pos) > r + c.SpellCollisionRadius) continue;
                hit.Add(c.Id);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = t.Single("Damage"), Cause = o.Id, AbilityType = o.AbilityType });
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = t.Single("EnergyGain"), Cause = o.Id });
                if (ThornKit.Measured.ClutchPullPostMove) { var pend = o.Get<List<EntityId>>("pull", null); if (pend == null) o.Scratch["pull"] = pend = new List<EntityId>(); pend.Add(c.Id); o.Scratch["pullHeading"] = heading; }
                else Pull(ctx, o, c.Id, op, c.Position, heading);
                if (!o.Get("recast", false) && ctx.HasRite(o.Owner, d.WhiplashRite))
                {
                    o.Scratch["recast"] = true;
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = d.WhipRecastBuff, Duration = d.WhipRecastDuration, Cause = o.Id, AbilityType = o.AbilityType, Note = "Whiplash recast" });
                }
            }
            if (!ThornKit.Measured.ClutchDespawnBeforeMove && V2.Dist(op, pos) <= t.Single("DespawnRange")) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "Despawn" }); }
        }
        /// <summary>Pull toward the owner by |owner - target| - IntededDistance; Duration = KnockbackDurationPerRange * distance (wire-truncated).</summary>
        void Pull(IKitContext ctx, KitObject o, EntityId target, Vector2 op, Vector2 tp, Vector2 heading)
        {
            var t = o.Type;
            var gap = op - tp; float g = V2.Len(gap);
            float range = Math.Max(0, g - (ThornKit.Measured.ClutchPullToIntended ? t.Single("IntededDistance") : DataHost.Movement.KnockbackRules.PullStopDistance));
            var dir = ThornKit.Measured.ClutchPullAlongHand && V2.Len(heading) > 0.5f ? heading : g > 1e-4f ? V2.Norm(gap) : heading;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target, TypeId = t.TypeId("KnockbackType"), Duration = ThornKit.Trunc2(range * t.Single("KnockbackDurationPerRange")),
                Position = tp + dir * range, Direction = dir, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = "clutch pull" });
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            var pend = o.Get<List<EntityId>>("pull", null); if (pend == null || pend.Count == 0) return;
            Vector2 op; if (!ctx.TryPosition(o.Owner, out op)) return;
            foreach (var id in pend) { Vector2 tp; if (ctx.TryPosition(id, out tp)) Pull(ctx, o, id, op, tp, o.Get("pullHeading", new Vector2(1, 0))); }
            pend.Clear();
        }
    }

    // ---------------------------------------------------------------- Whiplash (rite recast buff)
    /// <summary>Buff on Thorn (IsMeleeAttack). Ticks (TickOnImpact k*D/(n-1), first on spawn+1): enemies within Radius + SpellCollisionRadius of the
    /// owner take Damage/TickCount, KnockbackType (KnockbackRange/Duration) owner -> target and DebuffType Barbs; LastTick removal.</summary>
    public sealed class WhiplashScript : KitScript
    {
        readonly ThornData d;
        public WhiplashScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WhiplashAlternate" }; } }
        public override string Mechanism { get { return "PBAoE pulse buff; Ticks: enemies within Radius take Damage/n, knockback owner->target, Barbs; LastTick removal"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            var t = o.Type; int n = t.Int("TickCount");
            float dur = o.State.Float("Duration", t.Single("Duration")); if (dur <= 0) dur = t.Single("Duration");
            int fire = Ticks.Due(o, ctx, dur, n, t.Bool("TickOnImpact", true), ThornKit.Measured.ChannelSkipsSpawnTick);
            Vector2 op;
            if (fire > 0 && ctx.TryPosition(o.Owner, out op))
            {
                var hit = o.Get<HashSet<EntityId>>("hit", null); if (hit == null) o.Scratch["hit"] = hit = new HashSet<EntityId>();
                float r = t.Single("Radius");
                foreach (var c in ctx.Characters)
                {
                    if (!ThornData.Enemy(c, o.Team) || V2.Dist(c.Position, op) > r + c.SpellCollisionRadius) continue;
                    if (!ThornKit.Measured.WhipHitsEveryPulse && hit.Contains(c.Id)) continue;
                    hit.Add(c.Id);
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = ThornKit.PerTick(t.Single("Damage"), n) * fire, Cause = o.Id, AbilityType = o.AbilityType });
                    var dir = V2.Norm(c.Position - op); float kr = t.Single("KnockbackRange");
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = c.Id, TypeId = t.TypeId("KnockbackType"), Duration = t.Single("KnockbackDuration"),
                        Position = c.Position + dir * kr, Direction = dir, Amount = kr, Cause = o.Id, AbilityType = o.AbilityType });
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = t.TypeId("DebuffType"), Cause = o.Id, AbilityType = o.AbilityType });
                }
            }
            if (o.Get("ticks", 0) >= n) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "LastTick" }); }
        }
    }

    // ---------------------------------------------------------------- Burrow (BurrowAlternate)
    /// <summary>Buff on Thorn; descent/ascent haste curves are the Effects fold; Lurker BonusDuration is a rite constant change; the recast
    /// (UnburrowAlternate, Cast pipeline) shortens it. Bespoke: on its end (not interrupted) the eruption hits enemies within Radius +
    /// SpellCollisionRadius: Damage, EnergyGain (+Subterranean BonusEnergy) per enemy, DebuffType FlyingStun for DebuffDuration.
    /// Fearsome Uprootal (shield) and Treacherous Roots (ImpalingRoots) have no v410 evidence.</summary>
    public sealed class BurrowScript : KitScript
    {
        readonly ThornData d;
        public BurrowScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BurrowAlternate" }; } }
        public override string Mechanism { get { return "Buff (Effects haste curves); end: eruption Radius hit Damage+EnergyGain(+Subterranean), FlyingStun DebuffDuration"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted" || reason == "Replaced") return;
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            var t = o.Type; float gain = t.Single("EnergyGain") + (ctx.HasRite(o.Owner, d.SubterraneanRite) ? d.SubterraneanEnergy : 0);
            foreach (var c in ctx.Characters)
            {
                if (!ThornData.Enemy(c, o.Team) || V2.Dist(c.Position, at) > t.Single("Radius") + c.SpellCollisionRadius) continue;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = t.Single("Damage"), Cause = o.Id, AbilityType = o.AbilityType });
                if (gain > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = gain, Cause = o.Id });
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = t.TypeId("DebuffType"), Duration = t.Single("DebuffDuration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "eruption" });
            }
            if (ctx.HasRite(o.Owner, d.FearsomeUprootalRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = d.UprootalShieldBuff, Amount = d.UprootalShield, Cause = o.Id, Note = "Fearsome Uprootal (unverified)" });
        }
    }

    // ---------------------------------------------------------------- Dead Roots (ultimate)
    /// <summary>TravelBuff on Thorn (Movement: CalculateTargetOnSpawn, MinRange=MaxRange 8, Duration 0.7). Bespoke: spawns its AreaSpell trail
    /// (DeadRootsLineArea) at the start pose; enemies within Radius of the swept path are hit once: Damage; No Escape: on arrival the owner gets
    /// BurrowAlternate (Duration + DurationModifier + Lurker).</summary>
    public sealed class DeadRootsScript : KitScript
    {
        readonly ThornData d;
        public DeadRootsScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DeadRoots" }; } }
        public override string Mechanism { get { return "TravelBuff; AreaSpell trail at start; path Radius hit once: Damage; No Escape BurrowAlternate on arrival"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            o.Scratch["last"] = p;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = o.Type.TypeId("AreaSpell"), Position = p, Direction = o.State.Vec("Direction"), Cause = o.Id, AbilityType = o.AbilityType, Note = "trail" });
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var a = o.Get("last", p); o.Scratch["last"] = p;
            var hit = o.Get<HashSet<EntityId>>("hit", null); if (hit == null) o.Scratch["hit"] = hit = new HashSet<EntityId>();
            float r = o.Type.Single("Radius");
            if (ThornKit.Measured.DeadRootsSkipSpawnTick && ctx.NowMillis <= o.SpawnMillis) return;
            foreach (var c in ctx.Characters)
            {
                if (!ThornData.Enemy(c, o.Team) || hit.Contains(c.Id) || !RetailGeometry.ThickLine(c.Position, c.SpellCollisionRadius, a, p, r, false)) continue;
                hit.Add(c.Id);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = o.Type.Single("Damage"), Cause = o.Id, AbilityType = o.AbilityType });
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted" || !ctx.HasRite(o.Owner, d.NoEscapeRite)) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = o.Owner, TypeId = d.Burrow, Duration = d.BurrowDuration(ctx, o.Owner, true), Cause = o.Id, AbilityType = o.AbilityType, Note = "No Escape" });
        }
    }

    /// <summary>AreaObject line StartPosition-Position (Radius state); Ticks (TickOnImpact False: (k+1)*Duration/TickCount) deal Damage to enemies
    /// inside and apply DebuffType Slow (DebuffFactor, DebuffDuration), re-created only when the target carries none from this owner (measured);
    /// projectile blocking (ProjectileBlockRadius, CustomCollisionCheck) is a Projectile-library rule; LastTick removal.</summary>
    public sealed class DeadRootsLineScript : KitScript
    {
        readonly ThornData d;
        public DeadRootsLineScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DeadRootsLineArea" }; } }
        public override string Mechanism { get { return "AreaObject trail line; Ticks deal Damage + Slow (DebuffFactor/DebuffDuration) to enemies inside; LastTick removal"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            var t = o.Type; int n = t.Int("TickCount"); float dur = t.Single("Duration");
            int fire = Ticks.Due(o, ctx, dur, n, t.Bool("TickOnImpact"), true);
            if (fire > 0)
            {
                var a = o.State.Vec("StartPosition"); var b = o.State.Vec("Position");
                float r = o.State.Float("Radius", 1.6f);
                int slow = t.TypeId("DebuffType");
                foreach (var c in ctx.Characters)
                {
                    if (!ThornData.Enemy(c, o.Team) || !RetailGeometry.ThickLine(c.Position, c.SpellCollisionRadius, a, b, r, false)) continue;
                    float dmg = ThornKit.Measured.TrailDamageIsPerTick ? t.Single("Damage") : t.Single("Damage") / n;
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = dmg * fire, Cause = o.Id, AbilityType = o.AbilityType });
                    bool live = ctx.BuffsOn(c.Id).Any(x => x.TypeId == slow && x.Owner == o.Owner);   // measured: a refreshed Slow outlives its synced Duration (t5757: 0.5 s Slow removed after 0.95 s)
                    if (!(ThornKit.Measured.TrailSlowRefreshes && live))
                        ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = slow, Duration = t.Single("DebuffDuration"), Amount = t.Single("DebuffFactor"), Cause = o.Id, AbilityType = o.AbilityType, Note = "Slow" });
                }
            }
            if (o.Get("ticks", 0) >= n) { o.Scratch["done"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Note = "LastTick" }); }
        }
    }

    // ---------------------------------------------------------------- Root Network (EX Burrow)
    /// <summary>TravelBuff on Thorn (Movement: PreWait 0.3, Duration 0.6, PostWait 0.2). Bespoke: allies within PullRadius ride along (BuffType
    /// RootNetworkAllyBuff); on arrival enemies within DamageRadius + SpellCollisionRadius take Damage and DebuffType FlyingStun (DebuffDuration).</summary>
    public sealed class RootNetworkScript : KitScript
    {
        readonly ThornData d;
        public RootNetworkScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RootNetworkSelfBuff" }; } }
        public override string Mechanism { get { return "TravelBuff; allies within PullRadius get RootNetworkAllyBuff; arrival DamageRadius hit: Damage + FlyingStun"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            foreach (var c in ctx.Characters)
                if (c.Id != o.Owner && ThornData.Ally(c, o.Team) && V2.Dist(c.Position, p) <= o.Type.Single("PullRadius") + c.SpellCollisionRadius)
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = o.Type.TypeId("BuffType"), Cause = o.Id, AbilityType = o.AbilityType, Note = "ally ride" });
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted") return;
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            var t = o.Type;
            foreach (var c in ctx.Characters)
            {
                if (!ThornData.Enemy(c, o.Team) || V2.Dist(c.Position, at) > t.Single("DamageRadius") + c.SpellCollisionRadius) continue;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = c.Id, Amount = t.Single("Damage"), Cause = o.Id, AbilityType = o.AbilityType });
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = c.Id, TypeId = t.TypeId("DebuffType"), Duration = t.Single("DebuffDuration"), Cause = o.Id, AbilityType = o.AbilityType, Note = "arrival" });
            }
        }
    }

    // ---------------------------------------------------------------- Barbed Husk
    /// <summary>Buff on an ally (or Thorn): ShieldAmount shield for Duration (granted on spawn, rest removed with the buff; shield broken = BuffSystem
    /// removal). The retaliation (holder takes a direct hit: Damage to enemies within Radius, at most once per MinimumTriggerTime; Acupuncture adds
    /// Barbs) needs a host "holder was hit" hook that KitApi does not have (change request); not scripted.</summary>
    public sealed class BarbedHuskScript : KitScript
    {
        readonly ThornData d;
        public BarbedHuskScript(ThornData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BarbedHuskBuff" }; } }
        public override string Mechanism { get { return "Buff: Shield +ShieldAmount on spawn; retaliation on holder hit needs a KitApi hook (exception)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Target, Amount = o.Type.Single("ShieldAmount"), Duration = o.State.Float("Duration", o.Type.Single("Duration")), Cause = o.Id });
        }
    }
}
