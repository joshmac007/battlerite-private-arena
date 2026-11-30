// Sirius (retail folder Characters\Astronomer) kit scripts on the data-driven host. Only the bespoke residue lives here; melee hit lists
// (CrescentStrike/Second/Charged: Strikes Melee), throw landing (Sunlight, LunarStrike, LesserLunarStrike: Strikes Throw), projectile flight
// (CrescentGale), dash / travel motion (PrismaticStrike, SunriseFly, CelestialSplit position curve: Movement), the Trance counter (SunriseTrance),
// buff timing and speed folds (Weaken, Slow, GradualSlow, Petrify) and the cast pipeline (charged slot, Lunatic recast window, charges) come
// from the family components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are marked "measured"
// with the gate that settles them (outputs/Data host - Sirius kit gate.json, SiriusGate.exe on the v410 recordings 261124-053721 and
// 261124-060238, the only ones with an Astronomer).
//
// Solar Energy (ChargedAbility/RageTicker on the character) is the Cast library's ChargedAbilitySpec. The kit adds the bespoke charge
// sources (CelestialCycle / LunarCharge ChargeUp per hit, SunriseFly / OrbitNew Rage) as ReduceCooldown effects on the charged ability
// (Note "ChargeProgress", Amount = seconds of RageTickTimer progress), which a host maps to AbilitySystem.AddChargedProgress.
//
// Install: SiriusKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Sirius
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name.</summary>
    public sealed class SiriusData
    {
        public readonly RetailCatalog Cat;
        public readonly int Knockback = 39, Slow = 37;
        public readonly int ChargedAbility, CrescentStrikeAbility, AstralBuff, AstralSelfBuff, SunbathBuff, SunlightAreaSpell, Petrify, RecastBuff,
            LunarStrikeAbility, CelestialSplitAbility, SunlightAbility;
        public readonly float RageTickTime;
        // rites
        public readonly int GravityRite, CosmicReachRite, LunaticRite, CelestialCycleRite, SunwellRite, LunarChargeRite, MoonStoneRite, MoonlightRite, OrbitRite,
            SarosSlashRite, SarosCycleRite, LethalSlashRite, CripplingSlashRite, DebilitatingSlashRite, SunBathRite, RadianceRite, IlluminationRite, SunScreenRite, DaybreakRite;
        public readonly float GravitySlowFactor, GravitySlowDuration, CosmicBonusDamage, CelestialChargeUp, LunarChargeUp, SunwellHealing, SunwellReduction,
            MoonStoneBonus, MoonStoneReduction, OrbitRage, SarosBonusDamage, SarosSlashFactor, SarosCycleFactor, LethalBonus, CripplingDuration, DebilitatingDuration,
            DebilitatingFactor, RadianceSelfHealing, SunScreenShield, LunaticDuration;
        public readonly int GravitySlowType, CripplingBuff, IlluminationBuff, SunScreenBuff, MoonlightBuff, SunwellAbility;

        public SiriusData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(@"Characters\Astronomer", StringComparison.Ordinal)) ?? cat.Find(n);
            var ch = T("Astronomer"); ChargedAbility = ch.TypeId("ChargedAbilityType"); RageTickTime = ch.Single("RageTickTime", 8);
            CrescentStrikeAbility = T("CrescentStrikeAbility").Id; LunarStrikeAbility = T("LunarStrikeAbility").Id; CelestialSplitAbility = T("CelestialSplitAbility").Id;
            SunlightAbility = T("SunlightAbility").Id;
            var beam = T("AstralBeamBuff"); AstralBuff = beam.TypeId("AstralBuff"); AstralSelfBuff = beam.TypeId("AstralSelfBuff");
            SunbathBuff = T("SunbathBuff").Id; SunlightAreaSpell = T("SunbathBuff").TypeId("SpellType"); Petrify = T("LunarStrike").TypeId("DebuffType");
            var gr = T("GravityUpgrade"); GravityRite = gr.Id; GravitySlowType = gr.TypeId("BuffType"); GravitySlowFactor = gr.Single("SlowFactor"); GravitySlowDuration = gr.Single("SlowDuration");
            var cr = T("CosmicReachUpgrade"); CosmicReachRite = cr.Id; CosmicBonusDamage = cr.Single("BonusDamage");
            var lu = T("LunaticUpgrade"); LunaticRite = lu.Id; RecastBuff = lu.TypeId("LunaticRecastBuff"); LunaticDuration = lu.Single("LunaticRecastDuration");
            var cc = T("CelestialCycleUpgrade"); CelestialCycleRite = cc.Id; CelestialChargeUp = cc.Single("ChargeUp");
            var sw = T("SunwellUpgrade"); SunwellRite = sw.Id; SunwellHealing = sw.Single("SunwellHealing"); SunwellReduction = sw.Single("SunwellCooldownReduction"); SunwellAbility = sw.TypeId("SunwellAbility");
            var lc = T("LunarChargeUpgrade"); LunarChargeRite = lc.Id; LunarChargeUp = lc.Single("ChargeUp");
            var ms = T("MoonStoneUpgrade"); MoonStoneRite = ms.Id; MoonStoneBonus = ms.Single("BonusDuration"); MoonStoneReduction = ms.Single("CooldownReduction");
            var ml = T("MoonlightUpgrade"); MoonlightRite = ml.Id; MoonlightBuff = ml.TypeId("BuffType");
            var ob = T("OrbitNewUpgrade"); OrbitRite = ob.Id; OrbitRage = ob.Int("Rage");
            var ss = T("SarosSlashUpgrade"); SarosSlashRite = ss.Id; SarosBonusDamage = ss.Single("BonusDamage"); SarosSlashFactor = ss.Single("SarosSlashFactor");
            var sc = T("SarosCycleUpgrade"); SarosCycleRite = sc.Id; SarosCycleFactor = sc.Single("SarosCycleFactor");
            var ls = T("LethalSlashUpgrade"); LethalSlashRite = ls.Id; LethalBonus = ls.Single("DamageBonus");
            var cs = T("CripplingSlashUpgrade"); CripplingSlashRite = cs.Id; CripplingBuff = cs.TypeId("BuffType"); CripplingDuration = cs.Single("BuffDuration");
            var ds = T("DebilitatingSlashUpgrade"); DebilitatingSlashRite = ds.Id; DebilitatingDuration = ds.Single("BuffDuration"); DebilitatingFactor = ds.Single("WeakenFactor");
            SunBathRite = T("SunBathUpgrade").Id;
            var ra = T("RadianceUpgrade"); RadianceRite = ra.Id; RadianceSelfHealing = ra.Single("SelfHealing");
            var il = T("IlluminationUpgrade"); IlluminationRite = il.Id; IlluminationBuff = il.TypeId("BuffType");
            var su = T("SunScreenUpgrade"); SunScreenRite = su.Id; SunScreenBuff = su.TypeId("BuffType"); SunScreenShield = su.Single("ShieldValue");
            DaybreakRite = T("DaybreakUpgrade").Id;
        }

        /// <summary>Champion (Character template) as opposed to Living objects (totems, RiteOfBonesObject).</summary>
        public bool IsChampion(CharacterView c) { RetailType t; return c.TypeId != 0 && Cat.TryGet(c.TypeId, out t) && t.Is("Character"); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead && !c.IsUnHitable; }

        public static void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Energy(IKitContext ctx, KitObject o, float amount, string note = null)
        { if (amount != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id, Note = note }); }
        public static void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration = 0, string note = null, float amount = 0)
        { if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Unbuff(IKitContext ctx, KitObject o, EntityId target, int type, string note = null)
        { ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = type, Cause = o.Id, Note = note }); }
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
        /// <summary>Solar Energy progress: RageTickTimer advances by <paramref name="seconds"/> (AbilitySystem.AddChargedProgress).</summary>
        public void ChargeProgress(IKitContext ctx, KitObject o, float seconds, string note)
        {
            if (seconds <= 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Source = o.Owner, Target = o.Owner, TypeId = ChargedAbility, Amount = seconds, Cause = o.Id, Note = "ChargeProgress:" + note });
        }
        public static Vector2 Pos(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }
    }

    public static class SiriusKit
    {
        public static SiriusData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears the per-target ledgers so state never leaks between matches/drills that reuse entity ids. Replay gates never call it.</summary>
        public static void Reset() { AstralBeamScript.InBeam.Clear(); }

        /// <summary>Measured switches (settled by SiriusGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Hit EnergyGain only for champion targets (Living objects take damage only; Lucie/Thorn kit finding).</summary>
            public static bool EnergyOnlyChampions = true;
            /// <summary>Sunlight EnergyGain once per landing that heals someone (false: once per healed character).</summary>
            public static bool SunlightEnergyOnce = true;
            /// <summary>Sunlight gives its EnergyGain only when it heals an ally other than the owner.</summary>
            public static bool SunlightEnergyNeedsAlly = false;
            /// <summary>LunarStrike EnergyGain once per landing that petrifies someone (false: per petrified champion).</summary>
            public static bool LunarEnergyOnce = false;
            /// <summary>Celestial Split resolves around the owner's post-move pose (true) or the synced TargetPosition (false).</summary>
            public static bool SplitAtOwner = false;
            /// <summary>Celestial Split applies its BuffType Knockback to enemies (measured: 0/60 recorded, so off).</summary>
            public static bool SplitKnockback = false;
            /// <summary>Sunlight heals one primary target (nearest ally centre to TargetPosition within Radius + body) instead of every ally inside
            /// (measured: Support rises by one heal when two allies are inside).</summary>
            public static bool SunlightSingleTarget = true;
            /// <summary>Sunlight EnergyGain scales with the effective heal: EnergyGain * healed / Healing (as Lucie's HealingPotion).</summary>
            public static bool SunlightEnergyScalesWithHeal = true;
            /// <summary>Celestial Split heals allies other than the owner only.</summary>
            public static bool SplitHealsOthersOnly = true;
            /// <summary>Celestial Split EnergyGain per enemy hit (false: once).</summary>
            public static bool SplitEnergyPerHit = true;
            /// <summary>Prismatic Strike impact on the first tick with age + frame >= ImpactDelay (Ticks look-ahead) instead of age >= ImpactDelay.</summary>
            public static bool PrismaticLookAhead = false;
            /// <summary>Astral Beam (measured): AstralBuff ticks use TickOnImpact spacing k*Duration/(TickCount-1) = 0.263 s (Gravity Slow spawns at
            /// buff age 34, 238, 509, 781, 1052, 1289, 1560 ms) instead of (k+1)*Duration/TickCount.</summary>
            public static bool AstralTickOnImpact = true;
            /// <summary>Astral Beam: a final damage/slow tick on the AstralBuff removal tick (measured: a Gravity Slow spawns on every exit tick).</summary>
            public static bool AstralFinalTick = true;
            /// <summary>The final (exit) tick measures elapsed time up to the previous world tick (measured: exit damage is one frame short, 6.8 = 8.16 - 1.36),
            /// and the regular tick is skipped on the exit tick.</summary>
            public static bool AstralFinalTickPrevFrame = true;
            /// <summary>AstralSelfBuff heals the owner SelfHealing/TickCount per period only while the beam has at least one AstralBuff live.</summary>
            public static bool SelfHealNeedsTarget = true;
            /// <summary>Astral Beam hit test after the tick's motion (post-move poses) instead of pre-move (measured: pre-move entries 37/40, exits 18/29; post-move 35/43, 5/32).</summary>
            public static bool BeamTestPostMove = false;
            /// <summary>Astral Beam (oracle-findings 6, retail Beam Update): the line starts at the owner's position as updated this frame (owner moved
            /// before the line test, script order) while targets keep their pre-move poses. Requires BeamTestPostMove false.</summary>
            public static bool BeamOwnerPostMove = false;
            /// <summary>Astral Beam (oracle-findings 6): turn the synced Direction one step toward the owner's aim (RotateTowards, frame x
            /// ChannelRotationSpeed) before the line test, for hosts/replays whose Direction is the pre-rotation value of the frame.</summary>
            public static bool BeamRotateAhead = false;
            /// <summary>Astral Beam: no hit test on the beam's spawn tick (measured: first AstralBuff spawns on beam spawn + 1).</summary>
            public static bool BeamSkipsSpawnTick = true;
            /// <summary>Astral Beam: scale of the target SpellCollisionRadius added to the line half width Radius.</summary>
            public static float BeamBodyScale = 1;
            /// <summary>Astral Beam exit test for characters already holding AstralBuff: body radius scale and half-width scale.</summary>
            public static float BeamExitBodyScale = 1, BeamExitRadiusScale = 1;
            /// <summary>Sunlight energy rounding of EnergyGain * healed / Healing: 0 floor, 1 round, 2 ceiling.</summary>
            public static float SunlightEnergyRounding = 0;
            /// <summary>Astral Beam energy: InitialEnergyCost on spawn, then EnergyCost * frame / Duration per tick (EnergyPaid capped).</summary>
            public static bool BeamDrainPerFrame = true;
            /// <summary>Sunrise: SunriseFly Rage gain is applied at the fly spawn (true) or its removal (false).</summary>
            public static bool SunriseRageOnSpawn = true;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new SiriusData(cat);
            Scripts.AddRange(new KitScript[] {
                new CrescentStrikeScript(Data), new CrescentStrikeChargedScript(Data), new CrescentGaleScript(Data),
                new SunlightScript(Data), new SunlightAreaSpellScript(Data), new LunarStrikeScript(Data), new CelestialSplitScript(Data),
                new AstralBeamScript(Data), new AstralBuffScript(Data), new AstralSelfBuffScript(Data),
                new PrismaticStrikeChannelScript(Data), new SunriseTranceScript(Data), new SunriseFlyScript(Data), new SunScreenBuffScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    static class Ticks
    {
        /// <summary>Retail Ticks component (Effects B7, as the Ashka/Lucie kits): TickOnImpact k*D/(n-1) else (k+1)*D/n; a tick fires on the
        /// world tick where age + frame >= its time (one-frame look-ahead).</summary>
        public static int Due(KitObject o, IKitContext ctx, float duration, int count, bool onImpact, bool lookAhead = true, string key = "ticks")
        {
            if (count <= 0) return 0;
            int done = o.Get(key, 0), fired = 0;
            float look = (ctx.NowMillis - o.SpawnMillis + (lookAhead ? ctx.FrameMillis : 0)) / 1000f;
            while (done < count)
            {
                float at = onImpact ? (count <= 1 ? 0 : done * duration / (count - 1)) : (done + 1) * duration / count;
                if (look < at - 0.0005f) break;
                done++; fired++;
            }
            o.Scratch[key] = done;
            return fired;
        }
    }

    // ---------------------------------------------------------------- Crescent Strike (M1 chain)
    /// <summary>Melee hit lists are the Strikes Melee component. Hit: Damage + EnergyGain (vocabulary).</summary>
    public sealed class CrescentStrikeScript : KitScript
    {
        readonly SiriusData d;
        public CrescentStrikeScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CrescentStrike", "CrescentStrikeSecond" }; } }
        public override string Mechanism { get { return "Melee component hit list; hit: Damage + EnergyGain (vocabulary)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var v = HitVocabulary.From(o.Type);
            SiriusData.Damage(ctx, o, target.Id, v.Damage);
            if (!SiriusKit.Measured.EnergyOnlyChampions || d.IsChampion(target)) SiriusData.Energy(ctx, o, v.EnergyGain);
        }
    }

    /// <summary>Charged slash (Solar Energy): Melee component hit list. Hit: Damage (+LethalSlash DamageBonus, +SarosSlash BonusDamage), EnergyGain,
    /// WeakenType for WeakenDuration (+DebilitatingSlash BuffDuration) with WeakenFactor (+DebilitatingSlash WeakenFactor), CripplingSlash BuffType
    /// for BuffDuration. SunBath: SunbathBuff on the owner at the swing. The Rage spend is the Cast ChargedAbility component.</summary>
    public sealed class CrescentStrikeChargedScript : KitScript
    {
        readonly SiriusData d;
        public CrescentStrikeChargedScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CrescentStrikeCharged" }; } }
        public override string Mechanism { get { return "Melee component hit list; hit: Damage 24 (+Lethal/Saros), EnergyGain, Weaken 3 s x0.5 (+Debilitating), CripplingSlash; SunBath buff (rites unverified)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        { if (ctx.HasRite(o.Owner, d.SunBathRite)) SiriusData.Buff(ctx, o, o.Owner, d.SunbathBuff, 0, "SunBath (unverified)"); }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var v = HitVocabulary.From(o.Type);
            float dmg = v.Damage + (ctx.HasRite(o.Owner, d.LethalSlashRite) ? d.LethalBonus : 0) + (ctx.HasRite(o.Owner, d.SarosSlashRite) ? d.SarosBonusDamage : 0);
            SiriusData.Damage(ctx, o, target.Id, dmg);
            if (SiriusKit.Measured.EnergyOnlyChampions && !d.IsChampion(target)) return;
            SiriusData.Energy(ctx, o, v.EnergyGain);
            bool deb = ctx.HasRite(o.Owner, d.DebilitatingSlashRite);
            SiriusData.Buff(ctx, o, target.Id, o.Type.TypeId("WeakenType"), o.Type.Single("WeakenDuration") + (deb ? d.DebilitatingDuration : 0), "Weaken",
                o.Type.Single("WeakenFactor") + (deb ? d.DebilitatingFactor : 0));
            if (ctx.HasRite(o.Owner, d.CripplingSlashRite)) SiriusData.Buff(ctx, o, target.Id, d.CripplingBuff, d.CripplingDuration, "CripplingSlash (unverified)");
        }
    }

    /// <summary>EX Crescent Gale: generic Projectile flight; hit: Damage + Slow (SlowFactor/SlowDuration) from the vocabulary.</summary>
    public sealed class CrescentGaleScript : KitScript
    {
        readonly SiriusData d;
        public CrescentGaleScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CrescentGale" }; } }
        public override string Mechanism { get { return "Projectile component flight; hit: Damage 24 + Slow 0.3/2.2 s (vocabulary)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            HitVocabulary.From(o.Type).Emit(ctx, o, target, o.State.Vec("Direction"));
        }
    }

    // ---------------------------------------------------------------- Sunlight (M2 heal throw, charges)
    /// <summary>Throw landing (Strikes, TimeUntilHit 0.25, ThrowDestroyCollision stops it on a character). Bespoke on landing at TargetPosition:
    /// self and allies within Radius + SpellCollisionRadius get Healing (Strikes T8/T10); owner EnergyGain once (measured); Radiance
    /// SelfHealing when an ally other than the owner is healed (unverified); SunbathBuff on the owner turns the landing into SunlightAreaSpell
    /// (SunBath rite, unverified). The charge refund on hit is the Cast CooldownBooster (SunlightCooldownBooster 0.8 s).</summary>
    public sealed class SunlightScript : KitScript
    {
        readonly SiriusData d;
        public SunlightScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Sunlight", "SunlightSunbath1", "SunlightSunbath2" }; } }
        public override string Mechanism { get { return "Throw landing; self+allies within Radius+body: Healing 14 (Sunbath 14/6), owner EnergyGain 6 once; Radiance/SunBath hooks (unverified)"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius"); float heal = o.Type.Single("Healing");
            int healed = 0; bool other = false;
            var inside = ctx.Characters.Where(c => SiriusData.Ally(c, o.Team) && V2.Dist(c.Position, at) <= r + c.SpellCollisionRadius)   // Strikes T8: pre-move poses
                .OrderBy(c => V2.Dist(c.Position, at)).ToList();
            if (SiriusKit.Measured.SunlightSingleTarget && inside.Count > 1) inside.RemoveRange(1, inside.Count - 1);   // PrimaryTarget
            foreach (var c in inside)
            {
                SiriusData.Heal(ctx, o, c.Id, heal, "Sunlight");
                healed++; if (c.Id != o.Owner) other = true;
            }
            float eg = o.Type.Single("EnergyGain");
            if (healed > 0 && eg > 0 && (!SiriusKit.Measured.SunlightEnergyNeedsAlly || other))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = SiriusKit.Measured.SunlightEnergyOnce ? eg : eg * healed, Cause = o.Id,
                    Duration = SiriusKit.Measured.SunlightEnergyScalesWithHeal ? heal : 0, Note = SiriusKit.Measured.SunlightEnergyScalesWithHeal ? "ScaleByHealed" : null });
            if (other && ctx.HasRite(o.Owner, d.RadianceRite)) SiriusData.Heal(ctx, o, o.Owner, d.RadianceSelfHealing, "Radiance (unverified)");
            if (!o.Type.Bool("IsSunbathSpell") && ctx.BuffsOn(o.Owner).Any(b => b.TypeId == d.SunbathBuff))
            {
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.SunlightAreaSpell, Position = at, Cause = o.Id, Note = "SunBath (unverified)" });
                SiriusData.Unbuff(ctx, o, o.Owner, d.SunbathBuff, "SunBath consumed (unverified)");
            }
        }
    }

    /// <summary>SunBath area (no v410 evidence): Ticks (TickCount 1 over Duration 0.5): spawns SpellType1 (SunlightSunbath1, Healing 14) at its centre
    /// and SpellType2 (SunlightSunbath2, Healing 6) as the follow-up (assumed from the constants).</summary>
    public sealed class SunlightAreaSpellScript : KitScript
    {
        readonly SiriusData d;
        public SunlightAreaSpellScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SunlightAreaSpell" }; } }
        public override string Mechanism { get { return "Ticks area: SpellType1/SpellType2 Sunbath heal throws at its centre (unverified)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (Ticks.Due(o, ctx, o.Type.Single("Duration"), o.Type.Int("TickCount"), o.Type.Bool("TickOnImpact")) == 0) return;
            var at = o.State.Vec("Position");
            foreach (var n in new[] { "SpellType1", "SpellType2" })
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = o.Type.TypeId(n), Position = at, Cause = o.Id, Note = "SunBath (unverified)" });
        }
    }

    // ---------------------------------------------------------------- Lunar Strike (+ Lunatic recast LesserLunarStrike)
    /// <summary>Throw landing (Strikes, TimeUntilHit 0.9). Bespoke on landing: enemies within Radius + SpellCollisionRadius get DebuffType (LunarStrikePetrify)
    /// for DebuffDuration (+MoonStone BonusDuration) and a ShieldAmount shield (the petrify ends when it breaks: removal -194620140); owner
    /// EnergyGain per petrified champion; LunarCharge ChargeUp progress per hit (unverified). Lunatic: the cast spawns RecastBuff on the owner
    /// (RecastAbility LesserLunarStrikeAbility, LunaticRecastDuration; Cast RecastSpec) - predicted here so the gate scores the rite.</summary>
    public sealed class LunarStrikeScript : KitScript
    {
        readonly SiriusData d;
        public LunarStrikeScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "LunarStrike", "LesserLunarStrike" }; } }
        public override string Mechanism { get { return "Throw landing; enemies in Radius+body: Petrify DebuffDuration + Shield 20, EnergyGain; Lunatic RecastBuff on cast; MoonStone/LunarCharge hooks"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.Type.Name == "LunarStrike" && ctx.HasRite(o.Owner, d.LunaticRite)) SiriusData.Buff(ctx, o, o.Owner, d.RecastBuff, d.LunaticDuration, "Lunatic");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            float dur = o.Type.Single("DebuffDuration") + (ctx.HasRite(o.Owner, d.MoonStoneRite) ? d.MoonStoneBonus : 0);
            int hits = 0;
            foreach (var c in ctx.Characters)
            {
                if (!SiriusData.Enemy(c, o.Team) || V2.Dist(c.Position, at) > r + c.SpellCollisionRadius) continue;
                // measured: Living objects (RiteOfBonesObject) are not petrified; a target already petrified by this owner (MaxPerOwnerOnTarget 1) gets
                // nothing (no new petrify, shield or energy)
                if (!d.IsChampion(c) || ctx.BuffsOn(c.Id).Any(b => b.TypeId == o.Type.TypeId("DebuffType") && b.Owner == o.Owner)) continue;
                SiriusData.Buff(ctx, o, c.Id, o.Type.TypeId("DebuffType"), dur);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = c.Id, Amount = o.Type.Single("ShieldAmount"), Duration = dur, Cause = o.Id, Note = "petrify shield" });
                if (SiriusKit.Measured.EnergyOnlyChampions && !d.IsChampion(c)) continue;
                hits++;
            }
            if (hits > 0) SiriusData.Energy(ctx, o, o.Type.Single("EnergyGain") * (SiriusKit.Measured.LunarEnergyOnce ? 1 : hits));
            if (hits > 0 && ctx.HasRite(o.Owner, d.LunarChargeRite)) d.ChargeProgress(ctx, o, d.LunarChargeUp * d.RageTickTime * hits, "LunarCharge (unverified)");
        }
    }

    // ---------------------------------------------------------------- Celestial Split / Extended (CosmicReach) / Celestial Rift (EX)
    /// <summary>Buff on the owner that moves him along PositionCurve from StartPosition to TargetPosition (Movement). Bespoke on arrival (removal): enemies
    /// within Radius + body of the landing take Damage (+CosmicReach BonusDamage on the Extended variant) and BuffType Knockback (KnockbackRange/Duration)
    /// from the centre, owner EnergyGain per hit; allies get HealAmount (+Sunwell SunwellHealing); Sunwell shortens SunwellAbility by
    /// SunwellCooldownReduction per hit; OrbitNew gives Rage (unverified).</summary>
    public sealed class CelestialSplitScript : KitScript
    {
        readonly SiriusData d;
        public CelestialSplitScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "CelestialSplit", "ExtendedCelestialSplit", "CelestialRift" }; } }
        public override string Mechanism { get { return "Travel buff (Movement curve); arrival: enemies Radius 2.2: Damage 10 (+CosmicReach 6) + Knockback 0.7, allies HealAmount 10 (+Sunwell 8), EnergyGain; Sunwell CD -4 per hit"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted") return;
            // When OneWayTrip is False (landing outside the playable map), Sirius bounces back to StartPosition and arrival damage/heal
            // resolves around StartPosition (v409: 7/7 observed hits at SP, 2/2 non-hits at TP).
            Vector2 at;
            if (!SiriusKit.Measured.SplitAtOwner || !ctx.TryPosition(o.Owner, out at))
                at = o.State.Bool("OneWayTrip", true) ? o.State.Vec("TargetPosition") : o.State.Vec("StartPosition");
            float r = o.Type.Single("Radius");
            bool cosmic = o.Type.Name == "ExtendedCelestialSplit" && ctx.HasRite(o.Owner, d.CosmicReachRite);
            bool sunwell = ctx.HasRite(o.Owner, d.SunwellRite);
            var kb = HitVocabulary.From(o.Type); int kbType = o.Type.TypeId("BuffType", d.Knockback);
            int enemies = 0;
            foreach (var c in ctx.Characters)
            {
                if (c.IsDead || c.IsUnHitable) continue;
                var p = SiriusData.Pos(ctx, c);
                if (V2.Dist(p, at) > r + c.SpellCollisionRadius) continue;
                if (c.Team != o.Team)
                {
                    SiriusData.Damage(ctx, o, c.Id, o.Type.Single("Damage") + (cosmic ? d.CosmicBonusDamage : 0));
                    var push = p - at; if (V2.Len(push) < 1e-3f) push = o.State.Vec("TargetPosition") - o.State.Vec("StartPosition");
                    if (SiriusKit.Measured.SplitKnockback) SiriusData.Knock(ctx, o, new CharacterView { Id = c.Id, Team = c.Team, Position = p, SpellCollisionRadius = c.SpellCollisionRadius }, push, kbType, kb.KnockbackRange, kb.KnockbackDuration);
                    if (SiriusKit.Measured.EnergyOnlyChampions && !d.IsChampion(c)) continue;
                    enemies++;
                }
                else if (c.Id != o.Owner || !SiriusKit.Measured.SplitHealsOthersOnly)
                    SiriusData.Heal(ctx, o, c.Id, o.Type.Single("HealAmount") + (sunwell ? d.SunwellHealing : 0), "split");
            }
            if (enemies > 0) SiriusData.Energy(ctx, o, o.Type.Single("EnergyGain") * (SiriusKit.Measured.SplitEnergyPerHit ? enemies : 1));
            if (sunwell && enemies > 0)
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Source = o.Owner, Target = o.Owner, TypeId = d.SunwellAbility, Amount = d.SunwellReduction, Cause = o.Id, Note = "Sunwell" });
            if (enemies > 0 && ctx.HasRite(o.Owner, d.OrbitRite)) d.ChargeProgress(ctx, o, d.OrbitRage * d.RageTickTime, "OrbitNew (unverified)");
        }
    }

    // ---------------------------------------------------------------- Astral Beam (ultimate channel)
    /// <summary>Beam channel buff on the owner (Strikes A8: removal at Duration 2.5, Direction re-sent each tick). Bespoke: energy InitialEnergyCost on
    /// spawn then EnergyCost over Duration (AstralBeamAbility.SubtractEnergy False); AstralSelfBuff on the owner at spawn; every tick characters
    /// (enemies, allies when IncludeAllies; not the owner) whose body touches the thick line owner -> owner + Direction*Length (half width Radius)
    /// get AstralBuff; it is removed when they leave the line or the beam ends.</summary>
    public sealed class AstralBeamScript : KitScript
    {
        readonly SiriusData d;
        internal static readonly Dictionary<EntityId, HashSet<EntityId>> InBeam = new Dictionary<EntityId, HashSet<EntityId>>();
        public AstralBeamScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AstralBeamBuff" }; } }
        public override string Mechanism { get { return "Beam channel: energy 25 + 75 over 2.5 s; AstralSelfBuff on owner; line Length 10 x Radius 0.4: AstralBuff on touched characters, removed on exit"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            SiriusData.Energy(ctx, o, -o.Type.Single("InitialEnergyCost"), "beam initial cost");
            SiriusData.Buff(ctx, o, o.Owner, o.Type.TypeId("AstralSelfBuff"));
            InBeam[o.Owner] = new HashSet<EntityId>();
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            float dur = o.Type.Single("Duration"), cost = o.Type.Single("EnergyCost");
            if (SiriusKit.Measured.BeamDrainPerFrame && ctx.NowMillis > o.SpawnMillis)
            {
                float paid = o.Get("paid", 0f), step = Math.Min(cost - paid, cost * ctx.FrameMillis / 1000f / dur);
                if (step > 0) { o.Scratch["paid"] = paid + step; SiriusData.Energy(ctx, o, -step, "beam drain"); }
            }
            if (SiriusKit.Measured.BeamTestPostMove) return;
            if (SiriusKit.Measured.BeamOwnerPostMove)
            {   // remember the targets' pre-move poses; the test runs in OnMoved with the owner's updated position
                var pre = new Dictionary<EntityId, Vector2>(); foreach (var c in ctx.Characters) pre[c.Id] = SiriusData.Pos(ctx, c);
                o.Scratch["prePoses"] = pre; o.Scratch["preTick"] = ctx.NowMillis;
                return;
            }
            HitTest(ctx, o);
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (SiriusKit.Measured.BeamTestPostMove) HitTest(ctx, o);
            else if (SiriusKit.Measured.BeamOwnerPostMove && o.Get("preTick", -1) == ctx.NowMillis) HitTest(ctx, o, o.Get<Dictionary<EntityId, Vector2>>("prePoses", null));
        }
        void HitTest(IKitContext ctx, KitObject o, Dictionary<EntityId, Vector2> targetPoses = null)
        {
            if (o.Get("done", false) || (SiriusKit.Measured.BeamSkipsSpawnTick && ctx.NowMillis <= o.SpawnMillis)) return;
            Vector2 op; if (!ctx.TryPosition(o.Owner, out op)) return;
            var dir = V2.Norm(o.State.Vec("Direction")); if (V2.Len(dir) < 0.5f) return;
            if (SiriusKit.Measured.BeamRotateAhead) { var aim = ctx.AimOf(o.Owner); if (aim.HasValue && V2.Len(aim.Value) > 1e-3f) dir = RotateTowards(dir, V2.Norm(aim.Value), ctx.FrameMillis / 1000f * o.Type.Single("ChannelRotationSpeed", 1.35f)); }
            float len = o.Type.Single("Length"), rad = o.Type.Single("Radius", 0.4f); bool allies = o.Type.Bool("IncludeAllies");
            var set = InBeam.ContainsKey(o.Owner) ? InBeam[o.Owner] : (InBeam[o.Owner] = new HashSet<EntityId>());
            var now = new HashSet<EntityId>();
            foreach (var c in ctx.Characters)
            {
                if (c.Id == o.Owner || c.IsDead || c.IsUnHitable || (c.Team == o.Team && !allies)) continue;
                float scale = set.Contains(c.Id) ? SiriusKit.Measured.BeamExitBodyScale : SiriusKit.Measured.BeamBodyScale;   // live targets: exit test
                Vector2 tp; if (targetPoses == null || !targetPoses.TryGetValue(c.Id, out tp)) tp = SiriusData.Pos(ctx, c);
                if (RetailGeometry.ThickLine(tp, c.SpellCollisionRadius * scale, op, op + dir * len, rad * (set.Contains(c.Id) ? SiriusKit.Measured.BeamExitRadiusScale : 1), true)) now.Add(c.Id);
            }
            foreach (var id in now) if (!set.Contains(id)) SiriusData.Buff(ctx, o, id, o.Type.TypeId("AstralBuff"), 0, "beam enter");
            foreach (var id in set) if (!now.Contains(id)) SiriusData.Unbuff(ctx, o, id, o.Type.TypeId("AstralBuff"), "beam exit");
            set.Clear(); foreach (var id in now) set.Add(id);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { InBeam.Remove(o.Owner); }
        /// <summary>MathHelper.RotateTowards: turn a toward b by at most maxRad (snaps when within it).</summary>
        static Vector2 RotateTowards(Vector2 a, Vector2 b, float maxRad)
        {
            double aa = Math.Atan2(a.Y, a.X), ab = Math.Atan2(b.Y, b.X), d = ab - aa;
            while (d > Math.PI) d -= 2 * Math.PI; while (d < -Math.PI) d += 2 * Math.PI;
            if (Math.Abs(d) <= maxRad) return b;
            double r = aa + Math.Sign(d) * maxRad; return new Vector2((float)Math.Cos(r), (float)Math.Sin(r));
        }
    }

    /// <summary>AstralBuff (DestroyAfterDuration False; lives while the beam touches the target). Measured schedule: Ticks with TickOnImpact semantics
    /// (tick k at k*Duration/(TickCount-1) = k*0.263 s, one-frame look-ahead, the k=0 tick on spawn+1) plus a final tick on the removal (beam exit);
    /// each tick: enemy -> Damage per second x (now - LastDamageTime) and Gravity Slow (SlowFactor, SlowDuration); ally -> Healing per second x elapsed
    /// (1.3 = 40 x 0.034, 8.2 = 40 x 0.204, 10.8 = 40 x 0.271).</summary>
    public sealed class AstralBuffScript : KitScript
    {
        readonly SiriusData d;
        public AstralBuffScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AstralBuff" }; } }
        public override string Mechanism { get { return "Ticks k*5/19 s (look-ahead, first on spawn+1) + final tick on exit: enemy Damage 40/s x elapsed + Gravity Slow 0.35/0.5 s, ally Healing 40/s x elapsed"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (ctx.NowMillis <= o.SpawnMillis || o.Get("done", false)) return;
            int n = o.Type.Int("TickCount");
            if (Ticks.Due(o, ctx, o.Type.Single("Duration"), n, SiriusKit.Measured.AstralTickOnImpact) == 0) return;
            HashSet<EntityId> set;   // the beam already saw the exit this tick: the removal applies the final tick
            if (SiriusKit.Measured.AstralFinalTickPrevFrame && AstralBeamScript.InBeam.TryGetValue(o.Owner, out set) && !set.Contains(o.Target)) return;
            Apply(ctx, o, 0);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (SiriusKit.Measured.AstralFinalTick && ctx.NowMillis > o.Get("last", o.SpawnMillis))
                Apply(ctx, o, SiriusKit.Measured.AstralFinalTickPrevFrame ? ctx.FrameMillis : 0);
        }
        void Apply(IKitContext ctx, KitObject o, int back)
        {
            int last = o.Get("last", o.SpawnMillis); o.Scratch["last"] = ctx.NowMillis;
            float dt = Math.Max(0, ctx.NowMillis - back - last) / 1000f;
            bool enemy = o.Target != o.Owner && !IsAlly(ctx, o);
            if (enemy)
            {
                SiriusData.Damage(ctx, o, o.Target, o.Type.Single("Damage") * dt, "astral");
                if (ctx.HasRite(o.Owner, d.GravityRite)) SiriusData.Buff(ctx, o, o.Target, d.GravitySlowType, d.GravitySlowDuration, "Slow", d.GravitySlowFactor);
            }
            else SiriusData.Heal(ctx, o, o.Target, o.Type.Single("Healing") * dt, "astral");
        }
        static bool IsAlly(IKitContext ctx, KitObject o) { foreach (var c in ctx.Characters) if (c.Id == o.Target) return c.Team == o.Team; return false; }
    }

    /// <summary>AstralSelfBuff on the owner: the same Ticks schedule as AstralBuff (k*Duration/(TickCount-1), look-ahead, first on spawn+1); each tick while
    /// the beam touches someone heals the owner SelfHealing per second x (now - LastSelfHealTime).</summary>
    public sealed class AstralSelfBuffScript : KitScript
    {
        readonly SiriusData d;
        public AstralSelfBuffScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AstralSelfBuff" }; } }
        public override string Mechanism { get { return "Ticks k*5/19 s while the beam touches a character: owner heal SelfHealing 20/s x elapsed"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (ctx.NowMillis <= o.SpawnMillis) return;
            if (Ticks.Due(o, ctx, o.Type.Single("Duration"), o.Type.Int("TickCount"), SiriusKit.Measured.AstralTickOnImpact) == 0) return;
            int last = o.Get("last", o.SpawnMillis); o.Scratch["last"] = ctx.NowMillis;
            HashSet<EntityId> set;
            if (SiriusKit.Measured.SelfHealNeedsTarget && (!AstralBeamScript.InBeam.TryGetValue(o.Owner, out set) || set.Count == 0)) return;
            SiriusData.Heal(ctx, o, o.Owner, o.Type.Single("SelfHealing") * (ctx.NowMillis - last) / 1000f, "astral self");
        }
    }

    // ---------------------------------------------------------------- Prismatic Strike (EX dash) channel
    /// <summary>PrismaticStrikeChannel (after the Dash; Movement): at ImpactDelay enemies in the cone Radius 2.4 / Angle 90 along Direction from the owner take
    /// Damage 18, BuffType GradualSlow for BuffDuration and Knockback (KnockbackRange/Duration) owner -> target; CelestialCycle: ChargeUp * RageTickTime
    /// Solar Energy progress per champion hit (cast spec R8: +4 s per hit).</summary>
    public sealed class PrismaticStrikeChannelScript : KitScript
    {
        readonly SiriusData d;
        public PrismaticStrikeChannelScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PrismaticStrikeChannel" }; } }
        public override string Mechanism { get { return "Channel: at ImpactDelay 0.2 s cone 2.4/90 deg: Damage 18 + GradualSlow 1 s + Knockback 0.5/0.15; CelestialCycle +4 s Solar Energy per champion hit"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("struck", false)) return;
            float age = (ctx.NowMillis - o.SpawnMillis + (SiriusKit.Measured.PrismaticLookAhead ? ctx.FrameMillis : 0)) / 1000f;
            if (age < o.Type.Single("ImpactDelay") - 0.0005f) return;
            o.Scratch["struck"] = true;
            Vector2 op; if (!ctx.TryPosition(o.Owner, out op)) return;
            var dir = V2.Norm(o.State.Vec("Direction"));
            var v = HitVocabulary.From(o.Type); int hits = 0;
            foreach (var c in ctx.Characters)
            {
                if (!SiriusData.Enemy(c, o.Team) || !RetailGeometry.Cone(op, o.Type.Single("Radius"), dir, o.Type.Single("Angle"), c.Position, c.SpellCollisionRadius)) continue;
                SiriusData.Damage(ctx, o, c.Id, v.Damage);
                SiriusData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"));
                var push = c.Position - op; if (V2.Len(push) < 1e-3f) push = dir;
                SiriusData.Knock(ctx, o, c, push, v.KnockbackType, v.KnockbackRange, v.KnockbackDuration);
                if (d.IsChampion(c)) hits++;
            }
            if (hits > 0 && ctx.HasRite(o.Owner, d.CelestialCycleRite)) d.ChargeProgress(ctx, o, d.CelestialChargeUp * d.RageTickTime * hits, "CelestialCycle");
        }
    }

    // ---------------------------------------------------------------- Sunrise (counter + fly)
    /// <summary>SunriseTrance (Trance counter; the host triggers it on an enemy hit and spawns TriggerBuff SunriseFly): EnergyGain to the owner on the trigger.</summary>
    public sealed class SunriseTranceScript : KitScript
    {
        readonly SiriusData d;
        public SunriseTranceScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SunriseTrance" }; } }
        public override string Mechanism { get { return "Trance counter (Effects); trigger: owner EnergyGain 5"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        { if (reason == "Triggered") SiriusData.Energy(ctx, o, o.Type.Single("EnergyGain"), "trance trigger"); }
    }

    /// <summary>SunriseFly (TravelBuff, PreWait 0.7 retarget; Movement): Rage (3, capped at MaxRage 1) fills Solar Energy; arrival: allies within Radius of the
    /// landing heal HealAmount; SunScreen (ShieldValue + SunScreenBuff) and Illumination (IlluminationBuff) on them (unverified).</summary>
    public sealed class SunriseFlyScript : KitScript
    {
        readonly SiriusData d;
        public SunriseFlyScript(SiriusData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SunriseFly", "SunriseDaybreakFly" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); Rage 3 -> Solar Energy charged; arrival: allies Radius 2.4 HealAmount 12; SunScreen/Illumination hooks (unverified)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        { if (SiriusKit.Measured.SunriseRageOnSpawn) d.ChargeProgress(ctx, o, o.Type.Int("Rage") * d.RageTickTime, "SunriseFly Rage"); }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!SiriusKit.Measured.SunriseRageOnSpawn) d.ChargeProgress(ctx, o, o.Type.Int("Rage") * d.RageTickTime, "SunriseFly Rage");
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!SiriusData.Ally(c, o.Team) || V2.Dist(SiriusData.Pos(ctx, c), at) > r + c.SpellCollisionRadius) continue;
                SiriusData.Heal(ctx, o, c.Id, o.Type.Single("HealAmount"), "sunrise");
                if (ctx.HasRite(o.Owner, d.SunScreenRite))
                {
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = c.Id, Amount = d.SunScreenShield, Cause = o.Id, Note = "SunScreen (unverified)" });
                    SiriusData.Buff(ctx, o, c.Id, d.SunScreenBuff, 0, "SunScreen (unverified)");
                }
                if (ctx.HasRite(o.Owner, d.IlluminationRite)) SiriusData.Buff(ctx, o, c.Id, d.IlluminationBuff, 0, "Illumination (unverified)");
            }
        }
    }

    /// <summary>SunScreenBuff: Modification = shield (granted by SunriseFlyScript); removal on break/Duration = BuffSystem. Registered so the table names it.</summary>
    public sealed class SunScreenBuffScript : KitScript
    {
        public SunScreenBuffScript(SiriusData d) { }
        public override string[] Types { get { return new[] { "SunScreenBuff", "IlluminationBuff" }; } }
        public override string Mechanism { get { return "Modification buffs (shield / HealingFactor+DamageFactor); Effects fold, no script residue"; } }
    }
}
