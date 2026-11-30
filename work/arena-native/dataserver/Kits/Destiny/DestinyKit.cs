// Destiny kit scripts on the data-driven host. NOTE: Destiny's retail folder is Characters\MetalWarden (champion type MetalWarden,
// 870711570 = roster ledger Destiny id). Only the bespoke residue lives here: projectile flight (Components Projectile), throw landings
// (Strikes Throw), travel / dash motion (Movement), buff timing (Effects) come from the family components. Every number is a retail
// constant read from Gameplay.go.bin by name; measured rules are in DestinyKit.Measured with the gate that settles them
// (outputs/Data host - Destiny kit gate.json; evidence = the single v409 recording with a MetalWarden, gameplay identical to v410, plus the
// isolated drills in outputs/Data host - drills.md). Rules marked [data only] have no replay evidence.
//
// Install: DestinyKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using MathCore;

namespace DataHost.Kits.Destiny
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\MetalWarden.</summary>
    public sealed class DestinyData
    {
        public const string Folder = @"Characters\MetalWarden";
        public readonly RetailCatalog Cat;
        public readonly RetailType Blaster, BlasterBoosted, ChargedBolt, ChargedBoltSpellBlock, ChargedBoltSilence, ShieldBlaster, ShieldBlasterBoosted,
            ShieldBlasterBuff, DefensiveMatrix, MagneticOrb, MagneticOrbBounce, MegaSphere, SkyStrikeCounter, SkyStrikeChannelBuff, SkyStrikeArea,
            SkyStrikeAreaBlast, PlasmaWall, PlasmaWallLineArea, PlasmaWallSnare, PlasmaWallLeash, PlasmaPrison, PlasmaPrisonDebuff, Pinball, PinballLast;
        public readonly int ChargedBoltAbility;
        public readonly int PowerAttachmentRite, SilencingBlastRite, ReboundRite, GlobeTrotterRite, DispatchRite, HealingPlasmaRite, PlasmaRainsRite,
            IOThrottlingRite, SizzleRite, PlasmaBoosterRite, PlasmaAcceleratorRite, LastingPlasmaRite, PlasmaInfusionRite, ExpansionPackRite,
            BumperBallRite, TransformerRite, JackpotRite, DefenseProtocolRite;
        public readonly float PowerMinBonus, PowerMaxBonus, SilenceBonus, ReboundDamage, ReboundKnockback, GlobeHaste, GlobeDuration,
            HealingPlasmaShield, HealingPlasmaStart, PlasmaRainsDamage, IODuration, SizzleDamage, SizzleSlow, SizzleDuration, BoosterShield,
            BoosterHaste, BoosterDuration, AcceleratorDamage, ExpansionDuration, BumperDamage, JackpotDuration, DefenseProtocolShield;
        public readonly int IODebuff, SizzleBuff, BoosterBuff, ExpansionBuff, JackpotDebuff, JackpotFlyingStun, DispatchBuff;
        public readonly int BumperBounces, TransformerBounces;

        public DestinyData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Blaster = T("Blaster"); BlasterBoosted = T("BlasterBoosted"); ChargedBolt = T("ChargedBolt"); ChargedBoltSpellBlock = T("ChargedBoltSpellBlock");
            ChargedBoltSilence = T("ChargedBoltSilence"); ShieldBlaster = T("ShieldBlaster"); ShieldBlasterBoosted = T("ShieldBlasterBoosted");
            ShieldBlasterBuff = T("ShieldBlasterBuff"); DefensiveMatrix = T("DefensiveMatrix"); MagneticOrb = T("MagneticOrbAlternate");
            MagneticOrbBounce = T("MagneticOrbBounce"); MegaSphere = T("MegaSphereProjectile"); SkyStrikeCounter = T("SkyStrikeCounter");
            SkyStrikeChannelBuff = T("SkyStrikeChannelBuff"); SkyStrikeArea = T("SkyStrikeAreaSpell"); SkyStrikeAreaBlast = T("SkyStrikeAreaSpellBlastProcessing");
            PlasmaWall = T("PlasmaWall"); PlasmaWallLineArea = T("PlasmaWallLineArea"); PlasmaWallSnare = T("PlasmaWallSnareDebuff"); PlasmaWallLeash = T("PlasmaWallLeashDebuff");
            PlasmaPrison = T("PlasmaPrison"); PlasmaPrisonDebuff = T("PlasmaPrisonDebuff"); Pinball = T("Pinball"); PinballLast = T("PinballLast");
            ChargedBoltAbility = T("ChargedBoltAbility").Id;
            var u = T("PowerAttachmentUpgrade"); PowerAttachmentRite = u.Id; PowerMinBonus = u.Single("MinDamage"); PowerMaxBonus = u.Single("MaxDamage");
            u = T("SilencingBlastUpgrade"); SilencingBlastRite = u.Id; SilenceBonus = u.Single("SilenceDurationBonus");
            u = T("ReboundUpgrade"); ReboundRite = u.Id; ReboundDamage = u.Single("BonusDamage"); ReboundKnockback = u.Single("KnockbackBonus");
            u = T("GlobeTrotterUpgrade"); GlobeTrotterRite = u.Id; GlobeHaste = u.Single("HasteFactorBonus"); GlobeDuration = u.Single("Duration");
            u = T("DispatchUpgrade"); DispatchRite = u.Id; DispatchBuff = u.TypeId("Buff");
            u = T("HealingPlasmaUpgrade"); HealingPlasmaRite = u.Id; HealingPlasmaShield = u.Single("ShieldValue"); HealingPlasmaStart = u.Single("StartValue");
            u = T("PlasmaRainsFromAboveUpgrade"); PlasmaRainsRite = u.Id; PlasmaRainsDamage = u.Single("Damage");
            u = T("IOThrottlingUpgrade"); IOThrottlingRite = u.Id; IODebuff = u.TypeId("Debuff"); IODuration = u.Single("Duration");
            u = T("SizzleUpgrade"); SizzleRite = u.Id; SizzleDamage = u.Single("Damage"); SizzleSlow = u.Single("SlowFactor"); SizzleDuration = u.Single("BuffDuration"); SizzleBuff = u.TypeId("BuffType");
            u = T("PlasmaBoosterUpgrade"); PlasmaBoosterRite = u.Id; BoosterShield = u.Single("ShieldAmount"); BoosterHaste = u.Single("HasteFactor"); BoosterDuration = u.Single("BuffDuration"); BoosterBuff = u.TypeId("BuffType");
            u = T("PlasmaAcceleratorUpgrade"); PlasmaAcceleratorRite = u.Id; AcceleratorDamage = u.Single("BonusDamage");
            u = T("LastingPlasmaUpgrade"); LastingPlasmaRite = u.Id;
            u = T("PlasmaInfusionUpgrade"); PlasmaInfusionRite = u.Id;
            u = T("ExpansionPackUpgrade"); ExpansionPackRite = u.Id; ExpansionBuff = u.TypeId("BuffType"); ExpansionDuration = u.Single("Duration");
            u = T("BumperBallUpgrade"); BumperBallRite = u.Id; BumperDamage = u.Single("BonusDamage"); BumperBounces = u.Int("BonusBounces");
            u = T("TransformerUpgrade"); TransformerRite = u.Id; TransformerBounces = u.Int("BonusBounces");
            u = T("JackpotUpgrade"); JackpotRite = u.Id; JackpotDebuff = u.TypeId("DebuffType"); JackpotDuration = u.Single("DebuffDuration"); JackpotFlyingStun = u.TypeId("FlyingStunType");
            u = T("DefenseProtocolUpgrade"); DefenseProtocolRite = u.Id; DefenseProtocolShield = u.Single("ShieldValue");
        }

        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public bool Has(IKitContext ctx, EntityId target, int typeId) { return typeId != 0 && ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }

        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration = 0, string note = null, float amount = 0)
        {
            if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        /// <summary>ShieldBlasterBuff grant (shield amount Amount, Duration): every Destiny shield is this buff (MaxShield 40).</summary>
        public void Shield(IKitContext ctx, KitObject o, EntityId target, float amount, float duration, string note)
        {
            if (amount <= 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = ShieldBlasterBuff.Id, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = "Shield " + note });
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = target, Amount = amount, Duration = duration, Cause = o.Id, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, Vector2 dir, float range, float duration, int type = 39, string note = null)
        {
            if (range <= 0) return;
            var d = V2.Norm(dir); if (V2.Len(d) < 0.5f) d = new Vector2(1, 0);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = type == 0 ? 39 : type, Duration = duration, Position = target.Position + d * range, Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void CooldownCut(IKitContext ctx, KitObject o, int ability, float seconds, string note)
        {
            if (seconds > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Source = o.Owner, Target = o.Owner, TypeId = ability, Amount = seconds, Cause = o.Id, Note = note });
        }
        /// <summary>Post-move pose of a character (falls back to the pre-move pose).</summary>
        public static Vector2 Pose(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * Math.Max(0, Math.Min(1, t)); }
    }

    public static class DestinyKit
    {
        public static DestinyData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Host hook (as JadeKit.CastingAbility): ability type a character is casting this tick (0 = not casting / unknown). The Charged
        /// Bolt silence rule needs it until IKitWorld exposes casting state.</summary>
        public static Func<IKitContext, EntityId, int> CastingAbility;
        public static int CastingOf(IKitContext ctx, EntityId id) { var f = CastingAbility; return f == null ? 0 : f(ctx, id); }

        /// <summary>Measured switches (settled by DestinyGate; defaults are the measured winners, alternatives in the report).</summary>
        public static class Measured
        {
            /// <summary>Charged Bolt damage = lerp(MinDamage, MaxDamage, ChargeupFraction) (+Power Attachment Min/Max bonus); false = MaxDamage.</summary>
            public static bool BoltDamageByCharge = true;
            /// <summary>Charged Bolt EnergyGain scales with ChargeupFraction like the damage (false = full EnergyGain on every hit).</summary>
            public static bool BoltEnergyByCharge = false;
            /// <summary>Charged Bolt on a target that is channeling (holds a Channeling buff: FireStormHeatWildfireChannel 3/3) applies ChargedBoltSilence
            /// at once (duration lerp(MinSilenceDuration, MaxSilenceDuration, ChargeupFraction) + Silencing Blast bonus) instead of the SpellBlock carrier.</summary>
            public static bool BoltSilencesChanneler = true;
            /// <summary>Same for a target whose CastingAbilityType is set (measured false: BloodAxe cast at the hit got the SpellBlock carrier, 0/1).</summary>
            public static bool BoltSilencesCaster = false;
            /// <summary>The SpellBlock carrier ending early (removed without payload = the holder cast) silences the holder for the bolt's
            /// charge-scaled silence duration (0.41 at ChargeupFraction 0.03, 1/1), not a fixed SilenceBlockDuration.</summary>
            public static bool SpellBlockTriggerSilence = true;
            /// <summary>Charged Bolt applies the ChargedBoltSpellBlock carrier (SilenceBlockBuffDuration 0.25) to a non-casting target.</summary>
            public static bool BoltSpellBlock = true;
            /// <summary>Blaster / Shield Blaster EnergyGain only on character targets (not on clones / objects).</summary>
            public static bool EnergyOnCharactersOnly = true;
            /// <summary>Every Shield Blaster hit (enemy or ally) shields Destiny ShieldValue; false = only enemy hits.</summary>
            public static bool ShieldBlasterSelfOnAllyHit = true;
            /// <summary>Magnetic Orb contact knockback pushes along the Destiny -> target line (true) or along the orb channel's synced Direction (false; measured: 6/6 within 0.35 m vs 3/6).</summary>
            public static bool OrbPushFromDestiny = false;
            /// <summary>Rebound rite: knockback range x (1 + KnockbackBonus) (true) or + KnockbackBonus metres (false).</summary>
            public static bool ReboundKnockbackFactor = true;
            /// <summary>Rebound rite also stretches the knockback Duration x (1 + KnockbackBonus) (0.4 -> 0.5).</summary>
            public static bool ReboundStretchesDuration = true;
            /// <summary>Magnetic Orb contact grants EnergyGain (4) per enemy character hit.</summary>
            public static bool OrbEnergy = true;
            /// <summary>Sky Strike counter grants EnergyGain when it negates a hit.</summary>
            public static bool CounterEnergy = true;
            /// <summary>Sky Strike area knockback pushes away from the landing centre.</summary>
            public static bool SkyStrikePushFromCentre = true;
            /// <summary>Healing Plasma: SkyStrikeChannelBuff end shields Destiny StartValue (new ShieldBlasterBuff); each enemy the area hits adds ShieldValue.</summary>
            public static bool HealingPlasmaShields = true;
            /// <summary>Mega Sphere never touches characters in flight; it explodes at its range end (removal without payload) or when a Destiny
            /// projectile hits it (TriggeredExplosion). False = the sphere is a plain consumed projectile (direct hit Damage + knockback).</summary>
            public static bool SphereExplodesOnly = true;
            /// <summary>Range-end explosion knockback = KnockbackRange (2); triggered explosion = KnockbackRangeExplosion (4). False = 4 for both.</summary>
            public static bool SphereRangeEndSmallKnockback = true;
            /// <summary>The sphere travels to its synced TargetRange (the cursor distance) and hovers there until its lifetime (Range / Speed) ends.</summary>
            public static bool SphereStopsAtTargetRange = true;
            /// <summary>Explosion knockback distance (m, measured 1.50 / 1.50 on a range-end and a triggered explosion); 0 = the data constants
            /// (KnockbackRange 2 / KnockbackRangeExplosion 4).</summary>
            public static float SphereKnockbackDistance = 1.5f;
            /// <summary>Explosion radius around the sphere (ExplosionRadius 2.75) adds the target's SpellCollisionRadius.</summary>
            public static bool SphereRadiusAddsTarget = true;
            /// <summary>Dispatch bounce landing deals MagneticOrbBounce.Damage (measured: no damage, 0/9 landings; knockback only).</summary>
            public static bool BounceDamage = false;
            /// <summary>Dispatch bounce landing re-spawns MagneticOrbAlternate on Destiny with the orb's remaining Duration (+ BounceRespawnExtra s).</summary>
            public static bool BounceRespawnsOrb = true;
            public static float BounceRespawnExtra = 0.0f;
            /// <summary>Pinball contact damage = DamageList[k] (40, 32, 24, 16, 8) with k counted over the whole ultimate (bounces included).</summary>
            public static bool PinballDamageList = true;
            /// <summary>Each bounce (a new Pinball / PinballLast object inside the same ultimate) also advances the DamageList index, on top of
            /// every contact (v410 261130-050811: 40, 32, bounce, 16, bounce, 8; 40, bounce, 24). false = contacts only (v409's one release
            /// cannot tell the two apart).</summary>
            public static bool PinballBounceAdvances = true;
            /// <summary>Pinball contacts knock the target back (measured: FlyingStun only, no Knockback spawn).</summary>
            public static bool PinballKnockback = false;
            /// <summary>Plasma Wall leash breaking (leash removed without payload before the line ends) applies the snare (Sizzle: SlowFactor 0.5 for
            /// BuffDuration 2, + Damage 10; base: line BuffDuration 1.5).</summary>
            public static bool LeashBreakSnares = true;
            /// <summary>Plasma Prison escape (debuff removed with the Triggered payload) applies the debuff's BuffType for BuffDuration (not recorded: the
            /// one escape in v409 shows only the Sizzle damage; kept off).</summary>
            public static bool PrisonEscapeBuff = false;
            /// <summary>Sizzle damage lands on the leash break (true) or on the leash contact (false).</summary>
            public static bool SizzleOnBreak = true;
        }

        /// <summary>Mega Sphere trigger hand-off: a Destiny projectile consumed by her sphere records its hit damage / energy here (OnRemoved,
        /// reason Consumed); the sphere's OnRemoved (reason Triggered, same tick) reads it. Host obligation: call the consumed projectile's
        /// OnRemoved before the sphere's.</summary>
        public struct SphereTrigger { public int Millis; public float Damage, Energy; public string Type; }
        public static readonly Dictionary<EntityId, SphereTrigger> PendingTrigger = new Dictionary<EntityId, SphereTrigger>();
        public static void RecordTrigger(IKitContext ctx, KitObject o, float damage, float energy)
        {
            PendingTrigger[o.Owner] = new SphereTrigger { Millis = ctx.NowMillis, Damage = damage, Energy = energy, Type = o.Type.Name };
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(DestinyKit).Assembly.GetTypes())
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
            Data = new DestinyData(cat);
            Scripts.AddRange(new KitScript[] {
                new BlasterScript(Data), new ChargedBoltScript(Data), new SpellBlockScript(Data), new ShieldBlasterScript(Data), new DefensiveMatrixScript(Data),
                new MagneticOrbScript(Data), new MagneticOrbBounceScript(Data), new MegaSphereScript(Data), new SkyStrikeCounterScript(Data),
                new SkyStrikeChannelScript(Data), new SkyStrikeAreaScript(Data), new PlasmaWallLineScript(Data), new PlasmaWallLeashScript(Data),
                new PlasmaPrisonScript(Data), new PlasmaPrisonDebuffScript(Data), new PinballScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
            // Family exception (Components Projectile): the Mega Sphere passes through characters (explodes at range end / when shot).
            foreach (var t in cat.FindAll("MegaSphereProjectile"))
                if (t.Path != null && t.Path.StartsWith(DestinyData.Folder, StringComparison.Ordinal))
                    ProjectileRules.Register(t.Id, new SphereRule { Name = "MegaSphereProjectile", Note = "Destiny kit: no character contact in flight; explodes at range end (removal without payload) or when a Destiny projectile hits it (TriggeredExplosion)" });
        }
        sealed class SphereRule : ProjectileRule
        {
            public override bool Candidate(Projectile p, CharacterView c, ref float projectileRadius) { return !Measured.SphereExplodesOnly; }
        }
    }

    // ---------------------------------------------------------------- Power Blaster (M1)
    /// <summary>Projectile flight (Components). Bespoke on the consuming hit: enemy: Damage 16 and EnergyGain 7 (characters); Charged Bolt cooldown
    /// -CooldownReduction 1 s (not on the wire). BlasterBoosted (Plasma Infusion): ally hit shields ShieldValue 8 [data only]. Consumed by the
    /// Mega Sphere: hands its Damage / EnergyGain to the explosion.</summary>
    public sealed class BlasterScript : KitScript
    {
        readonly DestinyData d;
        public BlasterScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Blaster", "BlasterBoosted" }; } }
        public override string Mechanism { get { return "Projectile (consumed by first hit); enemy Damage+EnergyGain, Charged Bolt cooldown -1 s; boosted: ally shield; sphere trigger"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.IsDead) return;
            if (target.Team == o.Team) { d.Shield(ctx, o, target.Id, o.Type.Single("ShieldValue"), o.Type.Single("ShieldDuration"), "BlasterAlly"); return; }
            if (target.IsUnHitable) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (!DestinyKit.Measured.EnergyOnCharactersOnly || d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            d.CooldownCut(ctx, o, o.Type.TypeId("AbilityType"), o.Type.Single("CooldownReduction"), "Blaster hit");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Consumed) DestinyKit.RecordTrigger(ctx, o, o.Type.Single("Damage"), o.Type.Single("EnergyGain"));
        }
    }

    // ---------------------------------------------------------------- Charged Bolt (M2, charge-up)
    /// <summary>Projectile flight (Components; synced Range = lerp(MinRange, MaxRange) - SpawnOffset). Bespoke on hit: Damage lerp(MinDamage,
    /// MaxDamage, ChargeupFraction) (+Power Attachment 1 / 5), EnergyGain 10, ChargedBoltSpellBlock carrier for SilenceBlockBuffDuration 0.25
    /// (a target casting at the hit is silenced at once: ChargedBoltSilence lerp(MinSilence 0.4, MaxSilence 0.8) + Silencing Blast 0.7).</summary>
    public sealed class ChargedBoltScript : KitScript
    {
        readonly DestinyData d;
        public ChargedBoltScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ChargedBolt" }; } }
        public override string Mechanism { get { return "Projectile; Damage lerp(Min,Max,ChargeupFraction) (+PowerAttachment), EnergyGain, SpellBlock carrier / Silence on a casting target"; } }
        public static float Fraction(KitObject o) { return Math.Max(0, Math.Min(1, o.State.Float("ChargeupFraction", 0))); }
        float DamageOf(IKitContext ctx, KitObject o)
        {
            bool pa = ctx.HasRite(o.Owner, d.PowerAttachmentRite);
            float mn = o.Type.Single("MinDamage") + (pa ? d.PowerMinBonus : 0), mx = o.Type.Single("MaxDamage") + (pa ? d.PowerMaxBonus : 0);
            return DestinyKit.Measured.BoltDamageByCharge ? DestinyData.Lerp(mn, mx, Fraction(o)) : mx;
        }
        float EnergyOf(KitObject o) { return o.Type.Single("EnergyGain") * (DestinyKit.Measured.BoltEnergyByCharge ? Fraction(o) : 1); }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!DestinyData.Enemy(target, o.Team)) return;
            float f = Fraction(o);
            d.Damage(ctx, o, target.Id, DamageOf(ctx, o));
            if (!DestinyKit.Measured.EnergyOnCharactersOnly || d.IsCharacter(target)) d.Energy(ctx, o, EnergyOf(o));
            if (!d.IsCharacter(target)) return;
            float sil = DestinyData.Lerp(o.Type.Single("MinSilenceDuration"), o.Type.Single("MaxSilenceDuration"), f) + (ctx.HasRite(o.Owner, d.SilencingBlastRite) ? d.SilenceBonus : 0);
            int casting = DestinyKit.CastingOf(ctx, target.Id);
            var channel = ctx.BuffsOn(target.Id).Where(b => { RetailType bt; return d.Cat.TryGet(b.TypeId, out bt) && bt.Is("Channeling"); }).Select(b => b.TypeId).FirstOrDefault();
            if (DestinyKit.Measured.BoltSilencesChanneler && channel != 0) { d.Buff(ctx, o, target.Id, d.ChargedBoltSilence.Id, sil, "Silence (target channeling " + channel + ")"); return; }
            if (DestinyKit.Measured.BoltSilencesCaster && casting != 0) { d.Buff(ctx, o, target.Id, d.ChargedBoltSilence.Id, sil, "Silence (target casting " + casting + ")"); return; }
            SpellBlockScript.SilenceFor[target.Id] = sil;
            if (DestinyKit.Measured.BoltSpellBlock) d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffTypeSpellBlock"), o.Type.Single("SilenceBlockBuffDuration"), "SpellBlock");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Consumed) DestinyKit.RecordTrigger(ctx, o, DamageOf(ctx, o), EnergyOf(o));
        }
    }

    /// <summary>ChargedBoltSpellBlock (CastTriggeredBuff carrier, SilenceBlockBuffDuration 0.25). Bespoke: removed early without payload (the holder
    /// cast during it) -> CastTriggeredBuff ChargedBoltSilence for the bolt's charge-scaled silence duration (recorded by the bolt's hit).</summary>
    public sealed class SpellBlockScript : KitScript
    {
        readonly DestinyData d;
        public SpellBlockScript(DestinyData d) { this.d = d; }
        /// <summary>Holder -> silence duration of the bolt that applied the carrier.</summary>
        public static readonly Dictionary<EntityId, float> SilenceFor = new Dictionary<EntityId, float>();
        public override string[] Types { get { return new[] { "ChargedBoltSpellBlock" }; } }
        public override string Mechanism { get { return "spell-block carrier (Effects CastTriggered); early end (holder cast): ChargedBoltSilence with the bolt's charge-scaled duration"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!DestinyKit.Measured.SpellBlockTriggerSilence || reason != KitRemoveReason.Expired) return;
            float sil; if (!SilenceFor.TryGetValue(o.Target, out sil)) sil = d.ChargedBolt.Single("MinSilenceDuration");
            d.Buff(ctx, o, o.Target, o.Type.TypeId("CastTriggeredBuff"), sil, "Silence (spell block triggered)");
        }
    }

    // ---------------------------------------------------------------- Shield Blaster (Defensive Matrix M1)
    /// <summary>Projectile flight (Components; hits allies: ProjectileCollisionFilter 8544). Bespoke: every hit shields Destiny ShieldValue 10
    /// (ShieldBlasterBuff, ShieldDuration 4, MaxShield 40); enemy hit: Damage 6 (EnergyGain 0); ally hit: the ally gains ShieldValueAlly 10.
    /// Boosted (Plasma Infusion): ShieldValue 16 [data only].</summary>
    public sealed class ShieldBlasterScript : KitScript
    {
        readonly DestinyData d;
        public ShieldBlasterScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShieldBlaster", "ShieldBlasterBoosted" }; } }
        public override string Mechanism { get { return "Projectile (allies too); every hit: Destiny shield ShieldValue; enemy: Damage; ally: shield ShieldValueAlly (ShieldBlasterBuff, ShieldDuration)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.IsDead) return;
            float dur = o.Type.Single("ShieldDuration");
            if (target.Team == o.Team)
            {
                d.Shield(ctx, o, target.Id, o.Type.Single("ShieldValueAlly"), dur, "ShieldBlasterAlly");
                if (DestinyKit.Measured.ShieldBlasterSelfOnAllyHit) d.Shield(ctx, o, o.Owner, o.Type.Single("ShieldValue"), dur, "ShieldBlasterSelf");
                return;
            }
            if (target.IsUnHitable) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (!DestinyKit.Measured.EnergyOnCharactersOnly || d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            d.Shield(ctx, o, o.Owner, o.Type.Single("ShieldValue"), dur, "ShieldBlasterSelf");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Consumed) DestinyKit.RecordTrigger(ctx, o, o.Type.Single("Damage"), o.Type.Single("EnergyGain"));
        }
    }

    // ---------------------------------------------------------------- Defensive Matrix (EX: ability swap buff)
    /// <summary>DefensiveMatrix buff (Duration 4): slot swap to Shield Blaster (Cast pipeline / AbilitySwap). Bespoke: on spawn Destiny gains
    /// BuffTypeShield ShieldValue 10 (Defense Protocol: 16 [data only]).</summary>
    public sealed class DefensiveMatrixScript : KitScript
    {
        readonly DestinyData d;
        public DefensiveMatrixScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DefensiveMatrix" }; } }
        public override string Mechanism { get { return "ability-swap buff (cast pipeline); spawn: ShieldBlasterBuff ShieldValue on Destiny"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var holder = o.Target.Equals(default(EntityId)) ? o.Owner : o.Target;
            float v = ctx.HasRite(o.Owner, d.DefenseProtocolRite) ? d.DefenseProtocolShield : o.Type.Single("ShieldValue");
            d.Shield(ctx, o, holder, v, d.ShieldBlasterBuff.Single("Duration"), "DefensiveMatrix");
        }
    }

    // ---------------------------------------------------------------- Magnetic Orb (channel: Destiny rolls as an orb)
    /// <summary>Channel buff (HasteFactor 1, Duration 2; locomotion = Movement). Bespoke contact (host event, once per enemy; IsMeleeAttack; the
    /// orb discharges = ends on its hit): Damage 14 (+Rebound 6), EnergyGain 4, knockback 39 KnockbackRange 5 / 0.4 s along the channel's synced Direction
    /// (Rebound: range and duration x1.25 = 6.25 / 0.5; KnockbackCanCastAbilities False: full input influence). Globe Trotter haste [data only].</summary>
    public sealed class MagneticOrbScript : KitScript
    {
        readonly DestinyData d;
        public MagneticOrbScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MagneticOrbAlternate" }; } }
        public override string Mechanism { get { return "channel orb (Movement); contact: Damage (+Rebound), EnergyGain, enemy knockback (Rebound x1.25 range and duration)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!DestinyData.Enemy(target, o.Team)) return;
            var seen = o.Get<HashSet<EntityId>>("hit", null); if (seen == null) o.Scratch["hit"] = seen = new HashSet<EntityId>();
            if (!seen.Add(target.Id)) return;
            bool rebound = ctx.HasRite(o.Owner, d.ReboundRite);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (rebound ? d.ReboundDamage : 0));
            if (DestinyKit.Measured.OrbEnergy && d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            Vector2 me; if (!ctx.TryPosition(o.Owner, out me)) me = target.Position;
            var dir = DestinyKit.Measured.OrbPushFromDestiny ? target.Position - me : o.State.Vec("Direction");
            if (V2.Len(dir) < 1e-3f) dir = ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            float kr = o.Type.Single("KnockbackRange"), kd = o.Type.Single("KnockbackDuration");
            if (rebound)
            {
                kr = DestinyKit.Measured.ReboundKnockbackFactor ? kr * (1 + d.ReboundKnockback) : kr + d.ReboundKnockback;
                if (DestinyKit.Measured.ReboundStretchesDuration) kd *= 1 + d.ReboundKnockback;
            }
            d.Knockback(ctx, o, target, dir, kr, kd, o.Type.TypeId("KnockbackType"), "Orb");
        }
    }

    // ---------------------------------------------------------------- Dispatch recast (MagneticOrbBounce TravelBuff)
    /// <summary>TravelBuff leap (Movement; Duration 0.7) that replaces the orb. Bespoke landing (first tick age >= Duration, post-move): enemies
    /// within Radius 1.705 (+ their SpellCollisionRadius) are knocked back 2.5 / 0.2 from the landing pose (no damage, measured); the orb comes
    /// back: MagneticOrbAlternate on Destiny with the orb's remaining Duration (read from the live orb at the recast).</summary>
    public sealed class MagneticOrbBounceScript : KitScript
    {
        readonly DestinyData d;
        public MagneticOrbBounceScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MagneticOrbBounce" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); landing at Duration: Radius area knockback (no damage); orb re-spawned with its remaining Duration"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            foreach (var b in ctx.BuffsOn(o.Owner))
                if (b.TypeId == d.MagneticOrb.Id) o.Scratch["orbLeft"] = Math.Max(0f, b.Duration - (ctx.NowMillis - b.CreateMillis) / 1000f);
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            if (ctx.NowMillis - o.SpawnMillis >= dur * 1000 - 0.5f) Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            o.Scratch["landed"] = true;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters.ToList())
            {
                if (!DestinyData.Enemy(c, o.Team)) continue;
                var q = DestinyData.Pose(ctx, c);
                if (V2.Dist(q, p) > r + c.SpellCollisionRadius) continue;
                if (ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                if (DestinyKit.Measured.BounceDamage) d.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                d.Knockback(ctx, o, c, q - p, o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"), o.Type.TypeId("KnockbackType"), "Bounce");
            }
            float left = o.Get("orbLeft", -1f);
            if (DestinyKit.Measured.BounceRespawnsOrb && left > 0)
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = o.Owner, TypeId = d.MagneticOrb.Id, Position = p, Cause = o.Id, Note = "orb back" }.With("Duration", left + DestinyKit.Measured.BounceRespawnExtra));
        }
    }

    // ---------------------------------------------------------------- Mega Sphere
    /// <summary>Slow projectile (Speed 4, Range 14) that passes through characters (kit ProjectileRule). Bespoke explosion: at its range end
    /// (removal without payload) every enemy within ExplosionRadius 2.75 takes Damage 14, GradualSlow (BuffType, BuffDuration 1) and knockback
    /// KnockbackRange 2 / 0.3 from the sphere; shot by a Destiny projectile (TriggeredExplosion) the explosion adds the projectile's Damage and
    /// EnergyGain per enemy (Blaster: 14 + 16 = 30, +7 energy each) and knocks back KnockbackRangeExplosion 4 / 0.3. Expansion Pack: BuffType
    /// for Duration [data only].</summary>
    public sealed class MegaSphereScript : KitScript
    {
        readonly DestinyData d;
        public MegaSphereScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MegaSphereProjectile" }; } }
        public override string Mechanism { get { return "Projectile (no character contact); explosion at range end or when shot: Damage (+trigger Damage/EnergyGain), GradualSlow, knockback from the sphere"; } }
        public static Vector2 PositionAt(KitObject o, int nowMillis)
        {
            var st = o.State.Vec("StartPosition"); var dir = V2.Norm(o.State.Vec("Direction"));
            float range = o.State.Float("Range", o.Type.Single("Range"));
            float tr = o.State.Float("TargetRange", 0);
            if (DestinyKit.Measured.SphereStopsAtTargetRange && tr > 0) range = Math.Min(range, tr);
            float trav = Math.Min(range, o.AgeSeconds(nowMillis) * o.Type.Single("Speed"));
            return st + dir * trav;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (DestinyKit.Measured.SphereExplodesOnly || !DestinyData.Enemy(target, o.Team)) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            d.Knockback(ctx, o, target, o.State.Vec("Direction"), o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"), o.Type.TypeId("KnockbackType"), "Sphere");
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "GradualSlow");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!DestinyKit.Measured.SphereExplodesOnly) return;
            bool triggered = reason == KitRemoveReason.Triggered;
            // natural end: the gate passes Expired (retail removal without payload); MatchSim maps projectile ends to RangeEnd / Duration / Landed
            if (!triggered && reason != KitRemoveReason.Expired && reason != KitRemoveReason.RangeEnd && reason != KitRemoveReason.Duration && reason != KitRemoveReason.Landed) return;
            DestinyKit.SphereTrigger tr = default(DestinyKit.SphereTrigger);
            if (triggered) { DestinyKit.SphereTrigger x; if (DestinyKit.PendingTrigger.TryGetValue(o.Owner, out x) && x.Millis == ctx.NowMillis) tr = x; }
            var c0 = triggered ? PositionAt(o, ctx.NowMillis) : PositionAt(o, int.MaxValue / 2);
            float r = o.Type.Single("ExplosionRadius");
            float kr = triggered || !DestinyKit.Measured.SphereRangeEndSmallKnockback ? o.Type.Single("KnockbackRangeExplosion") : o.Type.Single("KnockbackRange");
            if (DestinyKit.Measured.SphereKnockbackDistance > 0) kr = DestinyKit.Measured.SphereKnockbackDistance;
            foreach (var c in ctx.Characters.ToList())
            {
                if (!DestinyData.Enemy(c, o.Team)) continue;
                var q = c.Position;
                if (V2.Dist(q, c0) > r + (DestinyKit.Measured.SphereRadiusAddsTarget ? c.SpellCollisionRadius : 0)) continue;
                d.Damage(ctx, o, c.Id, o.Type.Single("Damage") + tr.Damage, triggered ? "explosion+" + tr.Type : "explosion");
                if (tr.Energy > 0 && d.IsCharacter(c)) d.Energy(ctx, o, tr.Energy);
                d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "GradualSlow");
                d.Knockback(ctx, o, c, q - c0, kr, o.Type.Single("KnockbackDuration"), o.Type.TypeId("KnockbackType"), triggered ? "Explosion" : "SphereEnd");
                if (ctx.HasRite(o.Owner, d.ExpansionPackRite)) d.Buff(ctx, o, c.Id, d.ExpansionBuff, d.ExpansionDuration, "ExpansionPack");
            }
        }
    }

    // ---------------------------------------------------------------- Sky Strike (counter -> leap -> area)
    /// <summary>Trance counter (DirectHitCounter, Duration 1.2). Bespoke (host OnNegated; the negated projectile's removal names the counter):
    /// EnergyGain 5, TriggerBuff SkyStrikeChannelBuff on Destiny (the leap; the area throw is cast from it), counter consumed.</summary>
    public sealed class SkyStrikeCounterScript : KitScript
    {
        readonly DestinyData d;
        public SkyStrikeCounterScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SkyStrikeCounter" }; } }
        public override string Mechanism { get { return "counter (host negation); negated hit: EnergyGain, SkyStrikeChannelBuff on Destiny, consumed"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit)
        {
            if (o.Get("fired", false)) return; o.Scratch["fired"] = true;
            if (DestinyKit.Measured.CounterEnergy) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            d.Buff(ctx, o, o.Owner, o.Type.TypeId("TriggerBuff"), 0, "SkyStrike");
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = o.Owner, Cause = o.Id, Note = KitRemoveReason.Blocked });
        }
    }

    /// <summary>SkyStrikeChannelBuff (leap: DurationChannel 1 + DurationTravel 0.3 + DurationReturn 0.5). Bespoke: Healing Plasma shields Destiny
    /// StartValue 12 (new ShieldBlasterBuff, Duration 4) when the buff ends (the area lands 3 ticks later).</summary>
    public sealed class SkyStrikeChannelScript : KitScript
    {
        readonly DestinyData d;
        public SkyStrikeChannelScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SkyStrikeChannelBuff" }; } }
        public override string Mechanism { get { return "leap buff (Movement / curve); end: Healing Plasma StartValue shield on Destiny"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (DestinyKit.Measured.HealingPlasmaShields && ctx.HasRite(o.Owner, d.HealingPlasmaRite) && reason != KitRemoveReason.Removed)
                d.Shield(ctx, o, o.Owner, d.HealingPlasmaStart, d.ShieldBlasterBuff.Single("Duration"), "HealingPlasma start");
        }
    }

    /// <summary>Throw landing (Strikes Throw: TimeUntilHit 0.6, Radius 1.7). Bespoke per enemy: Damage 22 (+Plasma Rains 6), EnergyGain 5 (once),
    /// knockback 2.5 / 0.2 away from the centre (KnockbackCanCastAbilities: input influence); Healing Plasma +ShieldValue 10 on Destiny per enemy
    /// hit (one-target evidence only); IO Throttling debuff [data only].</summary>
    public sealed class SkyStrikeAreaScript : KitScript
    {
        readonly DestinyData d;
        public SkyStrikeAreaScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SkyStrikeAreaSpell", "SkyStrikeAreaSpellBlastProcessing" }; } }
        public override string Mechanism { get { return "Throw landing (Strikes); enemy: Damage (+PlasmaRains), EnergyGain, knockback from centre; Healing Plasma shield per hit; IO Throttling debuff"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!DestinyData.Enemy(target, o.Team)) return;
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.PlasmaRainsRite) ? d.PlasmaRainsDamage : 0);
            d.Damage(ctx, o, target.Id, dmg);
            if (d.IsCharacter(target) && !o.Get("energy", false)) { o.Scratch["energy"] = true; d.Energy(ctx, o, o.Type.Single("EnergyGain")); }
            var dir = DestinyKit.Measured.SkyStrikePushFromCentre ? target.Position - at : (ctx.AimOf(o.Owner) ?? new Vector2(1, 0));
            d.Knockback(ctx, o, target, dir, o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"), o.Type.TypeId("KnockbackType"), "SkyStrike");
            if (ctx.HasRite(o.Owner, d.IOThrottlingRite)) d.Buff(ctx, o, target.Id, d.IODebuff, d.IODuration, "IOThrottling");
            if (DestinyKit.Measured.HealingPlasmaShields && ctx.HasRite(o.Owner, d.HealingPlasmaRite) && d.IsCharacter(target))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Owner, Amount = d.HealingPlasmaShield, Duration = d.ShieldBlasterBuff.Single("Duration"), Cause = o.Id, Note = "HealingPlasma hit" });
        }
    }

    // ---------------------------------------------------------------- Plasma Wall (throw -> line area -> leash)
    /// <summary>PlasmaWallLineArea (AreaObject, Duration 2, line Position01-Position02, Radius 0.3). Bespoke contact (host area event from the
    /// tick after the spawn, once per enemy): PlasmaWallLeashDebuff (BuffType; its own Duration 5, ends with the line). Sizzle damage: see the leash.</summary>
    public sealed class PlasmaWallLineScript : KitScript
    {
        readonly DestinyData d;
        public PlasmaWallLineScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PlasmaWallLineArea" }; } }
        public override string Mechanism { get { return "line area (AreaObject); enemy contact (from the tick after spawn): leash debuff (Duration from the debuff)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!DestinyData.Enemy(target, o.Team) || ctx.NowMillis <= o.SpawnMillis) return;
            var seen = o.Get<HashSet<EntityId>>("hit", null); if (seen == null) o.Scratch["hit"] = seen = new HashSet<EntityId>();
            if (!seen.Add(target.Id)) return;
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), d.PlasmaWallLeash.Single("Duration"), "Leash");
            float lineDur = o.State.Float("Duration", 0); if (lineDur <= 0) lineDur = o.Type.Single("Duration");
            PlasmaWallLeashScript.LineEnd[target.Id] = o.SpawnMillis + (int)(lineDur * 1000);
            if (ctx.HasRite(o.Owner, d.SizzleRite) && !DestinyKit.Measured.SizzleOnBreak) d.Damage(ctx, o, target.Id, d.SizzleDamage, "Sizzle");
        }
    }

    /// <summary>PlasmaWallLeashDebuff (tether to the line). Bespoke: when the tether breaks (removed without payload before the line's Duration
    /// ends) the holder gets the snare (BuffType PlasmaWallSnareDebuff; Sizzle: SlowFactor 0.5 for BuffDuration 2 and Damage 10; base: line
    /// BuffDuration 1.5 at SlowFactor 0.25 [data only]).</summary>
    public sealed class PlasmaWallLeashScript : KitScript
    {
        readonly DestinyData d;
        public PlasmaWallLeashScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PlasmaWallLeashDebuff" }; } }
        public override string Mechanism { get { return "tether debuff; break (early removal): snare (+Sizzle damage)"; } }
        /// <summary>Leash holder -> world ms at which the line that leashed it ends (recorded by the line script; LastingPlasma changes the synced Duration).</summary>
        public static readonly Dictionary<EntityId, int> LineEnd = new Dictionary<EntityId, int>();
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!DestinyKit.Measured.LeashBreakSnares || reason != KitRemoveReason.Expired) return;
            int end; float lineLeft = LineEnd.TryGetValue(o.Target, out end) ? (end - ctx.NowMillis) / 1000f : d.PlasmaWallLineArea.Single("Duration") - o.AgeSeconds(ctx.NowMillis);
            if (lineLeft < 0.1f) return;   // ended with the line
            bool sizzle = ctx.HasRite(o.Owner, d.SizzleRite);
            d.Buff(ctx, o, o.Target, o.Type.TypeId("BuffType"), sizzle ? d.SizzleDuration : d.PlasmaWallLineArea.Single("BuffDuration"), "Slow", sizzle ? d.SizzleSlow : d.PlasmaWallSnare.Single("SlowFactor"));
            if (sizzle && DestinyKit.Measured.SizzleOnBreak) d.Damage(ctx, o, o.Target, d.SizzleDamage, "Sizzle");
        }
    }

    // ---------------------------------------------------------------- Plasma Prison (EX throw -> area)
    /// <summary>PlasmaPrison area (Duration 2.5). Bespoke contact (host area event from the tick after the spawn, once per enemy): PlasmaPrisonDebuff
    /// (synced Duration 0: lives with the area; BuffType 34 / BuffDuration 1.2 when the holder leaves [data only]).</summary>
    public sealed class PlasmaPrisonScript : KitScript
    {
        readonly DestinyData d;
        public PlasmaPrisonScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PlasmaPrison" }; } }
        public override string Mechanism { get { return "area (AreaObject); enemy inside (from the tick after spawn): PlasmaPrisonDebuff"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!DestinyData.Enemy(target, o.Team) || ctx.NowMillis <= o.SpawnMillis) return;
            var seen = o.Get<HashSet<EntityId>>("hit", null); if (seen == null) o.Scratch["hit"] = seen = new HashSet<EntityId>();
            if (!seen.Add(target.Id)) return;
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), 0, "Prison");
        }
    }

    /// <summary>PlasmaPrisonDebuff (tether to the prison). Bespoke: removed with the Triggered payload (the holder escaped) -> BuffType 34 for
    /// BuffDuration 1.2 [data only: not recorded] and, with Sizzle, Damage 10 (measured 1/1).</summary>
    public sealed class PlasmaPrisonDebuffScript : KitScript
    {
        readonly DestinyData d;
        public PlasmaPrisonDebuffScript(DestinyData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PlasmaPrisonDebuff" }; } }
        public override string Mechanism { get { return "prison tether; triggered (escape): BuffType for BuffDuration, Sizzle damage"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Triggered) return;
            if (DestinyKit.Measured.PrisonEscapeBuff) d.Buff(ctx, o, o.Target, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "PrisonEscape");
            if (ctx.HasRite(o.Owner, d.SizzleRite)) d.Damage(ctx, o, o.Target, d.SizzleDamage, "Sizzle");
        }
    }

    // ---------------------------------------------------------------- Pinball (ultimate dash with bounces)
    /// <summary>Piercing Dash (Movement; bounces = new Pinball / PinballLast objects). Bespoke contact (host event, once per enemy per object):
    /// Damage DamageList[k] (40/32/24/16/8, k counted over the whole ultimate: +1 per contact and +1 per bounce, v410; Bumper Ball +8 [data only]), FlyingStun (BuffTypeStun) 0.6 s.
    /// No knockback spawn (measured).</summary>
    public sealed class PinballScript : KitScript
    {
        readonly DestinyData d;
        public PinballScript(DestinyData d) { this.d = d; }
        static readonly Dictionary<EntityId, int[]> chain = new Dictionary<EntityId, int[]>();   // owner -> [contacts, last activity ms]
        public override string[] Types { get { return new[] { "Pinball", "PinballLast" }; } }
        public override string Mechanism { get { return "piercing Dash with bounces (Movement); contact: DamageList[k] over the ultimate (+BumperBall), FlyingStun"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            int[] c; if (!chain.TryGetValue(o.Owner, out c) || ctx.NowMillis - c[1] > 1500) chain[o.Owner] = c = new int[2];
            else if (DestinyKit.Measured.PinballBounceAdvances) c[0]++;   // a bounce inside the same ultimate
            c[1] = ctx.NowMillis;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!DestinyData.Enemy(target, o.Team)) return;
            var seen = o.Get<HashSet<EntityId>>("hit", null); if (seen == null) o.Scratch["hit"] = seen = new HashSet<EntityId>();
            if (!seen.Add(target.Id)) return;
            int[] c; if (!chain.TryGetValue(o.Owner, out c)) chain[o.Owner] = c = new int[2];
            var list = o.Type.FloatList("DamageList");
            int k = DestinyKit.Measured.PinballDamageList ? Math.Min(c[0], Math.Max(0, list.Length - 1)) : 0;
            c[0]++; c[1] = ctx.NowMillis;
            float dmg = list.Length > 0 ? (float)list[k] : o.Type.Single("MinDamage");
            if (ctx.HasRite(o.Owner, d.BumperBallRite)) dmg += d.BumperDamage;
            d.Damage(ctx, o, target.Id, dmg);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffTypeStun"), o.Type.Single("StunDuration"), "Stun");
            if (!DestinyKit.Measured.PinballKnockback) return;
            Vector2 me; if (!ctx.TryPosition(o.Owner, out me)) me = target.Position;
            d.Knockback(ctx, o, target, target.Position - me, o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"), o.Type.TypeId("KnockbackType"), "Pinball");
        }
    }
}
