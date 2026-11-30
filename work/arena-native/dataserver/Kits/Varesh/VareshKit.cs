// Varesh kit scripts on the data-driven host. NOTE: Varesh's retail folder is Characters\Inhibitor (champion type Inhibitor, 369797039 =
// roster ledger Varesh id). Only the bespoke residue lives here: projectile flights (Components Projectile), the Shatter / Crush throw
// landing (Strikes Throw), travel motion (Movement TravelBuff), the Wuju Reform counter (Effects Trance / DirectHitCounter) and buff
// timing come from the family components. Every number is a retail constant read from Gameplay.go.bin by name; measured rules are in
// VareshKit.Measured with the gate that settles them (outputs/Data host - Varesh kit gate.json; evidence = three v409 recordings in
// Battlerite\Old\409\ClientReplays of unknown provenance, gameplay identical to v410).
//
// The kit's core is the Corruption (HandOfCorruptionBuff, Weaken) / Judgement (HandOfJudgementBuff, Amplify) pair and the "Shatter
// consume": a Shatter landing (or the Wuju Reform landing, ShatterSpell) consumes both debuffs on each enemy it touches:
//   Judgement  -> +BonusDamage, Silence (BuffType) for BuffTypeDuration (Mute rite: SilenceDuration)
//   Corruption -> GradualSlow (BuffType2) for BuffType2Duration, Varesh heals BonusHealing
//
// Install: VareshKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using MathCore;

