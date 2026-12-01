// Jade kit scripts on the data-driven host. NOTE: Jade's retail folder is Characters\Gunner (champion type Gunner, 65687534 = roster
// ledger Jade id). Only the bespoke residue lives here: flight and pierce lists (Projectile component), the Blast Vault leap (Movement
// TravelBuff), knockback motion (Movement Knockback / KnockbackWallEffect), buff timing and stat folds (Effects) and ability charges /
// ammo (Cast pipeline: RevolverShotRecharge) come from the family components. Every number is a retail constant read from
// Gameplay.go.bin by name; measured rules are marked "measured" and settled by JadeGate on the v409 recordings (gameplay identical to
// v410; outputs/Data host - Jade kit gate.json).
//
// Install: JadeKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Jade
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Gunner.</summary>
    public sealed class JadeData
    {
        public const string Folder = @"Characters\Gunner";
        public readonly RetailCatalog Cat;
        public readonly RetailType RevolverShot, Snipe, SnapShot, DisablingShot, JunkShot, BlastVault, Stealth, LesserStealth, SmokeBomb,
            SmokeBombShield, ExplosiveShellsChannel, ExplosiveShellsProjectile, BlastingPistolsBuff, SurpriseShotBuff, DriveDebuff, DriveMimicDebuff,
            SpellBlockersDelight, FarewellPresentArea;
        public readonly int StealthAbility, SmokeBombAbility, SnipeAbility, SnapShotAbility, RevolverShotAbility, RevolverShotSecondAbility;
        public readonly int GunslingerRite, DeadlyFocusRite, ShadowShotRite, SurpriseShotRite, ExplosiveJumpRite, EvasiveMeasuresRite, BlastingPistolsRite,
            AmbushRite, FarewellPresentRite, ThroughTheShadowsRite, DesperadoRite, DelightRite, MagicBulletRite, BlackPowderRite, ShrapnelRite,
            ConcussionBombRite, DriveRite;
        public readonly RetailType Gunslinger, DeadlyFocus, ShadowShot, SurpriseShot, Ambush, ThroughTheShadows, Delight, BlackPowder, Shrapnel,
            ConcussionBomb, Drive, EvasiveMeasures;

        public JadeData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            RevolverShot = T("RevolverShot"); Snipe = T("Snipe"); SnapShot = T("SnapShot"); DisablingShot = T("DisablingShot"); JunkShot = T("JunkShot");
            BlastVault = T("BlastVault"); Stealth = T("Stealth"); LesserStealth = T("LesserStealth"); SmokeBomb = T("SmokeBomb"); SmokeBombShield = T("SmokeBombShield");
            ExplosiveShellsChannel = T("ExplosiveShellsChannel"); ExplosiveShellsProjectile = T("ExplosiveShellsProjectile");
            BlastingPistolsBuff = T("BlastingPistolsBuff"); SurpriseShotBuff = T("SurpriseShot"); DriveDebuff = T("DriveDebuff"); DriveMimicDebuff = T("DriveMimicDebuff");
            SpellBlockersDelight = T("SpellBlockersDelight"); FarewellPresentArea = T("FarewellPresentArea");
            StealthAbility = T("StealthAbility").Id; SmokeBombAbility = T("SmokeBombAbility").Id; SnipeAbility = T("SnipeAbility").Id; SnapShotAbility = T("SnapShotAbility").Id;
            RevolverShotAbility = T("RevolverShotAbility").Id; RevolverShotSecondAbility = T("RevolverShotSecondAbility").Id;
            Gunslinger = T("GunslingerUpgrade"); GunslingerRite = Gunslinger.Id;
            DeadlyFocus = T("DeadlyFocusUpgrade"); DeadlyFocusRite = DeadlyFocus.Id;
            ShadowShot = T("ShadowShotUpgrade"); ShadowShotRite = ShadowShot.Id;
            SurpriseShot = T("SurpriseShotUpgrade"); SurpriseShotRite = SurpriseShot.Id;
            ExplosiveJumpRite = T("ExplosiveJumpUpgrade").Id;
            EvasiveMeasures = T("EvasiveMeasuresUpgrade"); EvasiveMeasuresRite = EvasiveMeasures.Id;
            BlastingPistolsRite = T("BlastingPistolsUpgrade").Id;
            Ambush = T("AmbushUpgrade"); AmbushRite = Ambush.Id;
            FarewellPresentRite = T("FarewellPresentUpgrade").Id;
            ThroughTheShadows = T("ThroughTheShadowsUpgrade"); ThroughTheShadowsRite = ThroughTheShadows.Id;
            DesperadoRite = T("DesperadoUpgrade").Id;
            Delight = T("DelightUpgrade"); DelightRite = Delight.Id;
            MagicBulletRite = T("MagicBulletUpgrade").Id;
            BlackPowder = T("BlackPowderUpgrade"); BlackPowderRite = BlackPowder.Id;
            Shrapnel = T("ShrapnelUpgrade"); ShrapnelRite = Shrapnel.Id;
            ConcussionBomb = T("ConcussionBombUpgrade"); ConcussionBombRite = ConcussionBomb.Id;
            Drive = T("DriveUpgrade"); DriveRite = Drive.Id;
        }

        /// <summary>EnergyGain applies to hits on characters (champions, ArenaDummy), not to objects with Health (Freya kit finding).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public static bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }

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
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, int typeId, float range, float duration, Vector2 dir, string note = null, StateBag payload = null)
        {
            if (typeId == 0 || range <= 0) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = typeId, Duration = duration,
                Position = target.Position + d * range, Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = note, Payload = payload });
        }
        /// <summary>The owner's live SurpriseShot buff (granted by Stealth with the SurpriseShot rite; consumed by the next Snipe / Snap Shot).</summary>
        public KitBuffView? SurpriseOn(IKitContext ctx, EntityId owner) { foreach (var b in ctx.BuffsOn(owner)) if (b.TypeId == SurpriseShotBuff.Id) return b; return null; }
    }

    public static class JadeKit
    {
        public static JadeData Data { get; private set; }
        /// <summary>Host hook (until IKitWorld exposes it): ability type the character is casting this tick (its synced CastingAbilityType; 0 = not
        /// casting). Null = unknown (treated as not casting). Disabling Shot silences a casting target; SurpriseShot survives a stealth end during a
        /// Snipe / Snap Shot cast.</summary>
        public static Func<IKitContext, EntityId, int> CastingAbility;
        public static int CastingOf(IKitContext ctx, EntityId id) { var f = CastingAbility; return f == null ? 0 : f(ctx, id); }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by JadeGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Snipe: each pierced target after the first takes Damage x (1 - DamageReductionPerHit)^k.</summary>
            public static bool SnipeFalloff = true;
            /// <summary>Blast Vault blast lands when age >= ImpactDelay (else on the spawn tick).</summary>
            public static bool VaultImpactDelay = true;
            /// <summary>Blast Vault EnergyGain once per enemy hit (else once per cast).</summary>
            public static bool VaultEnergyPerHit = true;
            /// <summary>Explosive Shells: the direct target takes Damage, every other enemy within HitRadius of the hit takes AreaDamage.</summary>
            public static bool ShellsAreaOnOthers = true;
            /// <summary>Explosive Shells explode (AreaDamage within HitRadius) at a wall / range end too.</summary>
            public static bool ShellsExplodeAtEnd = false;
            /// <summary>Junk Shot knockback distance = clamp(KnockbackDistanceMultiplier x (1 - travelled / Range), Min, Max) (measured form).</summary>
            public static bool JunkKnockbackByDistance = true;
            /// <summary>Junk Shot push direction: 0 = pellet Direction, 1 = owner -> target, 2 = pellet StartPosition -> target, 3 = fan origin (StartPosition - Direction x JunkShotFireHelper.BackwardsOffset) -> target (measured best: 16/22 within 0.35 m vs 9/22 / 15/22 / 14/22 on 8 recordings).</summary>
            public static int JunkPush = 3;
            /// <summary>Explosive Shells channel: projectile k spawns at k*D/(n-1) on the Ticks clock (TickOnImpact) + this many world ticks.</summary>
            public static bool ShellsSkipSpawnTick = true;
            /// <summary>Junk Shot is an EX cast (JunkShotAbility EnergyCost 25): its pellets give no EnergyGain (measured: 0 of 13 hit ticks raised Energy).</summary>
            public static bool JunkShotEnergy = false;
            /// <summary>Disabling Shot is consumed by its first hit although PiercingProjectile=True (removal carries a plain Target; ProjectileRule Piercing=false).</summary>
            public static bool DisablingShotConsumed = true;
            /// <summary>Snipe stuns (BuffType, StunDuration) when the cast started in stealth: owner Stealth live at release or ended within SnipeAbility CastTime;
            /// SurpriseShot rite adds BaseBonusDuration + SurpriseShot.BonusDuration (measured 0.5 / 1.3 s).</summary>
            public static bool SnipeStunFromStealthCast = true;
            /// <summary>Drive: the first hit applies DriveDebuff; later hits while it lives count on it; hit TriggerValue grants TriggeredBuff (Haste) on Jade
            /// for TriggerBuffDuration and removes the debuff.</summary>
            public static bool DriveCountsHits = true;
            /// <summary>Disabling Shot on a casting target applies SpellBlock.CastTriggeredBuff (Silence) for SilenceBlockDuration at once instead of the SpellBlock.</summary>
            public static bool DisablingSilencesCaster = true;
            /// <summary>SurpriseShot is kept past the stealth end while the owner casts SurpriseShot.AbilityType / AbilityType2 (Snipe / Snap Shot).</summary>
            public static bool SurpriseSurvivesCast = true;
            /// <summary>Explosive Shells: the area targets get the shell knockback too (push along the flight direction).</summary>
            public static bool ShellsAreaKnockback = true;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(JadeKit).Assembly.GetTypes())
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
            Data = new JadeData(cat);
            Scripts.AddRange(new KitScript[] {
                new RevolverShotScript(Data), new SnipeScript(Data), new SnapShotScript(Data), new DisablingShotScript(Data), new JunkShotScript(Data),
                new BlastVaultScript(Data), new StealthScript(Data), new SmokeBombScript(Data), new ExplosiveShellsChannelScript(Data),
                new ExplosiveShellsProjectileScript(Data), new BlastingPistolsBuffScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
            if (Measured.DisablingShotConsumed)
                ProjectileRules.Register(Data.DisablingShot.Id, new ProjectileRule { Name = "DisablingShot", Piercing = false, Note = "Jade kit: PiercingProjectile=True in data but consumed by the first hit (removal Target payload, v409 replays)." });
        }
    }

    // ---------------------------------------------------------------- Revolver Shot (primary)
    /// <summary>Flight = Projectile component (consumed by the first hit). Bespoke: Damage + EnergyGain; BlastingPistols rite: while the owner
    /// holds BlastingPistolsBuff each shot adds BonusDamage / BonusEnergy and uses one of ShotCount shots (buff removed after the last);
    /// Drive rite: each hit applies DriveDebuff on the target; Gunslinger: Stealth cooldown -GunslingerCooldownReduction per hit (not on
    /// the wire); RechargeReduction (ammo reload) is the Cast pipeline's RechargeBuff.</summary>
    public sealed class RevolverShotScript : KitScript
    {
        readonly JadeData d;
        public RevolverShotScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RevolverShot", "RevolverShotSecond" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage+EnergyGain; BlastingPistolsBuff +BonusDamage/+BonusEnergy per shot (ShotCount); Drive DriveDebuff; Gunslinger cooldown"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            // BlastingPistols: the buff empowers this shot when it is live at spawn; each shot uses one charge
            foreach (var b in ctx.BuffsOn(o.Owner))
            {
                if (b.TypeId != d.BlastingPistolsBuff.Id) continue;
                o.Scratch["pistols"] = true;
                int used; BlastingPistolsBuffScript.Shots.TryGetValue(b.Id, out used); used++;
                BlastingPistolsBuffScript.Shots[b.Id] = used;
                if (used >= d.BlastingPistolsBuff.Int("ShotCount", 4))
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = b.TypeId, Subject = b.Id, Cause = o.Id, Note = "ShotCount used" });
                break;
            }
        }
        /// <summary>Hits counted on the live DriveDebuff (by buff entity id).</summary>
        public static readonly Dictionary<EntityId, int> DriveHits = new Dictionary<EntityId, int>();
        void Drive(IKitContext ctx, KitObject o, CharacterView target)
        {
            KitBuffView? live = null;
            foreach (var b in ctx.BuffsOn(target.Id)) if ((b.TypeId == d.DriveDebuff.Id || b.TypeId == d.DriveMimicDebuff.Id) && b.Owner == o.Owner) { live = b; break; }
            if (!JadeKit.Measured.DriveCountsHits || !live.HasValue) { d.Buff(ctx, o, target.Id, d.DriveDebuff.Id, 0, "Drive"); return; }
            int n; DriveHits.TryGetValue(live.Value.Id, out n); n = Math.Max(1, n) + 1; DriveHits[live.Value.Id] = n;
            if (n >= d.Drive.Int("TriggerValue", 4))
            {
                d.Buff(ctx, o, o.Owner, d.Drive.TypeId("TriggeredBuff"), d.Drive.Single("TriggerBuffDuration"), "Drive trigger", d.Drive.Single("TriggerBuffValue"));
                ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target.Id, TypeId = live.Value.TypeId, Subject = live.Value.Id, Cause = o.Id, Note = "Drive trigger" });
                DriveHits.Remove(live.Value.Id);
            }
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (o.Get("hit", false)) return; o.Scratch["hit"] = true;
            bool bp = o.Get("pistols", false);
            d.Damage(ctx, o, target, o.Type.Single("Damage") + (bp ? d.BlastingPistolsBuff.Single("BonusDamage") : 0), bp ? "BlastingPistols" : null);
            d.Energy(ctx, o, o.Type.Single("EnergyGain") + (bp ? d.BlastingPistolsBuff.Single("BonusEnergy") : 0), target);
            if (ctx.HasRite(o.Owner, d.DriveRite) && d.IsCharacter(target)) Drive(ctx, o, target);
            if (ctx.HasRite(o.Owner, d.GunslingerRite))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Source = o.Owner, Target = o.Owner, TypeId = d.StealthAbility, Amount = d.Gunslinger.Single("GunslingerCooldownReduction"), Cause = o.Id, Note = "Gunslinger" });
        }
    }

    /// <summary>BlastingPistolsBuff (BlastingPistols rite, granted by Blast Vault): shot ledger only (Shots by buff id); the bonus is read by the
    /// Revolver Shot script.</summary>
    public sealed class BlastingPistolsBuffScript : KitScript
    {
        public static readonly Dictionary<EntityId, int> Shots = new Dictionary<EntityId, int>();
        readonly JadeData d;
        public BlastingPistolsBuffScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BlastingPistolsBuff" }; } }
        public override string Mechanism { get { return "shot ledger (ShotCount) read by RevolverShot; buff timing = Effects"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { Shots[o.Id] = 0; }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { Shots.Remove(o.Id); }
    }

    // ---------------------------------------------------------------- Snipe / Snap Shot
    /// <summary>Piercing projectile (Projectile component pierce list). Bespoke: per pierced enemy Damage x (1-DamageReductionPerHit)^k
    /// (+DeadlyFocusBonusDamage with the rite), EnergyGain; SurpriseShot rite: a live SurpriseShot buff on the owner adds a Stun
    /// (BuffType, StunDuration + BaseBonusDuration) and is consumed; ShadowShot: heal the owner Healing per hit.</summary>
    public sealed class SnipeScript : KitScript
    {
        readonly JadeData d;
        public SnipeScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Snipe" }; } }
        public override string Mechanism { get { return "Piercing projectile; per target Damage with DamageReductionPerHit falloff (+DeadlyFocus), EnergyGain; SurpriseShot stun; ShadowShot heal"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var s = d.SurpriseOn(ctx, o.Owner);
            if (s.HasValue) { o.Scratch["surprise"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = d.SurpriseShotBuff.Id, Subject = s.Value.Id, Cause = o.Id, Note = "consumed" }); }
            bool stealthed = ctx.BuffsOn(o.Owner).Any(b => b.TypeId == d.Stealth.Id || b.TypeId == d.LesserStealth.Id);
            int end; if (!stealthed && StealthScript.LastEnd.TryGetValue(o.Owner, out end)) { RetailType ab; float ct = d.Cat.TryGet(d.SnipeAbility, out ab) ? ab.Single("CastTime") : 1.6f; stealthed = ctx.NowMillis - end <= ct * 1000 + 40; }
            o.Scratch["stealthCast"] = stealthed;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            int k = o.Get("hits", 0); o.Scratch["hits"] = k + 1;
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.DeadlyFocusRite) ? d.DeadlyFocus.Single("DeadlyFocusBonusDamage") : 0);
            if (JadeKit.Measured.SnipeFalloff) dmg *= (float)Math.Pow(1 - o.Type.Single("DamageReductionPerHit"), k);
            d.Damage(ctx, o, target, dmg);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            bool surprise = o.Get("surprise", false);
            // Replay census (v409+v410, 117/126 Snipe hits): Snipe always stuns characters for StunDuration (0.5 s);
            // SurpriseShotUpgrade adds BaseBonusDuration (0.3 s -> 0.8 s), and consuming SurpriseShot buff adds BonusDuration (0.5 s -> 1.3 s).
            if (d.IsCharacter(target))
                d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("StunDuration") + (ctx.HasRite(o.Owner, d.SurpriseShotRite) ? d.SurpriseShot.Single("BaseBonusDuration") : 0) + (surprise ? d.SurpriseShotBuff.Single("BonusDuration") : 0), surprise ? "SurpriseShot" : "Snipe");
            if (ctx.HasRite(o.Owner, d.ShadowShotRite) && d.IsCharacter(target)) d.Heal(ctx, o, o.Owner, d.ShadowShot.Single("Healing"), "ShadowShot");
        }
    }

    /// <summary>EX Snipe: piercing projectile; per enemy Damage (+DeadlyFocus), BuffType (Immobilize) for BuffDuration; SurpriseShot extends it.</summary>
    public sealed class SnapShotScript : KitScript
    {
        readonly JadeData d;
        public SnapShotScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SnapShot" }; } }
        public override string Mechanism { get { return "Piercing projectile; per target Damage (+DeadlyFocus), Immobilize BuffDuration; SurpriseShot +BonusDuration; ShadowShot heal"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var s = d.SurpriseOn(ctx, o.Owner);
            if (s.HasValue) { o.Scratch["surprise"] = true; ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = d.SurpriseShotBuff.Id, Subject = s.Value.Id, Cause = o.Id, Note = "consumed" }); }
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.DeadlyFocusRite) ? d.DeadlyFocus.Single("DeadlyFocusBonusDamage") : 0);
            d.Damage(ctx, o, target, dmg);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration") + (o.Get("surprise", false) ? d.SurpriseShotBuff.Single("BonusDuration") : 0));
            if (ctx.HasRite(o.Owner, d.ShadowShotRite) && d.IsCharacter(target)) d.Heal(ctx, o, o.Owner, d.ShadowShot.Single("Healing"), "ShadowShot");
        }
    }

    // ---------------------------------------------------------------- Disabling Shot
    /// <summary>Piercing projectile. Bespoke per enemy: EnergyGain, BuffTypeSlow (SlowFactor, SlowDuration), BuffTypeSpellBlock for
    /// SilenceBlockBuffDuration (the SpellBlock buff silences a target that casts during it: generic SpellBlock, SilenceBlockDuration);
    /// Delight rite: SpellBlockersDelight replaces the SpellBlock (heals Jade when it triggers).</summary>
    public sealed class DisablingShotScript : KitScript
    {
        readonly JadeData d;
        public DisablingShotScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DisablingShot" }; } }
        public override string Mechanism { get { return "Piercing projectile; per target EnergyGain, Slow, SpellBlock (Delight: SpellBlockersDelight) for SilenceBlockBuffDuration"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffTypeSlow"), o.Type.Single("SlowDuration"), "Slow", o.Type.Single("SlowFactor"));
            var sbt = o.Type.TypeRef("BuffTypeSpellBlock");
            if (JadeKit.Measured.DisablingSilencesCaster && JadeKit.CastingOf(ctx, target.Id) != 0 && sbt != null)
            { d.Buff(ctx, o, target.Id, sbt.TypeId("CastTriggeredBuff"), o.Type.Single("SilenceBlockDuration"), "Silence (target casting " + JadeKit.CastingOf(ctx, target.Id) + ")"); return; }
            int sb = ctx.HasRite(o.Owner, d.DelightRite) ? d.SpellBlockersDelight.Id : o.Type.TypeId("BuffTypeSpellBlock");
            d.Buff(ctx, o, target.Id, sb, o.Type.Single("SilenceBlockBuffDuration"), "SpellBlock");
        }
    }

    // ---------------------------------------------------------------- Junk Shot
    /// <summary>Three piercing pellets (JunkShotFireHelper fan: Count, Angle, BackwardsOffset; the helper is not on the wire, the cast pipeline
    /// spawns the pellets). Bespoke per enemy (once per target per cast): Damage + EnergyGain per pellet, knockback along the pellet
    /// direction with distance clamp(KnockbackDistanceMultiplier x (1 - travelled/Range), Min, Max) (measured), KnockbackDuration;
    /// BlackPowder rite: KnockbackType -> KnockbackWallEffect (+KnockbackBonus) that stuns BuffDuration on a wall stop.</summary>
    public sealed class JunkShotScript : KitScript
    {
        /// <summary>Targets knocked back per cast (owner, ability cast tick) so the three pellets push once.</summary>
        public static readonly Dictionary<string, HashSet<EntityId>> Knocked = new Dictionary<string, HashSet<EntityId>>();
        readonly JadeData d;
        public JunkShotScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "JunkShot" }; } }
        public override string Mechanism { get { return "Piercing pellets; per target Damage+EnergyGain; knockback distance by travelled distance; BlackPowder wall stun"; } }
        static string Key(KitObject o) { return o.Owner + "@" + o.SpawnMillis; }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            if (JadeKit.Measured.JunkShotEnergy) d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            HashSet<EntityId> set; if (!Knocked.TryGetValue(Key(o), out set)) Knocked[Key(o)] = set = new HashSet<EntityId>();
            if (!set.Add(target.Id)) return;
            var dir = o.State.Vec("Direction");
            // measured: distance falls linearly from MaxKnockbackRange to MinKnockbackRange over the pellet's flight: travelled = Speed x age,
            // fraction = travelled / Range (constant 5.5); 5.90 / 4.92 / 3.95 / 2.98 / 2.02 m at ages 1..5 ticks with BlackPowder x1.25
            float travelled = o.Type.Single("Speed") * o.AgeSeconds(ctx.NowMillis), range = o.Type.Single("Range");
            float min = o.Type.Single("MinKnockbackRange"), max = o.Type.Single("MaxKnockbackRange");
            float frac = Math.Max(0, Math.Min(1, travelled / Math.Max(0.01f, range)));
            float dist = JadeKit.Measured.JunkKnockbackByDistance ? max - (max - min) * frac : max;
            bool bp = ctx.HasRite(o.Owner, d.BlackPowderRite);
            int type = bp ? d.BlackPowder.TypeId("KnockbackType") : o.Type.TypeId("KnockbackType");
            if (bp) dist *= 1 + d.BlackPowder.Single("KnockbackBonus");
            StateBag pl = null;
            if (bp) { pl = new StateBag(); pl["WallCollisionBuffType"] = d.BlackPowder.TypeId("BuffType"); pl["WallCollisionBuffDuration"] = d.BlackPowder.Single("BuffDuration"); }
            Vector2 push = dir;
            if (JadeKit.Measured.JunkPush == 1) { Vector2 op; if (ctx.TryPosition(o.Owner, out op) && V2.Dist(op, target.Position) > 1e-3f) push = target.Position - op; }
            else if (JadeKit.Measured.JunkPush == 3) { RetailType fh = d.Cat.Find("JunkShotFireHelper"); var org = o.State.Vec("StartPosition") - V2.Norm(dir) * (fh != null ? fh.Single("BackwardsOffset") : 1.2f); if (V2.Dist(org, target.Position) > 1e-3f) push = target.Position - org; }
            else if (JadeKit.Measured.JunkPush == 2) { var sp = o.State.Vec("StartPosition"); if (V2.Dist(sp, target.Position) > 1e-3f) push = target.Position - sp; }
            d.Knockback(ctx, o, target, type, dist, o.Type.Single("KnockbackDuration"), push, bp ? "BlackPowder" : null, pl);
        }
    }

    // ---------------------------------------------------------------- Blast Vault
    /// <summary>TravelBuff leap (Movement; MinRange..MaxRange, ExtendedBlastVault MaxRange). Bespoke: the bomb left at the start position
    /// explodes at age ImpactDelay: enemies within Radius take Damage, EnergyGain, Stun (BuffType) for StunDuration (ConcussionBomb rite:
    /// ConcussionBombDuration); BlastingPistols rite: BlastingPistolsBuff on the owner; EvasiveMeasures: LesserStealth on the owner.</summary>
    public sealed class BlastVaultScript : KitScript
    {
        readonly JadeData d;
        public BlastVaultScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BlastVault", "ExtendedBlastVault" }; } }
        public override string Mechanism { get { return "TravelBuff leap; bomb at the start position after ImpactDelay: Radius Damage+EnergyGain+Stun; BlastingPistols / EvasiveMeasures owner buffs"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (ctx.TryPosition(o.Owner, out p)) o.Scratch["bomb"] = p;
            if (ctx.HasRite(o.Owner, d.BlastingPistolsRite)) d.Buff(ctx, o, o.Owner, d.BlastingPistolsBuff.Id, d.BlastingPistolsBuff.Single("Duration"), "BlastingPistols");
        }
        /// <summary>Measured: EvasiveMeasures grants LesserStealth on the landing (removal) tick, not at the jump.</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Interrupted || reason == KitRemoveReason.Replaced) return;
            if (ctx.HasRite(o.Owner, d.EvasiveMeasuresRite)) d.Buff(ctx, o, o.Owner, d.EvasiveMeasures.TypeId("BuffType"), d.LesserStealth.Single("Duration"), "EvasiveMeasures");
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("blown", false) || !o.Scratch.ContainsKey("bomb")) return;
            float at = JadeKit.Measured.VaultImpactDelay ? o.Type.Single("ImpactDelay") : 0;
            if (ctx.NowMillis - o.SpawnMillis < at * 1000 - 0.5f) return;
            o.Scratch["blown"] = true;
            var c0 = (Vector2)o.Scratch["bomb"];
            float stun = ctx.HasRite(o.Owner, d.ConcussionBombRite) ? d.ConcussionBomb.Single("ConcussionBombDuration") : o.Type.Single("StunDuration");
            bool any = false;
            foreach (var c in ctx.Characters)
            {
                if (!JadeData.Enemy(c, o.Team) || V2.Dist(c.Position, c0) > o.Type.Single("Radius") + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c, o.Type.Single("Damage"));
                if (JadeKit.Measured.VaultEnergyPerHit || !any) d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), stun, "Stun");
                any = true;
            }
        }
    }

    // ---------------------------------------------------------------- Stealth / Smoke Veil
    /// <summary>Stealth buff (cast object; Duration + Ambush BonusDuration from the cast pipeline/rite). Bespoke on spawn: GradualHaste
    /// (GradualHasteDuration, HasteFactor; ThroughTheShadows +DurationBonus / HasteFactor) and the SurpriseShot buff (rite) on the owner.
    /// Stealth / invisibility, the reveal on attack (FadeTime) and the cooldown reset are the Effects / Cast layers.</summary>
    public sealed class StealthScript : KitScript
    {
        readonly JadeData d;
        public StealthScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Stealth", "LesserStealth" }; } }
        public override string Mechanism { get { return "Stealth buff; on spawn GradualHaste (GradualHasteDuration, ThroughTheShadows) + SurpriseShot buff (rite)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.AbilityType == d.SmokeBombAbility) return;   // Smoke Veil's own stealth: the SmokeBomb script emits its extras
            Grant(ctx, o, d, o.Owner, o.Type.Single("GradualHasteDuration"));
        }
        /// <summary>World clock at which each owner's last Stealth ended (Snipe stealth-cast rule).</summary>
        public static readonly Dictionary<EntityId, int> LastEnd = new Dictionary<EntityId, int>();
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (o.Target == o.Owner || o.Target.IsNone) LastEnd[o.Owner] = ctx.NowMillis;
            // measured: the SurpriseShot buff ends with the stealth that granted it (removal without payload on the same tick)
            var s = d.SurpriseOn(ctx, o.Owner);
            int casting = JadeKit.CastingOf(ctx, o.Owner);
            if (JadeKit.Measured.SurpriseSurvivesCast && casting != 0 && (casting == d.SurpriseShotBuff.TypeId("AbilityType") || casting == d.SurpriseShotBuff.TypeId("AbilityType2"))) return;
            if (s.HasValue && (o.Target == o.Owner || o.Target.IsNone)) ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = d.SurpriseShotBuff.Id, Subject = s.Value.Id, Cause = o.Id, Note = "stealth ended" });
        }
        public static void Grant(IKitContext ctx, KitObject o, JadeData d, EntityId target, float hasteDuration)
        {
            bool tts = ctx.HasRite(o.Owner, d.ThroughTheShadowsRite);
            float dur = hasteDuration + (tts ? d.ThroughTheShadows.Single("ThroughTheShadowsDurationBonus") : 0);
            float factor = tts ? d.ThroughTheShadows.Single("ThroughTheShadowsHasteFactor") : d.Stealth.Single("HasteFactor");
            d.Buff(ctx, o, target, d.Stealth.TypeId("GradualHaste"), dur, "GradualHaste", factor);
            if (ctx.HasRite(o.Owner, d.SurpriseShotRite) && target == o.Owner) d.Buff(ctx, o, target, d.SurpriseShotBuff.Id, 0, "SurpriseShot");
        }
    }

    /// <summary>Smoke Veil (EX Stealth; BaseObject, no component family). Bespoke on spawn: allies within Radius of the owner get BuffTypeStealth
    /// for BuffDuration (+Ambush BonusDuration), BuffTypeShield (SmokeBombShield, Shield) and FadingHaste for FadingHasteDuration.</summary>
    public sealed class SmokeBombScript : KitScript
    {
        readonly JadeData d;
        public SmokeBombScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SmokeBomb" }; } }
        public override string Mechanism { get { return "on spawn: allies within Radius get Stealth (BuffDuration+Ambush), SmokeBombShield + Shield, FadingHaste; SurpriseShot on the owner"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float dur = o.Type.Single("BuffDuration") + (ctx.HasRite(o.Owner, d.AmbushRite) ? d.Ambush.Single("BonusDuration") : 0);
            foreach (var c in ctx.Characters)
            {
                if (c.Team != o.Team || c.IsDead || V2.Dist(c.Position, p) > o.Type.Single("Radius") + c.SpellCollisionRadius) continue;
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffTypeStealth"), dur, "Stealth");
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffTypeShield"), o.Type.Single("BuffDuration"), "SmokeShield");
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = c.Id, Amount = o.Type.Single("Shield"), Duration = o.Type.Single("BuffDuration"), Cause = o.Id, Note = "SmokeShield" });
                d.Buff(ctx, o, c.Id, o.Type.TypeId("FadingHaste"), o.Type.Single("FadingHasteDuration"), "FadingHaste", o.Type.Single("FadingHasteFactor"));
                if (c.Id == o.Owner && ctx.HasRite(o.Owner, d.SurpriseShotRite)) d.Buff(ctx, o, c.Id, d.SurpriseShotBuff.Id, 0, "SurpriseShot");
            }
        }
    }

    // ---------------------------------------------------------------- Explosive Shells (ultimate)
    /// <summary>Channel buff (Channeling + Ticks; energy InitialEnergyCost + EnergyCost over Duration = Cast/Effects). Bespoke: TickCount
    /// shells along the synced channel Direction, shell k at k*Duration/(TickCount-1) (TickOnImpact timing, measured).</summary>
    public sealed class ExplosiveShellsChannelScript : KitScript
    {
        readonly JadeData d;
        public ExplosiveShellsChannelScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ExplosiveShellsChannel" }; } }
        public override string Mechanism { get { return "Channel ticks: TickCount ExplosiveShellsProjectile spawns along the channel Direction (TickOnImpact timing)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount"); float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            int fire = KitTicks.Due(o, ctx, dur, n, true, JadeKit.Measured.ShellsSkipSpawnTick);
            for (int i = 0; i < fire; i++)
            {
                Vector2 p; ctx.TryPosition(o.Owner, out p);
                var proj = o.Type.TypeRef("ProjectileType"); var dir = V2.Norm(o.State.Vec("Direction"));
                var def = proj != null ? ProjectileDef.For(proj) : null;
                var start = def != null ? p + dir * def.SpawnOffset.Y + V2.Right(dir) * def.SpawnOffset.X : p;   // retail n=70: p50 fwd=0.30 (SpawnOffset.Y=0.30)
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = o.Owner, TypeId = o.Type.TypeId("ProjectileType"), Position = start, Direction = dir, Cause = o.Id, AbilityType = o.AbilityType, Note = "shell " + KitTicks.Done(o) });
            }
        }
    }

    /// <summary>Shell flight = Projectile component. Bespoke on the hit: target Damage (+Shrapnel BonusDamage), knockback (data, along the
    /// flight), every other enemy within HitRadius of the hit point takes AreaDamage (+Shrapnel); Shrapnel slows (ShrapnelSlowFactor,
    /// ShrapnelSlowDuration).</summary>
    public sealed class ExplosiveShellsProjectileScript : KitScript
    {
        readonly JadeData d;
        public ExplosiveShellsProjectileScript(JadeData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ExplosiveShellsProjectile" }; } }
        public override string Mechanism { get { return "Projectile; hit Damage + knockback, AreaDamage within HitRadius on other enemies; Shrapnel bonus + slow"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (o.Get("hit", false)) return; o.Scratch["hit"] = true;
            bool sh = ctx.HasRite(o.Owner, d.ShrapnelRite); float bonus = sh ? d.Shrapnel.Single("BonusDamage") : 0;
            d.Damage(ctx, o, target, o.Type.Single("Damage") + bonus);
            var spec = KnockbackRules.For(o.Type);
            if (spec != null && spec.Type != null) d.Knockback(ctx, o, target, spec.Type.Id, spec.Range, spec.Duration, o.State.Vec("Direction"));
            if (sh) d.Buff(ctx, o, target.Id, d.Shrapnel.TypeId("ShrapnelSlow"), d.Shrapnel.Single("ShrapnelSlowDuration"), "Slow", d.Shrapnel.Single("ShrapnelSlowFactor"));
            if (JadeKit.Measured.ShellsAreaOnOthers) Area(ctx, o, at, target.Id, bonus, sh);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!JadeKit.Measured.ShellsExplodeAtEnd || o.Get("hit", false)) return;
            var at = o.State.Vec("Position");
            bool sh = ctx.HasRite(o.Owner, d.ShrapnelRite);
            Area(ctx, o, at, default(EntityId), sh ? d.Shrapnel.Single("BonusDamage") : 0, sh);
        }
        void Area(IKitContext ctx, KitObject o, Vector2 at, EntityId skip, float bonus, bool sh)
        {
            foreach (var c in ctx.Characters)
            {
                if (c.Id == skip || !JadeData.Enemy(c, o.Team) || V2.Dist(c.Position, at) > o.Type.Single("HitRadius") + c.SpellCollisionRadius) continue;
                d.Damage(ctx, o, c, o.Type.Single("AreaDamage") + bonus, "area");
                var spec = KnockbackRules.For(o.Type);
                if (JadeKit.Measured.ShellsAreaKnockback && spec != null && spec.Type != null) d.Knockback(ctx, o, c, spec.Type.Id, spec.Range, spec.Duration, o.State.Vec("Direction"), "area");
                if (sh) d.Buff(ctx, o, c.Id, d.Shrapnel.TypeId("ShrapnelSlow"), d.Shrapnel.Single("ShrapnelSlowDuration"), "Slow", d.Shrapnel.Single("ShrapnelSlowFactor"));
            }
        }
    }
}
