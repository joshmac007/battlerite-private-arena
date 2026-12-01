// Pestilus kit scripts on the data-driven host. NOTE: Pestilus's retail folder is Characters\BloodPriest (champion type BloodPriest,
// 1649551456). Pestilus has no v410 recordings; the evidence is the v409 recordings (gameplay data identical to v410 for this kit:
// abilityConstantChanges409to410 is empty in outputs/Data host - v409 round trip.json), decoded with dataserver/data/v409.
// Only the bespoke residue lives here: flight (Projectile), throw arcs (Strikes Throw), travel motion (Movement TravelBuff), buff
// timing and stat folds come from the family components. Every number is a retail constant read from Gameplay.go.bin by name;
// measured rules are marked "measured" with the gate that settles them (outputs/Data host - Pestilus kit gate.json).
//
// Install: PestilusKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Pestilus
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\BloodPriest.</summary>
    public sealed class PestilusData
    {
        public const string Folder = @"Characters\BloodPriest";
        public readonly RetailCatalog Cat;
        public readonly RetailType Moth, LesserMoth, MothDebuff, MothBuff, Queen, QueenThrow, Swarm, Arachnophobia, ArachnophobiaLesser, Infest, InfestSecond,
            InfestingBuff, InfestEnemyDebuff, InfestAllyBuff, Bloodsucker, Scarab, ScarabDebuff, ScarabBuff, ScarabPackBuff, ShieldScatter, Scatter;
        public readonly int InfestRecastBuff, PanicType;
        public readonly int OverlordRite, BloodLeecherRite, ColonyRite, InsectivoreRite, DefilerRite, SporesRite, ScourgeRite, HiveMindRite, SwarmQueenRite,
            SacrificeRite, BroodmotherRite, SpiderlingVenomRite, EggCarrierRite, LordOfTheFliesRite, DisperseRite, ProliferateRite, HeartOfTheSwarmRite;
        public readonly float SpiderlingPanicBonus, SpiderlingDamage, EggCarrierDistance, EggCarrierBonusRadius, SwarmQueenShieldDuration, DefilerBonusDuration,
            DefilerDamage, DefilerHealing, InsectivoreDamage, InsectivoreHealing, LordBonusDamage, LordBonusHealing, BroodmotherBonusDuration, SacrificeBonusDamage;
        public readonly int EggCarrierType, EggCarrierAbility;

        public PestilusData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Moth = T("MothProjectile"); LesserMoth = T("LesserMothProjectile"); MothDebuff = T("MothDebuff"); MothBuff = T("MothBuff");
            Queen = T("Queen"); QueenThrow = T("QueenThrow"); Swarm = T("Swarm"); Arachnophobia = T("Arachnophobia"); ArachnophobiaLesser = T("ArachnophobiaLesser");
            Infest = T("Infest"); InfestSecond = T("InfestSecond"); InfestingBuff = T("InfestingBuff"); InfestEnemyDebuff = T("InfestEnemyDebuff"); InfestAllyBuff = T("InfestAllyBuff");
            Bloodsucker = T("Bloodsucker"); Scarab = T("ScarabProjectile"); ScarabDebuff = T("ScarabDebuff"); ScarabBuff = T("ScarabBuff"); ScarabPackBuff = T("ScarabPackBuff");
            ShieldScatter = T("ShieldScatterProjectile"); Scatter = T("ScatterProjectile");
            InfestRecastBuff = InfestingBuff.TypeId("RecastBuff"); PanicType = Arachnophobia.TypeId("DebuffType");
            OverlordRite = T("OverlordUpgrade").Id; BloodLeecherRite = T("BloodLeecherUpgrade").Id; ColonyRite = T("ColonyUpgrade").Id;
            var ins = T("InsectivoreUpgrade"); InsectivoreRite = ins.Id; InsectivoreDamage = ins.Single("InsectivoreDamage"); InsectivoreHealing = ins.Single("InsectivoreHealing");
            var def = T("DefilerNewUpgrade"); DefilerRite = def.Id; DefilerBonusDuration = def.Single("BonusDuration"); DefilerDamage = def.Single("Damage"); DefilerHealing = def.Single("Healing");
            SporesRite = T("SporesUpgrade").Id; ScourgeRite = T("ScourgeUpgrade").Id; HiveMindRite = T("HiveMindUpgrade").Id;
            var sq = T("SwarmQueenUpgrade"); SwarmQueenRite = sq.Id; SwarmQueenShieldDuration = sq.Single("ShieldDuration");
            var sac = T("SacrificeUpgrade"); SacrificeRite = sac.Id; SacrificeBonusDamage = sac.Single("BonusDamage");
            var bm = T("BroodmotherNewUpgrade"); BroodmotherRite = bm.Id; BroodmotherBonusDuration = bm.Single("BonusDuration");
            var sv = T("SpiderlingVenomUpgrade"); SpiderlingVenomRite = sv.Id; SpiderlingPanicBonus = sv.Single("BonusPanicDuration"); SpiderlingDamage = sv.Single("Damage");
            var ec = T("EggCarrierUpgrade"); EggCarrierRite = ec.Id; EggCarrierDistance = ec.Single("EggCarrierDistance"); EggCarrierBonusRadius = ec.Single("BonusRadius");
            EggCarrierType = ec.TypeId("EggCarrierType"); EggCarrierAbility = ec.TypeId("EggCarrierAbility");
            var lf = T("LordOfTheFliesNewUpgrade"); LordOfTheFliesRite = lf.Id; LordBonusDamage = lf.Single("BonusDamage"); LordBonusHealing = lf.Single("BonusHealing");
            DisperseRite = T("DisperseUpgrade").Id; ProliferateRite = T("ProliferateUpgrade").Id; HeartOfTheSwarmRite = T("HeartOfTheSwarmUpgrade").Id;
        }

        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }
        /// <summary>Energy-granting target (measured): a champion (Character template) or an ArenaDummy; not a Queen or rite orb.</summary>
        public static bool IsCharacter(IKitContext ctx, CharacterView c) { RetailType t; return c.TypeId == 0 || !ctx.Catalog.TryGet(c.TypeId, out t) || t.Is("Character") || t.Name == "ArenaDummy"; }
        public static bool IsRiteObject(IKitContext ctx, EntityId id) { int t = ctx.TypeIdOf(id); RetailType rt; return t != 0 && ctx.Catalog.TryGet(t, out rt) && rt.Name.StartsWith("RiteOf"); }
        public bool IsQueen(CharacterView c) { return c.TypeId == Queen.Id; }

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
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration = 0, string note = null, float amount = 0)
        {
            // measured: rite objects with Health (RiteOfEarthObject, team 0) take damage but get no buffs
            if (PestilusKit.Measured.NoBuffsOnRiteObjects && IsRiteObject(ctx, target)) return;
            if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = s.Duration,
                Position = target.Position + d * s.Range, Direction = d, Amount = s.Range, Cause = o.Id, AbilityType = o.AbilityType, Note = s.Condition });
        }
        public void Spawn(IKitContext ctx, KitObject o, int type, Vector2 pos, Vector2 dir, EntityId target = default(EntityId), string note = null, int ability = 0)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = target, TypeId = type, Position = pos, Direction = dir, Cause = o.Id, AbilityType = ability != 0 ? ability : o.AbilityType, Note = note });
        }
    }

    public static class PestilusKit
    {
        public static PestilusData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by PestilusGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>MothDebuff Drain / MothBuff Healing are per tick (true) or the total over TickCount ticks (false).</summary>
            public static bool MothTickAmountPerTick = false;
            /// <summary>Each MothDebuff / MothBuff tick also heals the owner (Pestilus) by the tick amount (drain). Measured, see MothTicksScript.</summary>
            public static bool MothTickHealsOwner = true;
            /// <summary>Scarab Debuff/Buff Damage/Healing are per tick (true) or totals (false).</summary>
            public static bool ScarabTickAmountPerTick = false;
            /// <summary>Queen pulse: AreaDamage / AreaHealing per tick (true) or the total split over TickCount (false).</summary>
            public static bool QueenAreaPerTick = false;
            /// <summary>Arachnophobia lands on its removal tick (post-move poses), radius + target SpellCollisionRadius.</summary>
            public static bool ThrowRadiusAddsCollision = true;
            /// <summary>Moth hits on the own Queen: the moth is consumed with no effect (the Queen is not a heal target).</summary>
            public static bool MothIgnoresOwnQueen = false;
            /// <summary>Infest contact distance beyond Radius + SpellCollisionRadius (CollisionFrontOffset 0.1 + slack).</summary>
            public static float InfestContactSlack = 0.6f;
            /// <summary>The Queen pulses AreaDamage/AreaHealing on its Ticks.</summary>
            public static bool QueenPulses = true;
            /// <summary>Swarm scatters moths when it ends.</summary>
            public static bool SwarmScatters = true;
            /// <summary>Bloodsucker on an ally costs the owner SelfDamage (counted in his Damage stat? scored as damage).</summary>
            public static bool BloodsuckerSelfDamage = false;
            /// <summary>Bloodsucker ally heal grants EnergyGain scaled by the effective heal (v409: 1 effective ally heal +10, 1 full-health ally 0).</summary>
            public static bool BloodsuckerAllyEnergy = true;
            /// <summary>Queen end (expiry or killed) bursts: Panic on enemies in Radius.</summary>
            public static bool QueenEndBurst = true;
            public static bool QueenBurstOnlyOnExpiry = true;
            /// <summary>Moth hits on allies also grant EnergyGain.</summary>
            public static bool MothAllyEnergy = true;
            public static bool MothAllyEnergyScaled = true;
            public static bool QueenEndDamage = true;
            public static bool QueenEndHeal = true;
            public static bool QueenPanicVenomBonus = false;
            /// <summary>Swarm scatters only when its shield is broken (removal payload ShieldBroken), not on expiry.</summary>
            public static bool SwarmScatterOnlyWhenBroken = true;
            /// <summary>Without HeartOfTheSwarm nothing is scattered on the wire (no ShieldScatterProjectile spawn in v409).</summary>
            public static bool SwarmScatterNeedsRite = true;
            public static bool NoBuffsOnRiteObjects = true;
            /// <summary>Infest buffs: DefilerNew BonusDuration lengthens the tick period (Duration + BonusDuration) / TickCount.</summary>
            public static bool DefilerLongerTicks = false;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new PestilusData(cat);
            Scripts.AddRange(new KitScript[] {
                new MothScript(Data), new MothTicksScript(Data), new ArachnophobiaScript(Data), new QueenThrowScript(Data), new QueenScript(Data), new SwarmScript(Data),
                new InfestScript(Data), new InfestingBuffScript(Data), new InfestTicksScript(Data), new BloodsuckerScript(Data), new ScarabScript(Data), new ScarabTicksScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Moth Command (MothProjectile + scatter moths)
    /// <summary>Projectile component flight. Bespoke: enemy hit = Damage + EnergyGain + DebuffType (MothDebuff, replaces the live one); ally hit =
    /// Healing + BuffType (MothBuff); the owner heals SelfHealing on every character hit. Insectivore/LesserMoth/ShieldScatter share it (the scatter
    /// moths carry no Damage/Healing/EnergyGain of their own, LesserMothProjectile 5/3/1).</summary>
    public sealed class MothScript : KitScript
    {
        readonly PestilusData d;
        public MothScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MothProjectile", "LesserMothProjectile", "ShieldScatterProjectile", "ScatterProjectile" }; } }
        public override string Mechanism { get { return "Projectile flight; enemy: Damage+EnergyGain+MothDebuff; ally: Healing+MothBuff; owner SelfHealing"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (d.IsQueen(target) && target.Team == o.Team && PestilusKit.Measured.MothIgnoresOwnQueen) return;
            if (target.Id == o.Owner) return;
            if (target.Team != o.Team)
            {
                d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
                if (PestilusData.IsCharacter(ctx, target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), 0, "MothDebuff");
            }
            else
            {
                d.Heal(ctx, o, target.Id, o.Type.Single("Healing"));
                d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), 0, "MothBuff");
                if (PestilusKit.Measured.MothAllyEnergy && PestilusData.IsCharacter(ctx, target))
                {
                    // measured: an ally hit grants EnergyGain scaled by the healing actually done (overheal gives none)
                    float e = o.Type.Single("EnergyGain"), h = o.Type.Single("Healing"); KitCharacterInfo ci;
                    if (PestilusKit.Measured.MothAllyEnergyScaled && h > 0 && ctx.TryCharacter(target.Id, out ci) && ci.MaxHealth > 0) e *= Math.Max(0, Math.Min(h, (ci.MaxRecoveryHealth > 0 ? Math.Min(ci.MaxHealth, ci.MaxRecoveryHealth) : ci.MaxHealth) - ci.Health)) / h;
                    d.Energy(ctx, o, e);
                }
            }
            d.Heal(ctx, o, o.Owner, o.Type.Single("SelfHealing"), "SelfHealing");
        }
    }

    /// <summary>MothDebuff (Drain per tick to the holder) and MothBuff (Healing per tick): Ticks component timing (3 ticks over 6 s, not on impact).</summary>
    public sealed class MothTicksScript : KitScript
    {
        readonly PestilusData d;
        public MothTicksScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MothDebuff", "MothBuff" }; } }
        public override string Mechanism { get { return "Ticks (TickCount over Duration): MothDebuff Drain damage, MothBuff Healing per tick"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); int n = o.Type.Int("TickCount");
            int due = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), false);
            for (int i = 0; i < due; i++)
            {
                bool deb = o.Type.Id == d.MothDebuff.Id;
                float amt = o.Type.Single(deb ? "Drain" : "Healing"); if (!PestilusKit.Measured.MothTickAmountPerTick && n > 0) amt /= n;
                if (deb) d.Damage(ctx, o, o.Target, amt, "tick"); else d.Heal(ctx, o, o.Target, amt, "tick");
                // measured (v409, 2026-11-29 regen probe): every Moth tick also heals Pestilus by the same per-tick amount. Drain on a
                // MothDebuff tick (holder -2 while Pestilus below max: Pestilus +2 on 231 ticks vs 0 on 16) and the same on a MothBuff
                // tick (ally +2: Pestilus +2 on 221 vs 0 on 64). This was the largest "+2 Health unattributed" bucket of the match gate.
                if (PestilusKit.Measured.MothTickHealsOwner && o.Owner != o.Target) d.Heal(ctx, o, o.Owner, amt, deb ? "drain" : "tickSelf");
            }
        }
    }

    // ---------------------------------------------------------------- Arachnophobia (+ EggCarrier ArachnophobiaLesser)
    /// <summary>Strikes Throw arc (TimeUntilHit 0.9 / 1). Bespoke landing on the removal tick: enemies within Radius get DebuffType (Panic) for
    /// DebuffDuration (+SpiderlingVenom BonusPanicDuration) and SpiderlingVenom Damage; EnergyGain per enemy. EggCarrier: the main egg spawns
    /// ArachnophobiaLesser from its landing point to TargetPosition + (TargetPosition - StartPosition) x EggCarrierDistance.</summary>
    public sealed class ArachnophobiaScript : KitScript
    {
        readonly PestilusData d;
        public ArachnophobiaScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Arachnophobia", "ArachnophobiaLesser" }; } }
        public override string Mechanism { get { return "Throw arc; landing: Radius enemies Panic DebuffDuration(+SpiderlingVenom), venom Damage, EnergyGain; EggCarrier lesser egg"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Interrupted) return;
            var tp = o.State.Vec("TargetPosition"); var sp = o.State.Vec("StartPosition");
            float r = o.Type.Single("Radius"); bool egg = ctx.HasRite(o.Owner, d.EggCarrierRite);
            float dur = o.Type.Single("DebuffDuration") + (ctx.HasRite(o.Owner, d.SpiderlingVenomRite) ? d.SpiderlingPanicBonus : 0);
            float dmg = ctx.HasRite(o.Owner, d.SpiderlingVenomRite) ? d.SpiderlingDamage : 0;
            foreach (var c in ctx.Characters)
            {
                if (!PestilusData.Enemy(c, o.Team)) continue;
                Vector2 p; if (!ctx.TryPosition(c.Id, out p)) p = c.Position;
                if (V2.Dist(p, tp) > r + (PestilusKit.Measured.ThrowRadiusAddsCollision ? c.SpellCollisionRadius : 0)) continue;
                d.Damage(ctx, o, c.Id, dmg, "venom");
                if (PestilusData.IsCharacter(ctx, c)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                d.Buff(ctx, o, c.Id, o.Type.TypeId("DebuffType"), dur, "Panic");
            }
            if (egg && o.Type.Id == d.Arachnophobia.Id)
            {
                var delta = tp - sp;
                var dir = V2.Len(delta) > 1e-4f ? V2.Norm(delta) : new Vector2(1, 0);
                var dest = tp + delta * d.EggCarrierDistance;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.EggCarrierType, Position = tp, Direction = dir, Cause = o.Id, AbilityType = o.AbilityType, Note = "EggCarrier" }.With("TargetPosition", dest));
            }
        }
    }

    // ---------------------------------------------------------------- Queen
    /// <summary>QueenThrow (Throw, TimeUntilHit 0): on its removal tick the Queen (CreateObject) appears at TargetPosition; SwarmQueen rite: the Queen
    /// gets Swarm (ShieldDuration) with its shield.</summary>
    public sealed class QueenThrowScript : KitScript
    {
        readonly PestilusData d;
        public QueenThrowScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "QueenThrow" }; } }
        public override string Mechanism { get { return "Throw (instant); removal: spawn Queen at TargetPosition"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var tp = o.State.Vec("TargetPosition");
            d.Spawn(ctx, o, o.Type.TypeId("CreateObject"), tp, tp - o.State.Vec("StartPosition"), default(EntityId), "Queen");
        }
    }

    /// <summary>Queen (Living summon, Duration 5 (+Broodmother), MaxHealth 30, Ticks 8 over Duration). Bespoke: SwarmQueen applies Swarm (shield) on spawn;
    /// each tick pulses Radius: enemies take AreaDamage, allies heal AreaHealing (measured split).</summary>
    public sealed class QueenScript : KitScript
    {
        readonly PestilusData d;
        public QueenScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Queen" }; } }
        public override string Mechanism { get { return "summon; SwarmQueen Swarm shield on spawn; Ticks pulse Radius AreaDamage / AreaHealing"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (ctx.HasRite(o.Owner, d.SwarmQueenRite)) d.Buff(ctx, o, o.Id, d.Swarm.Id, d.SwarmQueenShieldDuration, "SwarmQueen");
        }
        Vector2 At(IKitContext ctx, KitObject o) { Vector2 p; return ctx.TryPosition(o.Id, out p) ? p : o.State.Vec("Position"); }
        /// <summary>Measured: every Ticks tick heals allies within Radius Healing / TickCount (16 / 8 = 2); enemies take nothing from the pulses.</summary>
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (!PestilusKit.Measured.QueenPulses) return;
            float dur = o.Type.Single("Duration"); int n = o.Type.Int("TickCount");
            int due = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), false);
            if (due == 0) return;
            Vector2 at = At(ctx, o);
            float heal = o.Type.Single("Healing"); if (!PestilusKit.Measured.QueenAreaPerTick && n > 0) heal /= n;
            foreach (var c in ctx.Characters)
            {
                if (c.Id == o.Id || d.IsQueen(c) || V2.Dist(c.Position, at) > o.Type.Single("Radius") + c.SpellCollisionRadius) continue;
                if (PestilusData.Ally(c, o.Team)) d.Heal(ctx, o, c.Id, heal * due, "pulse");
            }
        }
        /// <summary>End (expiry or killed): enemies within Radius get PanicType for PanicDuration (+SpiderlingVenom) and AreaDamage (measured switch),
        /// allies AreaHealing.</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!PestilusKit.Measured.QueenEndBurst) return;
            if (PestilusKit.Measured.QueenBurstOnlyOnExpiry && reason != KitRemoveReason.LastTick) return;
            Vector2 at = At(ctx, o);
            float pd = o.Type.Single("PanicDuration") + (ctx.HasRite(o.Owner, d.SpiderlingVenomRite) && PestilusKit.Measured.QueenPanicVenomBonus ? d.SpiderlingPanicBonus : 0) + (ctx.HasRite(o.Owner, d.BroodmotherRite) ? d.BroodmotherBonusDuration : 0);
            foreach (var c in ctx.Characters)
            {
                if (c.Id == o.Id || d.IsQueen(c)) continue;
                Vector2 p; if (!ctx.TryPosition(c.Id, out p)) p = c.Position;
                if (V2.Dist(p, at) > o.Type.Single("Radius") + c.SpellCollisionRadius) continue;
                if (PestilusData.Enemy(c, o.Team))
                {
                    if (PestilusKit.Measured.QueenEndDamage) d.Damage(ctx, o, c.Id, o.Type.Single("AreaDamage"), "end");
                    d.Buff(ctx, o, c.Id, o.Type.TypeId("PanicType"), pd, "QueenPanic");
                }
                else if (PestilusData.Ally(c, o.Team) && PestilusKit.Measured.QueenEndHeal) d.Heal(ctx, o, c.Id, o.Type.Single("AreaHealing"), "end");
            }
        }
    }

    // ---------------------------------------------------------------- Swarm (shield; SwarmSingleTarget and the SwarmQueen rite)
    /// <summary>Swarm buff (Duration 2.5, or SwarmQueen ShieldDuration on the Queen): the holder gets ShieldAmount shield. When it ends (expiry or shield
    /// broken) it scatters ScatterProjectile (ShieldScatterProjectile; LesserMothProjectile with HeartOfTheSwarm) at characters within ScatterRadius.</summary>
    public sealed class SwarmScript : KitScript
    {
        readonly PestilusData d;
        public SwarmScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Swarm" }; } }
        public override string Mechanism { get { return "shield ShieldAmount on the holder; end: scatter moths at characters within ScatterRadius (HeartOfTheSwarm: LesserMothProjectile)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Target, Amount = o.Type.Single("ShieldAmount"), Duration = o.State.Float("Duration", o.Type.Single("Duration")), Cause = o.Id, Note = "Swarm" });
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!PestilusKit.Measured.SwarmScatters) return;
            if (PestilusKit.Measured.SwarmScatterNeedsRite && !ctx.HasRite(o.Owner, d.HeartOfTheSwarmRite)) return;
            if (PestilusKit.Measured.SwarmScatterOnlyWhenBroken && reason != KitRemoveReason.Broken) return;
            Vector2 at; if (!ctx.TryPosition(o.Target, out at)) return;
            var proj = ctx.HasRite(o.Owner, d.HeartOfTheSwarmRite) ? d.LesserMoth : o.Type.TypeRef("ScatterProjectile");
            if (proj == null) return;
            float r = o.Type.Single("ScatterRadius"), off = (float)Math.Sqrt(proj.Vector2("SpawnOffset").X * proj.Vector2("SpawnOffset").X + proj.Vector2("SpawnOffset").Y * proj.Vector2("SpawnOffset").Y);
            foreach (var c in ctx.Characters)
            {
                if (c.Id == o.Target || c.IsDead || d.IsQueen(c)) continue;
                Vector2 p; if (!ctx.TryPosition(c.Id, out p)) p = c.Position;
                if (V2.Dist(p, at) > r) continue;
                var dir = V2.Norm(p - at);
                d.Spawn(ctx, o, proj.Id, at + dir * off, dir, c.Id, "scatter");
            }
        }
    }

    // ---------------------------------------------------------------- Infest
    /// <summary>TravelBuff dash (Movement; MaxHits 1, Radius 0.6). Bespoke contact (measured: the dash ends early on contact): ally = InfestAllyBuff +
    /// Healing; enemy = InfestEnemyDebuff; both: InfestingBuff on Pestilus (BuffType, Duration 2) + RecastBuff (InfestRecast). InfestSecond = the exit dash
    /// (spawned when InfestingBuff ends) is plain Movement.</summary>
    public sealed class InfestScript : KitScript
    {
        readonly PestilusData d;
        public InfestScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Infest" }; } }
        public override string Mechanism { get { return "TravelBuff dash; contact: InfestingBuff + RecastBuff on Pestilus; ally InfestAllyBuff + Healing; enemy InfestEnemyDebuff"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Interrupted) return;
            float full = o.Type.Single("PreWaitTime") + o.State.Float("Duration", o.Type.Single("Duration")) + o.Type.Single("PostWaitTime");
            if (ctx.NowMillis - o.SpawnMillis >= full * 1000 - 40) return;   // ran its full course: no contact
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            CharacterView best = default(CharacterView); float bd = float.MaxValue;
            foreach (var c in ctx.Characters)
            {
                if (c.Id == o.Owner || c.IsDead || d.IsQueen(c)) continue;
                Vector2 cp; if (!ctx.TryPosition(c.Id, out cp)) cp = c.Position;
                float dist = V2.Dist(cp, p) - c.SpellCollisionRadius;
                if (dist < bd) { bd = dist; best = c; }
            }
            if (bd > o.Type.Single("Radius") + PestilusKit.Measured.InfestContactSlack) return;
            float dur = d.InfestingBuff.Single("Duration") + (ctx.HasRite(o.Owner, d.DefilerRite) ? d.DefilerBonusDuration : 0);   // measured: DefilerNew +BonusDuration on all four
            d.Buff(ctx, o, o.Owner, o.Type.TypeId("BuffType"), dur, "Infesting");
            d.Buff(ctx, o, o.Owner, d.InfestRecastBuff, dur, "InfestRecast");
            if (best.Team == o.Team) { d.Buff(ctx, o, best.Id, o.Type.TypeId("AllyBuffType"), dur, "InfestAlly"); d.Heal(ctx, o, best.Id, o.Type.Single("Healing")); }
            else d.Buff(ctx, o, best.Id, o.Type.TypeId("DebuffType"), dur, "InfestEnemy");
        }
    }

    /// <summary>InfestingBuff (Pestilus inside the host): when it ends (recast or Duration) Pestilus leaves with SecondDash (InfestSecond).</summary>
    public sealed class InfestingBuffScript : KitScript
    {
        readonly PestilusData d;
        public InfestingBuffScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "InfestingBuff" }; } }
        public override string Mechanism { get { return "end (recast or Duration): spawn SecondDash InfestSecond"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            Vector2 p; ctx.TryPosition(o.Owner, out p);
            d.Spawn(ctx, o, o.Type.TypeId("SecondDash"), p, ctx.AimOf(o.Owner) ?? new Vector2(1, 0), o.Owner, "exit");
        }
    }

    /// <summary>InfestEnemyDebuff / InfestAllyBuff: Ticks (5 over 2 s); DefilerNew rite adds Damage / Healing over the ticks (no v409 evidence of damage
    /// without it).</summary>
    public sealed class InfestTicksScript : KitScript
    {
        readonly PestilusData d;
        public InfestTicksScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "InfestEnemyDebuff", "InfestAllyBuff" }; } }
        public override string Mechanism { get { return "Ticks; DefilerNew Damage/Healing split over TickCount"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (!ctx.HasRite(o.Owner, d.DefilerRite)) return;
            // measured: the tick schedule uses the type Duration (2 s; the synced Duration carries the DefilerNew +0.5), first tick at spawn+1
            float dur = o.Type.Single("Duration"); if (PestilusKit.Measured.DefilerLongerTicks) dur += d.DefilerBonusDuration; int n = o.Type.Int("TickCount");
            int due = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            for (int i = 0; i < due; i++)
            {
                if (o.Type.Id == d.InfestEnemyDebuff.Id) d.Damage(ctx, o, o.Target, d.DefilerDamage / Math.Max(1, n), "Defiler");
                else d.Heal(ctx, o, o.Target, d.DefilerHealing / Math.Max(1, n), "Defiler");
            }
        }
    }

    // ---------------------------------------------------------------- Bloodsucker (Q)
    /// <summary>Projectile flight. Enemy hit: Damage + EnergyGain + knockback (KnockbackRules) ; ally hit: Healing and the owner pays SelfDamage.</summary>
    public sealed class BloodsuckerScript : KitScript
    {
        readonly PestilusData d;
        public BloodsuckerScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Bloodsucker" }; } }
        public override string Mechanism { get { return "Projectile flight; enemy Damage+EnergyGain+knockback; ally Healing, owner SelfDamage"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team != o.Team)
            {
                d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
                if (PestilusData.IsCharacter(ctx, target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), o.State.Vec("Direction"));
            }
            else
            {
                d.Heal(ctx, o, target.Id, o.Type.Single("Healing"));
                // measured (v409 Pestilus gate): an ally hit grants EnergyGain scaled by the healing actually done, as Moth: the effective
                // heal explains one formerly unexplained +10 energy rise; a full-health Gunner hit (210/210) gave 0
                if (PestilusKit.Measured.BloodsuckerAllyEnergy && PestilusData.IsCharacter(ctx, target))
                {
                    float e = o.Type.Single("EnergyGain"), h = o.Type.Single("Healing"); KitCharacterInfo ci;
                    if (h > 0 && ctx.TryCharacter(target.Id, out ci) && ci.MaxHealth > 0) e *= Math.Max(0, Math.Min(h, (ci.MaxRecoveryHealth > 0 ? Math.Min(ci.MaxHealth, ci.MaxRecoveryHealth) : ci.MaxHealth) - ci.Health)) / h;
                    if (e > 0) d.Energy(ctx, o, e);
                }
                if (PestilusKit.Measured.BloodsuckerSelfDamage) d.Damage(ctx, o, o.Owner, o.Type.Single("SelfDamage"), "SelfDamage");
            }
        }
    }

    // ---------------------------------------------------------------- Scarab Pack (ultimate) / Scarab bolts
    /// <summary>ScarabProjectile flight. Enemy: Damage + knockback + DebuffType (ScarabDebuff); ally: Healing + BuffType (ScarabBuff). LordOfTheFlies adds
    /// BonusDamage/BonusHealing (no v409 evidence).</summary>
    public sealed class ScarabScript : KitScript
    {
        readonly PestilusData d;
        public ScarabScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ScarabProjectile" }; } }
        public override string Mechanism { get { return "Projectile flight; enemy Damage+knockback+ScarabDebuff; ally Healing+ScarabBuff"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            bool lf = ctx.HasRite(o.Owner, d.LordOfTheFliesRite);
            if (target.Team != o.Team)
            {
                d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (lf ? d.LordBonusDamage : 0));
                if (PestilusData.IsCharacter(ctx, target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), o.State.Vec("Direction"));
                d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), 0, "ScarabDebuff");
            }
            else
            {
                d.Heal(ctx, o, target.Id, o.Type.Single("Healing") + (lf ? d.LordBonusHealing : 0));
                d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), 0, "ScarabBuff");
            }
        }
    }

    /// <summary>ScarabDebuff (Damage over 4 ticks / 4 s) and ScarabBuff (Healing): Ticks component timing.</summary>
    public sealed class ScarabTicksScript : KitScript
    {
        readonly PestilusData d;
        public ScarabTicksScript(PestilusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ScarabDebuff", "ScarabBuff" }; } }
        public override string Mechanism { get { return "Ticks: ScarabDebuff Damage, ScarabBuff Healing (measured split)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); int n = o.Type.Int("TickCount");
            int due = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), false);
            bool deb = o.Type.Id == d.ScarabDebuff.Id;
            for (int i = 0; i < due; i++)
            {
                float amt = o.Type.Single(deb ? "Damage" : "Healing"); if (!PestilusKit.Measured.ScarabTickAmountPerTick && n > 0) amt /= n;
                if (deb) d.Damage(ctx, o, o.Target, amt, "tick"); else d.Heal(ctx, o, o.Target, amt, "tick");
            }
        }
    }
}