namespace DataHost.Kits.Varesh
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Inhibitor.</summary>
    public sealed class VareshData
    {
        public const string Folder = @"Characters\Inhibitor";
        public readonly RetailCatalog Cat;
        public readonly RetailType Corruption, Judgement, Shatter, Crush, InhibitorsGuard, WujuReformTrance, WujuReformFly, FervorBuff;
        public readonly int SilenceType, SlowType;
        public readonly float SilenceDuration, SlowDuration, ConsumeBonusDamage, ConsumeBonusHealing, JudgementAmplify, CorruptionWeaken;
        public readonly int MuteRite, WonderRite, FractureRite, RuinRite, AbsolutePowerRite, PerpetuityRite, FervorRite, DevastationRite, ReturnRite,
            ZealRite, CelerityRite, LawBenderRite, KineticCorruptionRite, SynergyRite, InhibitorRite;
        public readonly float MuteSilenceDuration, WonderHealth, FractureBonusDamage, PerpetuitySnareBonus, FervorDuration, DevastationBonusDamage,
            ZealHealing, ZealRadius, ZealDebuffDuration, KineticCorruptionDuration, SynergyBonusFactor, SynergyDuration;
        public readonly int FervorBuffType, ZealDebuffType, ZealConsumeType, KineticCorruptionDebuff;

        public VareshData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Corruption = T("HandOfCorruptionBuff"); Judgement = T("HandOfJudgementBuff"); Shatter = T("Shatter"); Crush = T("Crush");
            InhibitorsGuard = T("InhibitorsGuard"); WujuReformTrance = T("WujuReformTrance"); WujuReformFly = T("WujuReformFly"); FervorBuff = T("FervorBuff");
            SilenceType = Shatter.TypeId("BuffType"); SlowType = Shatter.TypeId("BuffType2");
            SilenceDuration = Shatter.Single("BuffTypeDuration"); SlowDuration = Shatter.Single("BuffType2Duration");
            ConsumeBonusDamage = Shatter.Single("BonusDamage"); ConsumeBonusHealing = Shatter.Single("BonusHealing");
            JudgementAmplify = Judgement.Single("AmplifyFactor"); CorruptionWeaken = Corruption.Single("WeakenFactor");
            var u = T("MuteUpgrade"); MuteRite = u.Id; MuteSilenceDuration = u.Single("SilenceDuration");
            u = T("WonderUpgrade"); WonderRite = u.Id; WonderHealth = u.Single("WonderHealth");
            u = T("FractureUpgrade"); FractureRite = u.Id; FractureBonusDamage = u.Single("BonusDamage");
            RuinRite = T("RuinUpgrade").Id; AbsolutePowerRite = T("AbsolutePowerUpgrade").Id; ReturnRite = T("ReturnUpgrade").Id;
            u = T("PerpetuityUpgrade"); PerpetuityRite = u.Id; PerpetuitySnareBonus = u.Single("SnareBonusDuration");
            u = T("FervorUpgrade"); FervorRite = u.Id; FervorDuration = u.Single("BuffDuration"); FervorBuffType = u.TypeId("BuffType");
            u = T("DevastationUpgrade"); DevastationRite = u.Id; DevastationBonusDamage = u.Single("BonusDamage");
            u = T("ZealNewUpgrade"); ZealRite = u.Id; ZealHealing = u.Single("ZealHealing"); ZealRadius = u.Single("ZealRadius"); ZealDebuffDuration = u.Single("ZealDebuffDuration");
            ZealDebuffType = u.TypeId("ZealDebuffType"); ZealConsumeType = u.TypeId("ZealConsumeType");
            CelerityRite = T("CelerityUpgrade").Id; LawBenderRite = T("LawBenderUpgrade").Id; InhibitorRite = T("InhibitorUpgrade").Id;
            u = T("KineticCorruptionUpgrade"); KineticCorruptionRite = u.Id; KineticCorruptionDuration = u.Single("DebuffDuration"); KineticCorruptionDebuff = u.TypeId("DebuffType");
            u = T("SynergyUpgrade"); SynergyRite = u.Id; SynergyBonusFactor = u.Single("BonusFactor"); SynergyDuration = u.Single("SynergyDuration");
        }

        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public bool Buffable(CharacterView c) { RetailType t; return IsCharacter(c) || (Cat.TryGet(c.TypeId, out t) && t.Is("Buffable")); }
        public bool Has(IKitContext ctx, EntityId target, int typeId) { return typeId != 0 && ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }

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
        public void EnergyOnce(IKitContext ctx, KitObject o, float amount)
        {
            if (VareshKit.Measured.ShatterEnergyOncePerObject) { if (o.Get("energy", false)) return; o.Scratch["energy"] = true; }
            Energy(ctx, o, amount);
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration = 0, string note = null)
        {
            if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Remove(IKitContext ctx, KitObject o, EntityId target, int typeId, string note)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = typeId, Cause = o.Id, Note = note });
        }

        /// <summary>The Shatter consume on one enemy (Shatter / Crush landing, Wuju Reform landing). Returns the bonus damage earned by a consumed
        /// Judgement (the caller adds it to its own hit). Measured: either Varesh's debuffs or anyone's (only one Varesh per team in the evidence).</summary>
        public float Consume(IKitContext ctx, KitObject o, CharacterView target, string note)
        {
            float bonus = 0;
            bool judged = Has(ctx, target.Id, Judgement.Id), corrupted = Has(ctx, target.Id, Corruption.Id);
            if (judged)
            {
                bonus += ConsumeBonusDamage;
                Remove(ctx, o, target.Id, Judgement.Id, note);
                float sd = ctx.HasRite(o.Owner, MuteRite) && VareshKit.Measured.MuteSetsSilenceDuration ? MuteSilenceDuration : SilenceDuration;
                Buff(ctx, o, target.Id, SilenceType, sd, note + ":Silence");
            }
            if (corrupted)
            {
                Remove(ctx, o, target.Id, Corruption.Id, note);
                float slow = SlowDuration + (ctx.HasRite(o.Owner, PerpetuityRite) ? PerpetuitySnareBonus : 0);
                Buff(ctx, o, target.Id, SlowType, slow, note + ":Slow");
                if (VareshKit.Measured.CorruptionConsumeHeals) Heal(ctx, o, o.Owner, ConsumeBonusHealing, note + ":Heal");
            }
            return bonus;
        }

        /// <summary>Characters whose position lies within r (+ SpellCollisionRadius when TargetRadiusInAreas) of c.</summary>
        public static IEnumerable<CharacterView> InCircle(IKitContext ctx, Vector2 c, float r, bool postMove)
        {
            foreach (var ch in ctx.Characters.ToList())
            {
                var p = ch.Position; if (postMove) { Vector2 q; if (ctx.TryPosition(ch.Id, out q)) p = q; }
                if (V2.Dist(p, c) <= r + (VareshKit.Measured.TargetRadiusInAreas ? ch.SpellCollisionRadius : 0)) yield return ch;
            }
        }
    }

    public static class VareshKit
    {
        public static VareshData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by VareshGate; defaults are the measured winners, see the report for alternative rates).</summary>
        public static class Measured
        {
            /// <summary>Shatter / Crush EnergyGain is credited once per object (first enemy character hit); false = per enemy character hit.
            /// Settled by v410 (2026-11-30): a Shatter hitting two dummies gives 10 (3/3 multi-hit ticks, 261130-053605); v409 had no multi-hit.</summary>
            public static bool ShatterEnergyOncePerObject = false;
            /// <summary>Fracture rite: every Shatter hit deals +BonusDamage (2): 14 on a corrupted target, 20 on a judged one (12 + 2 + 6).
            /// False = no bonus (data-only reading "Shatter gains charges").</summary>
            public static bool FractureAddsDamage = true;
            /// <summary>Mute rite: the Judgement consume Silence lasts SilenceDuration (1 s) instead of BuffTypeDuration (0.5 s).</summary>
            public static bool MuteSetsSilenceDuration = true;
            /// <summary>Consuming Corruption heals Varesh BonusHealing (6) per consumed target.</summary>
            public static bool CorruptionConsumeHeals = true;
            /// <summary>Wuju Reform landing applies the consume (ShatterSpell) with only the consume bonus damage (6 on a judged enemy) and no base Damage.</summary>
            public static bool WujuLandingConsumes = true;
            /// <summary>Wuju Reform landing knocks back every enemy within Radius (2) of the landing pose (KnockbackRange 3.5, 0.3 s, away from the centre).</summary>
            public static bool WujuLandingKnockback = true;
            /// <summary>Wuju Reform Fly lands at age >= PreWaitTime + Duration (0.8 s) minus this lead (s), post-move.</summary>
            public static float WujuLandLead = 0f;
            /// <summary>Kinetic Energy spawns its ImpactObject (Shatter) at TargetPosition when age >= PreWaitTime + Duration minus this lead (s).</summary>
            public static float KineticImpactLead = 0.1f;
            /// <summary>Kinetic Energy impacts early when the travel body touches an enemy (host travel contact; recorded hit effect on that tick).</summary>
            public static bool KineticImpactOnContact = true;
            /// <summary>Without a contact the impact Shatter is placed at Varesh's (post-move) pose instead of the travel TargetPosition (data-only:
            /// every Kinetic Energy in the evidence touched an enemy).</summary>
            public static bool KineticImpactAtOwner = false;
            /// <summary>A contact impact places the Shatter on the touched enemy's post-move pose (measured: 0.006 m median, 11/11).</summary>
            public static bool KineticImpactAtTarget = true;
            /// <summary>Hosts without a travel contact event: the script tests enemies within Radius (0.75) + SpellCollisionRadius + slack of Varesh's
            /// post-move pose once the PreWaitTime has passed.</summary>
            public static bool ScriptFindsKineticContact = false;
            public static float KineticContactSlack = 0f;
            /// <summary>Wuju Reform landing knockback ends KnockbackRange from the landing centre (push = 3.5 - distance; measured 1.6-2.0 m pushes);
            /// false = KnockbackRange from the target.</summary>
            public static bool WujuKnockbackFromCenter = true;
            /// <summary>Area tests add the target's SpellCollisionRadius to the radius.</summary>
            public static bool TargetRadiusInAreas = true;
            /// <summary>Kinetic Energy without an enemy contact still spawns its ImpactObject at the end of the travel (false = no impact; measured:
            /// releases whose travel touched nobody show no impact Shatter).</summary>
            public static bool KineticImpactWithoutContact = false;
            /// <summary>Hand projectiles: the debuff (Corruption / Judgement) is applied on every hit (refreshing = replace).</summary>
            public static bool HandAppliesDebuff = true;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(VareshKit).Assembly.GetTypes())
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
            Data = new VareshData(cat);
            Scripts.AddRange(new KitScript[] {
                new HandScript(Data), new ShatterScript(Data), new KineticEnergyScript(Data), new WujuTranceScript(Data), new WujuFlyScript(Data),
                new PowersCombinedScript(Data), new InhibitorsGuardScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Hands (M1 / M2 / EX M2 projectiles)
    /// <summary>Flight = Projectile (consumed by the first hit). Bespoke: Damage (+Devastation BonusDamage on Judgement / Punishment) and EnergyGain;
    /// the debuff(s) DebuffType / DebuffType2 for DebuffDuration; Hand of Punishment heals Varesh Healing (data-only).</summary>
    public sealed class HandScript : KitScript
    {
        readonly VareshData d;
        public HandScript(VareshData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HandOfCorruption", "HandOfJudgement", "HandOfPunishment" }; } }
        public override string Mechanism { get { return "Projectile flight; Damage+EnergyGain (+Devastation); DebuffType/DebuffType2 (Corruption / Judgement) DebuffDuration; Punishment heals Varesh"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!VareshData.Enemy(target, o.Team)) return;
            float dmg = o.Type.Single("Damage");
            if (o.Type.Name != "HandOfCorruption" && ctx.HasRite(o.Owner, d.DevastationRite)) dmg += d.DevastationBonusDamage;
            d.Damage(ctx, o, target.Id, dmg);
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (VareshKit.Measured.HandAppliesDebuff && d.Buffable(target))
            {
                float dur = o.Type.Single("DebuffDuration");
                d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), dur, "Debuff");
                d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType2"), dur, "Debuff2");
            }
            if (o.Type.Name == "HandOfCorruption" && ctx.HasRite(o.Owner, d.FervorRite)) d.Buff(ctx, o, o.Owner, d.FervorBuffType, d.FervorDuration, "Fervor");
            d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "Punishment");
        }
    }

    // ---------------------------------------------------------------- Shatter / Crush (Throw)
    /// <summary>Landing = Strikes Throw (TimeUntilHit 0.7 / 0.6, Radius 1.5 / 1.75; affected list). Bespoke per enemy: Damage 12 (+Fracture 2)
    /// + the consume (Judgement: +6 and Silence; Corruption: GradualSlow and Varesh heals 6); EnergyGain 5 per character hit (v410); Crush knocks back 5 m / 0.45 s.</summary>
    public sealed class ShatterScript : KitScript
    {
        readonly VareshData d;
        public ShatterScript(VareshData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Shatter", "Crush" }; } }
        public override string Mechanism { get { return "Throw landing (Strikes); Damage (+Fracture) + Shatter consume (Judgement +BonusDamage, Silence; Corruption GradualSlow, heal BonusHealing); EnergyGain per character hit; Crush knockback"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!VareshData.Enemy(target, o.Team)) return;
            float dmg = o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.FractureRite) && VareshKit.Measured.FractureAddsDamage ? d.FractureBonusDamage : 0);
            dmg += d.Consume(ctx, o, target, o.Type.Name);
            d.Damage(ctx, o, target.Id, dmg);
            if (d.IsCharacter(target)) d.EnergyOnce(ctx, o, o.Type.Single("EnergyGain"));
            int kt = o.Type.TypeId("KnockbackType"); float kr = o.Type.Single("KnockbackRange");
            if (kt != 0 && kr > 0)
            {
                Vector2 q = target.Position; ctx.TryPosition(target.Id, out q);
                var dir = q - at; if (V2.Len(dir) < 1e-3f) dir = ctx.AimOf(o.Owner) ?? new Vector2(1, 0); dir = V2.Norm(dir);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = kt, Duration = o.Type.Single("KnockbackDuration"), Amount = kr,
                    Direction = dir, Position = q + dir * kr, Cause = o.Id, AbilityType = o.AbilityType });
            }
        }
    }

    // ---------------------------------------------------------------- Kinetic Energy (EX travel)
    /// <summary>TravelBuff = Movement (fixed 7 m, PreWaitTime 0.6, Duration 0.3). Bespoke: spawns ImpactObject (Shatter) at TargetPosition shortly before
    /// arrival (measured lead); Kinetic Corruption rite (data-only, not in evidence) is a cooldown + debuff rule.</summary>
    public sealed class KineticEnergyScript : KitScript
    {
        readonly VareshData d;
        public KineticEnergyScript(VareshData d) { this.d = d; }
        public override string[] Types { get { return new[] { "KineticEnergyTravel" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); impact = first enemy contact of the travel body (host event) or age PreWaitTime+Duration-lead: spawns ImpactObject Shatter at Varesh's pose"; } }
        /// <summary>Host travel contact (the travel body touched an enemy): the impact happens now.</summary>
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!VareshKit.Measured.KineticImpactOnContact || target.Team == o.Team) return;
            Vector2 q = target.Position; ctx.TryPosition(target.Id, out q);
            Impact(ctx, o, VareshKit.Measured.KineticImpactAtTarget ? q : (Vector2?)null);
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (o.Get("impact", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            float at = o.Type.Single("PreWaitTime") + dur - VareshKit.Measured.KineticImpactLead;
            if (VareshKit.Measured.ScriptFindsKineticContact && ctx.NowMillis - o.SpawnMillis >= o.Type.Single("PreWaitTime") * 1000 - 0.5f)
            {
                Vector2 p; if (ctx.TryPosition(o.Owner, out p))
                    foreach (var c in ctx.Characters.ToList())
                    {
                        if (!VareshData.Enemy(c, o.Team)) continue;
                        Vector2 q = c.Position; ctx.TryPosition(c.Id, out q);
                        if (V2.Dist(p, q) <= o.Type.Single("Radius") + c.SpellCollisionRadius + VareshKit.Measured.KineticContactSlack) { Impact(ctx, o, VareshKit.Measured.KineticImpactAtTarget ? q : (Vector2?)null); return; }
                    }
            }
            if (!VareshKit.Measured.KineticImpactWithoutContact || ctx.NowMillis - o.SpawnMillis < at * 1000 - 0.5f) return;
            Impact(ctx, o, null);
        }
        void Impact(IKitContext ctx, KitObject o, Vector2? at)
        {
            if (o.Get("impact", false)) return;
            o.Scratch["impact"] = true;
            int imp = o.Type.TypeId("ImpactObject"); if (imp == 0) return;
            var tp = o.State.Vec("TargetPosition");
            Vector2 p; if (at.HasValue) tp = at.Value; else if (VareshKit.Measured.KineticImpactAtOwner && ctx.TryPosition(o.Owner, out p)) tp = p;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = o.Owner, TypeId = imp, Position = tp, Direction = o.State.Vec("Direction"), Cause = o.Id, AbilityType = o.AbilityType });
        }
    }

    // ---------------------------------------------------------------- Wuju Reform (counter trance + fly)
    /// <summary>Trance = Effects (Channeling, DirectHitCounter, Duration 1.2). Bespoke on a negated direct hit: EnergyGain 5 and the TriggerBuff
    /// (WujuReformFly; recast variant WujuReformFlyRecast) on Varesh; the trance ends (Triggered).</summary>
    public sealed class WujuTranceScript : KitScript
    {
        readonly VareshData d;
        public WujuTranceScript(VareshData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WujuReformTrance", "WujuReformBuffRecast" }; } }
        public override string Mechanism { get { return "Trance counter (Effects); on a negated hit: EnergyGain, TriggerBuff (WujuReformFly) on Varesh, RemoveSelf"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit)
        {
            if (o.Get("triggered", false)) return;
            o.Scratch["triggered"] = true;
            d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            d.Buff(ctx, o, o.Owner, o.Type.TypeId("TriggerBuff"), 0, "WujuTrigger");
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = o.Owner, Cause = o.Id, Note = KitRemoveReason.Triggered });
        }
    }

    /// <summary>Fly = Movement TravelBuff (PreWaitTime 0.6, Duration 0.2, PostWaitTime 0.05). Bespoke landing (age >= PreWaitTime + Duration, post-move):
    /// every enemy within Radius 2 is knocked back KnockbackRange 3.5 / 0.3 s away from the landing pose and gets the Shatter consume (ShatterSpell)
    /// without Shatter's base damage.</summary>
    public sealed class WujuFlyScript : KitScript
    {
        readonly VareshData d;
        public WujuFlyScript(VareshData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WujuReformFly", "WujuReformFlyRecast" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); landing: Radius knockback + Shatter consume (ShatterSpell; bonus damage only)"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            float at = o.Type.Single("PreWaitTime") + dur - VareshKit.Measured.WujuLandLead;
            if (ctx.NowMillis - o.SpawnMillis < at * 1000 - 0.5f) return;
            o.Scratch["landed"] = true;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float r = o.Type.Single("Radius");
            foreach (var c in VareshData.InCircle(ctx, p, r, true))
            {
                if (!VareshData.Enemy(c, o.Team)) continue;
                Vector2 q = c.Position; ctx.TryPosition(c.Id, out q);
                float bonus = VareshKit.Measured.WujuLandingConsumes ? d.Consume(ctx, o, c, "WujuLanding") : 0;
                d.Damage(ctx, o, c.Id, bonus, "WujuConsume");
                if (VareshKit.Measured.WujuLandingKnockback)
                {
                    var dir = q - p; if (V2.Len(dir) < 1e-3f) dir = o.State.Vec("Direction"); dir = V2.Norm(dir);
                    float kr = o.Type.Single("KnockbackRange");
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = c.Id, TypeId = o.Type.TypeId("KnockbackType"), Duration = o.Type.Single("KnockbackDuration"),
                        Amount = VareshKit.Measured.WujuKnockbackFromCenter ? Math.Max(0, kr - V2.Dist(q, p)) : kr, Direction = dir,
                        Position = VareshKit.Measured.WujuKnockbackFromCenter ? p + dir * kr : q + dir * kr, Cause = o.Id, AbilityType = o.AbilityType });
                }
            }
        }
    }

    // ---------------------------------------------------------------- Powers Combined (ultimate travel + recasts)
    /// <summary>Fly = Movement TravelBuff (6.5 m; recasts PowersCombinedFly2 by the cast pipeline, MaxRecasts 2, Absolute Power 3). Bespoke: each enemy
    /// the travel body touches (host contact) takes Damage 24 once per fly and gets Judgement + Corruption for DebuffDuration.</summary>
    public sealed class PowersCombinedScript : KitScript
    {
        readonly VareshData d;
        public PowersCombinedScript(VareshData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PowersCombinedFly1", "PowersCombinedFly2" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); host travel contacts: Damage once per fly + DebuffType/DebuffType2 (Judgement, Corruption) DebuffDuration"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!VareshData.Enemy(target, o.Team)) return;
            var seen = o.Get<HashSet<EntityId>>("dealt", null); if (seen == null) o.Scratch["dealt"] = seen = new HashSet<EntityId>();
            if (!seen.Add(target.Id)) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (!d.Buffable(target)) return;
            float dur = o.Type.Single("DebuffDuration");
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), dur, "Debuff");
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType2"), dur, "Debuff2");
        }
    }

    // ---------------------------------------------------------------- Inhibitor's Guard (ally / self shield)
    /// <summary>Buff applied by the SingleTarget cast object (Effects). Bespoke: Shield ShieldAmount (+Wonder WonderHealth) on the holder for the
    /// buff's Duration.</summary>
    public sealed class InhibitorsGuardScript : KitScript
    {
        readonly VareshData d;
        public InhibitorsGuardScript(VareshData d) { this.d = d; }
        public override string[] Types { get { return new[] { "InhibitorsGuard" }; } }
        public override string Mechanism { get { return "Shield buff (Effects); ShieldAmount + Wonder WonderHealth on the holder"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            float amt = o.Type.Single("ShieldAmount") + (ctx.HasRite(o.Owner, d.WonderRite) ? d.WonderHealth : 0);
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = o.Target, Amount = amt, Duration = dur, Cause = o.Id, AbilityType = o.AbilityType });
        }
    }
}
