// Croak kit scripts on the data-driven host. NOTE: Croak's retail folder is Characters\Ranid (champion type Ranid, 1208445212 =
// roster ledger Croak id). Only the bespoke residue lives here: melee hit lists (Strikes Melee), the Toxin Muck throw landing (Strikes
// Throw), travel / dash motion (Movement TravelBuff / Dash), buff timing (Effects, Ticks) come from the family components. Every number
// is a retail constant read from Gameplay.go.bin by name; measured rules are in CroakKit.Measured with the gate that settles them
// (outputs/Data host - Croak kit gate.json; evidence = the five v409 recordings, gameplay identical to v410).
//
// Install: CroakKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using MathCore;

namespace DataHost.Kits.Croak
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Ranid.</summary>
    public sealed class CroakData
    {
        public const string Folder = @"Characters\Ranid";
        public readonly RetailCatalog Cat;
        public readonly RetailType Toxin, ToxinBlades, NewCamouflage, LesserNewCamouflage, BladeStrikeHasteBuff, TwinStrikesBuff, VenomWindDebuff,
            VenomWindMomentumBuff, VenomStrikeDebuff, FrogStrikeBuff, SlipperySkinBuff, SludgeSpitDebuff, GradualHaste;
        public readonly int CamouflageAbility, StunType;
        public readonly int MendingToxinRite, TwinStrikesRite, JungleToadRite, VenomStrikeRite, NoxiousReactionRite, TrickeryRite, ToxinTippedRite,
            MomentumRite, LethalToxinsRite, TimeToStrikeRite, SlipperySkinRite, MaimingCutRite, InvisibleLeapRite, ExpendRite, CutToTheChaseRite,
            FrogSliceRite, FrogSliceNewRite, FrogStrikeRite, SpitSpitSpitRite;
        public readonly float MendingHealingBonus, TwinStrikesDuration, JungleToadHealing, NoxiousReactionDuration, TrickeryReduction,
            ToxinTippedDuration, ToxinTippedBonus, LethalBonusDamage, LethalSlowFactor, TimeToStrikeDuration, TimeToStrikeFactor, SlipperyDuration,
            MaimingDuration, InvisibleLeapDuration, CutToTheChaseBonus, FrogSliceNewBonus, FrogStrikeBonus, FrogStrikeDuration, FrogSliceWeakenDuration;
        public readonly int NoxiousReactionBuff, MaimingBuff, FrogStrikeDebuff, FrogSliceWeaken;

        public CroakData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Toxin = T("Toxin"); ToxinBlades = T("ToxinBlades"); NewCamouflage = T("NewCamouflage"); LesserNewCamouflage = T("LesserNewCamouflage");
            BladeStrikeHasteBuff = T("BladeStrikeHasteBuff"); TwinStrikesBuff = T("TwinStrikesBuff"); VenomWindDebuff = T("VenomWindDebuff");
            VenomWindMomentumBuff = T("VenomWindMomentumBuff"); VenomStrikeDebuff = T("VenomStrikeUpgradeDebuff"); FrogStrikeBuff = T("FrogStrikeBuff");
            SlipperySkinBuff = T("SlipperySkinBuff"); SludgeSpitDebuff = T("SludgeSpitDebuff");
            GradualHaste = NewCamouflage.TypeRef("GradualHaste");
            CamouflageAbility = NewCamouflage.TypeId("CamouflageAbility");
            StunType = T("BladeStrikeCharged").TypeId("BuffType");
            var u = T("MendingToxinUpgrade"); MendingToxinRite = u.Id; MendingHealingBonus = u.Single("HealingBonus");
            u = T("TwinStrikesUpgrade"); TwinStrikesRite = u.Id; TwinStrikesDuration = u.Single("TwinStrikesDuration");
            u = T("JungleToadUpgrade"); JungleToadRite = u.Id; JungleToadHealing = u.Single("JungleToadHealing");
            u = T("VenomStrikeUpgrade"); VenomStrikeRite = u.Id;
            u = T("NoxiousReactionUpgrade"); NoxiousReactionRite = u.Id; NoxiousReactionDuration = u.Single("NoxiousReactionDebuffDuration"); NoxiousReactionBuff = u.TypeId("NoxiousReactionDebuffType");
            u = T("TrickeryUpgrade"); TrickeryRite = u.Id; TrickeryReduction = u.Single("TrickeryCooldownReduction");
            u = T("ToxinTippedUpgrade"); ToxinTippedRite = u.Id; ToxinTippedDuration = u.Single("Duration"); ToxinTippedBonus = u.Single("FrenzyBonusDamage");
            u = T("MomentumUpgrade"); MomentumRite = u.Id;
            u = T("LethalToxinsUpgrade"); LethalToxinsRite = u.Id; LethalBonusDamage = u.Single("DurationBonusDamage"); LethalSlowFactor = u.Single("SlowFactor");
            u = T("TimeToStrikeUpgrade"); TimeToStrikeRite = u.Id; TimeToStrikeDuration = u.Single("HasteDuration"); TimeToStrikeFactor = u.Single("HasteFactor");
            u = T("SlipperySkinUpgrade"); SlipperySkinRite = u.Id; SlipperyDuration = u.Single("Duration");
            u = T("MaimingCutUpgrade"); MaimingCutRite = u.Id; MaimingDuration = u.Single("DebuffDuration"); MaimingBuff = u.TypeId("DebuffType");
            u = T("InvisibleLeapUpgrade"); InvisibleLeapRite = u.Id; InvisibleLeapDuration = u.Single("BuffDuration");
            u = T("ExpendUpgrade"); ExpendRite = u.Id;
            u = T("CutToTheChaseUpgrade"); CutToTheChaseRite = u.Id; CutToTheChaseBonus = u.Single("BonusDuration");
            u = T("FrogSliceUpgrade"); FrogSliceRite = u.Id; FrogSliceWeaken = u.TypeId("WeakenType"); FrogSliceWeakenDuration = u.Single("WeakenDuration");
            u = T("FrogSliceNewUpgrade"); FrogSliceNewRite = u.Id; FrogSliceNewBonus = u.Single("BonusDamage");
            u = T("FrogStrikeUpgrade"); FrogStrikeRite = u.Id; FrogStrikeBonus = u.Single("BonusDamage"); FrogStrikeDebuff = u.TypeId("DebuffType"); FrogStrikeDuration = u.Single("DebuffDuration");
            SpitSpitSpitRite = T("SpitSpitSpitUpgrade").Id;
        }

        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        /// <summary>Measured: EnergyGain, Toxin and the charged-strike side effects apply to characters (champions, ArenaDummy), not to
        /// other objects with Health (MirrorImage clones take the damage only).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public bool Has(IKitContext ctx, EntityId target, int typeId) { return typeId != 0 && ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        /// <summary>Croak is stealthed: NewCamouflage or LesserNewCamouflage (Invisible Leap) lives on him.</summary>
        public bool Stealthed(IKitContext ctx, EntityId owner) { return Has(ctx, owner, NewCamouflage.Id) || Has(ctx, owner, LesserNewCamouflage.Id); }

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
        /// <summary>EnergyGain once per object (measured on Toxin Muck: two enemies in the landing give 5, not 10).</summary>
        public void EnergyOnce(IKitContext ctx, KitObject o, float amount)
        {
            if (CroakKit.Measured.EnergyOncePerObject) { if (o.Get("energy", false)) return; o.Scratch["energy"] = true; }
            Energy(ctx, o, amount);
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration = 0, string note = null, float amount = 0)
        {
            if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Remove(IKitContext ctx, KitObject o, EntityId target, int typeId, string note)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = typeId, Cause = o.Id, Note = note });
        }
        /// <summary>Toxin on an enemy character (Duration from data, 5 s). Measured: MirrorImage clones and RiteOfDeathNightObject get none;
        /// ThePrestige (same Buffable data as MirrorImage) did get one on 2 landings: not modelled.</summary>
        public void ApplyToxin(IKitContext ctx, KitObject o, CharacterView target, string note) { if (IsCharacter(target)) Buff(ctx, o, target.Id, Toxin.Id, Toxin.Single("Duration"), note); }
        public bool Buffable(CharacterView c) { RetailType t; return IsCharacter(c) || (Cat.TryGet(c.TypeId, out t) && t.Is("Buffable")); }

        /// <summary>Characters whose circle (SpellCollisionRadius) touches the circle (<paramref name="c"/>, <paramref name="r"/>).</summary>
        public static IEnumerable<CharacterView> InCircle(IKitContext ctx, Vector2 c, float r, bool postMove)
        {
            foreach (var ch in ctx.Characters)
            {
                var p = ch.Position; if (postMove) { Vector2 q; if (ctx.TryPosition(ch.Id, out q)) p = q; }
                if (V2.Dist(p, c) <= r + (CroakKit.Measured.TargetRadiusInAreas ? ch.SpellCollisionRadius : 0)) yield return ch;
            }
        }
    }

    public static class CroakKit
    {
        public static CroakData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by CroakGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>BladeStrikeCharged applies its Stun (BuffType, StunDuration) only when Croak was stealthed at the release.</summary>
            public static bool ChargedStunOnlyFromStealth = true;
            /// <summary>BladeStrikeCharged grants AttackHasteBuff only when it hits an enemy character (else on every release).</summary>
            public static bool ChargedHasteOnlyOnHit = true;
            /// <summary>Frog Leap lands (area hit, RecastBuff, TwinStrikesBuff, JungleToad) on the first tick where age >= Duration (0.55 s),
            /// post-move; the object lives on for PostWaitTime. False = on the removal tick.</summary>
            public static bool LeapLandsAtDuration = true;
            /// <summary>Jungle Toad heals only when the landing hits an enemy.</summary>
            public static bool JungleToadOnlyOnHit = true;
            /// <summary>Frog Leap landing area is a cone (Radius, Angle around the synced leap Direction, vs the target's SpellCollisionRadius;
            /// RetailGeometry.Cone as melee) at the post-move landing pose; false = a circle of Radius.</summary>
            public static bool LeapCone = true;
            /// <summary>Frog Leap hits at most one enemy (373 v409 landings: never two recorded hit effects; 9 landings with two cone candidates).</summary>
            public static bool LeapSingleTarget = true;
            /// <summary>Single-target pick: smallest angle to the leap Direction (true) or nearest (false).</summary>
            public static bool LeapPickByAngle = true;
            /// <summary>Piercing dash contacts are host events (OnHit). True = the script finds them itself with DashSweep in OnTick (hosts
            /// without a piercing-dash contact finder). The DashSweep rule: start of a tick (pre-move) on the owner's previous step.</summary>
            public static bool ScriptSweepsDashContacts = false;
            /// <summary>Area tests (Frog Leap landing, Venom Wind burst) add the target's SpellCollisionRadius to Radius (measured false: a 2.28 m miss at Radius 1.6 + 0.7).</summary>
            public static bool TargetRadiusInAreas = false;
            /// <summary>Dash contacts add the target's SpellCollisionRadius to Radius.</summary>
            public static bool TargetRadiusInDashes = false;
            /// <summary>Extra contact slack added to the dash contact radius.</summary>
            public static float DashSlack = 0.3f;
            /// <summary>EnergyGain is credited once per object (first enemy character hit); false = per enemy character hit (measured: Toxin
            /// Muck on two enemies gives 10).</summary>
            public static bool EnergyOncePerObject = false;
            /// <summary>Toxin Muck heals Croak Healing per enemy damaged in the landing (characters and objects: two targets = +12); allies are not healed.
            /// False = allies and Croak inside the area are healed Healing.</summary>
            public static bool MuckHealsOwnerPerHit = true;
            /// <summary>Toxin Tipped rite: while Toxin Blades lives each Blade Strike hit deals FrenzyBonusDamage more (9 = 6 + 2 + 1).</summary>
            public static bool ToxinTippedBonus = true;
            /// <summary>Toxin Blades: each Blade Strike hit on an enemy character heals Croak BonusHealing.</summary>
            public static bool ToxinBladesHeal = true;
            /// <summary>ToxinBlades: Blade Strike hits apply Toxin while the buff lives.</summary>
            public static bool ToxinBladesApplyToxin = true;
            /// <summary>Toxin tick magnitude = (Damage + LethalToxins DurationBonusDamage) / TickCount (3 with Lethal Toxins, 2 without); false = Damage per tick.</summary>
            public static bool ToxinDamageSplit = true;
            /// <summary>Mending Toxin: every enemy Toxin tick heals Croak (Healing + HealingBonus) / TickCount (4).</summary>
            public static bool MendingHealsOwner = true;
            /// <summary>Venom Wind debuff: ticks on the frame after the spawn (impact) and when age reaches these times (s, measured: 26 and
            /// 54 world ticks after the spawn in 4/4 windows; nominal TickOnImpact times would be 1.0 and 2.0), then AreaDamage to every enemy
            /// within Radius of the holder on the Duration expiry.</summary>
            public static float VenomTick1 = 0.87f, VenomTick2 = 1.81f;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(CroakKit).Assembly.GetTypes())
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
            Data = new CroakData(cat);
            Scripts.AddRange(new KitScript[] {
                new BladeStrikeScript(Data), new BladeStrikeChargedScript(Data), new ToxinMuckScript(Data), new ToxinScript(Data),
                new FrogLeapScript(Data), new LungeScript(Data), new VenomWindScript(Data), new VenomWindDebuffScript(Data),
                new CamouflageScript(Data), new TwinStrikesBuffScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
            // Family exception (Strikes Throw): ToxinMuck has Damage and Healing, so its landing affects enemies and allies (Croak included);
            // the default rule (Healing > 0 && Damage <= 0 => allies) would list enemies only.
            foreach (var t in cat.FindAll("ToxinMuck"))
                DataHost.Strikes.StrikeRules.Register(t.Id, new DataHost.Strikes.StrikeRule { Name = "ToxinMuck", Affects = DataHost.Strikes.Relation.Enemies | DataHost.Strikes.Relation.AlliesAndSelf,
                    Note = "Croak kit: landing damages enemies and heals allies + self (AllowSelfCast)" });
        }
    }

    // ---------------------------------------------------------------- Blade Flurry (BladeStrike, BladeStrikeSecond, stealth/legacy variants)
    /// <summary>Melee hit list = Strikes Melee. Bespoke: +ToxinBlades.BonusDamage and Toxin on hit while Toxin Blades lives on Croak;
    /// +TwinStrikesBuff.BonusDamage for its MaxHits hits (Twin Strikes rite, buff consumed after the last).</summary>
    public sealed class BladeStrikeScript : KitScript
    {
        readonly CroakData d;
        public BladeStrikeScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BladeStrike", "BladeStrikeSecond", "BladeFlurry_01", "BladeFlurry_02", "BladeFlurry_03", "BladeFlurry_04", "BladeFlurry_Camouflage", "BladeFlurry_Deceit", "BladeFlurry_DeceitAlt" }; } }
        public override string Mechanism { get { return "Melee hit list (Strikes); Damage+EnergyGain; +ToxinBlades BonusDamage and Toxin while Toxin Blades lives; +TwinStrikesBuff BonusDamage (MaxHits, consumed)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!CroakData.Enemy(target, o.Team)) return;
            BladeHit.Apply(ctx, o, target, d, o.Type.Single("Damage"));
        }
    }

    /// <summary>Shared Blade Strike hit: Damage (+Toxin Blades, +Twin Strikes), EnergyGain (characters), Toxin Blades Toxin.</summary>
    static class BladeHit
    {
        public static void Apply(IKitContext ctx, KitObject o, CharacterView target, CroakData d, float dmg)
        {
            bool chr = d.IsCharacter(target);
            bool blades = d.Has(ctx, o.Owner, d.ToxinBlades.Id);
            if (blades) dmg += d.ToxinBlades.Single("BonusDamage") + (CroakKit.Measured.ToxinTippedBonus && ctx.HasRite(o.Owner, d.ToxinTippedRite) ? d.ToxinTippedBonus : 0);
            var twin = ctx.BuffsOn(o.Owner).Where(b => b.TypeId == d.TwinStrikesBuff.Id).Select(b => (KitBuffView?)b).FirstOrDefault();
            if (twin.HasValue) { dmg += d.TwinStrikesBuff.Single("BonusDamage"); TwinStrikesBuffScript.Hit(ctx, o, twin.Value, d); }
            d.Damage(ctx, o, target.Id, dmg);
            if (chr) d.EnergyOnce(ctx, o, o.Type.Single("EnergyGain"));
            if (blades && CroakKit.Measured.ToxinBladesApplyToxin) d.ApplyToxin(ctx, o, target, "ToxinBlades");
            if (blades && chr && CroakKit.Measured.ToxinBladesHeal) d.Heal(ctx, o, o.Owner, d.ToxinBlades.Single("BonusHealing"), "ToxinBlades");
        }
    }

    // ---------------------------------------------------------------- Charged Blade Strike (Rage)
    /// <summary>Melee hit list = Strikes. Bespoke: on its first enemy hit Croak gains AttackHasteBuff (slot 1 -> BladeStrikeHasteAbility) for
    /// AttackHasteDuration; per enemy hit Damage+EnergyGain (+Toxin Blades bonus and Toxin); from stealth (CamouflageType live at release)
    /// Stun StunDuration and the Venom Strike debuff.</summary>
    public sealed class BladeStrikeChargedScript : KitScript
    {
        readonly CroakData d;
        public BladeStrikeChargedScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BladeStrikeCharged" }; } }
        public override string Mechanism { get { return "Melee hit list (Strikes); first hit: AttackHasteBuff on Croak; hit Damage+EnergyGain (+Toxin Blades); from stealth Stun + VenomStrike debuff"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            o.Scratch["stealth"] = d.Stealthed(ctx, o.Owner);
            if (!CroakKit.Measured.ChargedHasteOnlyOnHit) Haste(ctx, o);
        }
        void Haste(IKitContext ctx, KitObject o)
        {
            if (o.Get("haste", false)) return; o.Scratch["haste"] = true;
            d.Buff(ctx, o, o.Owner, o.Type.TypeId("AttackHasteBuff"), o.Type.Single("AttackHasteDuration"), "AttackHaste");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (!CroakData.Enemy(target, o.Team)) return;
            bool stealth = o.Get("stealth", false), chr = d.IsCharacter(target);
            if (chr) Haste(ctx, o);
            BladeHit.Apply(ctx, o, target, d, o.Type.Single("Damage"));
            if (!chr) return;
            if (stealth || !CroakKit.Measured.ChargedStunOnlyFromStealth) d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("StunDuration"), "Stun");
            if (stealth && ctx.HasRite(o.Owner, d.VenomStrikeRite)) d.Buff(ctx, o, target.Id, d.VenomStrikeDebuff.Id, d.VenomStrikeDebuff.Single("Duration"), "VenomStrike");
        }
    }

    // ---------------------------------------------------------------- Toxin Muck (Throw)
    /// <summary>Throw landing (Strikes Throw: TimeUntilHit 0.8, Radius 2, AllowSelfCast; kit rule: enemies + allies). Bespoke: enemies take
    /// Damage + Toxin (characters) and Croak gains EnergyGain once; allies and Croak are healed Healing.</summary>
    public sealed class ToxinMuckScript : KitScript
    {
        readonly CroakData d;
        public ToxinMuckScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ToxinMuck" }; } }
        public override string Mechanism { get { return "Throw landing (Strikes Throw affected list); enemy: Damage+Toxin, EnergyGain once; ally/self: Healing"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.IsDead) return;
            if (target.Team != o.Team)
            {
                if (target.IsUnHitable) return;
                d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
                if (CroakKit.Measured.MuckHealsOwnerPerHit) d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "MuckDrain");
                d.ApplyToxin(ctx, o, target, "Muck");
                if (d.IsCharacter(target)) d.EnergyOnce(ctx, o, o.Type.Single("EnergyGain"));
            }
            else if (!CroakKit.Measured.MuckHealsOwnerPerHit) d.Heal(ctx, o, target.Id, o.Type.Single("Healing"));
        }
    }

    /// <summary>Toxin buff: Ticks component (TickCount 4 over Duration 5, not on impact, destroyed after the last tick). Bespoke (measured):
    /// the holder takes (Damage + Lethal Toxins DurationBonusDamage) / TickCount per tick; Mending Toxin heals Croak
    /// (Healing + HealingBonus) / TickCount per tick.</summary>
    public sealed class ToxinScript : KitScript
    {
        readonly CroakData d;
        public ToxinScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Toxin" }; } }
        public override string Mechanism { get { return "Ticks (Effects): holder (Damage+LethalToxins)/TickCount per tick; MendingToxin heals Croak (Healing+HealingBonus)/TickCount"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            int count = o.Type.Int("TickCount");
            int n = KitTicks.Due(o, ctx, dur, count, o.Type.Bool("TickOnImpact"), true);
            if (n <= 0) return;
            var holder = ctx.Characters.FirstOrDefault(c => c.Id == o.Target);
            if (holder.Id != o.Target || holder.IsDead) return;
            bool lethal = ctx.HasRite(o.Owner, d.LethalToxinsRite), mending = ctx.HasRite(o.Owner, d.MendingToxinRite);
            float dmg = o.Type.Single("Damage") + (lethal ? d.LethalBonusDamage : 0);
            if (CroakKit.Measured.ToxinDamageSplit) dmg /= Math.Max(1, count);
            float heal = (o.Type.Single("Healing") + d.MendingHealingBonus) / Math.Max(1, count);
            for (int i = 0; i < n; i++)
            {
                d.Damage(ctx, o, o.Target, dmg, "tick");
                if (mending && CroakKit.Measured.MendingHealsOwner) d.Heal(ctx, o, o.Owner, heal, "MendingToxin");
            }
        }
    }

    // ---------------------------------------------------------------- Frog Leap (TravelBuff + recast)
    /// <summary>TravelBuff leap = Movement (TargetPosition from data, Duration 0.55, PostWaitTime 0.15). Bespoke landing (first tick with
    /// age >= Duration, post-move): enemies within Radius of the landing pose take Damage + EnergyGain (once); Twin Strikes rite grants
    /// TwinStrikesBuff; Jungle Toad heals Croak JungleToadHealing; Maiming Cut debuff on hit.</summary>
    public sealed class FrogLeapScript : KitScript
    {
        readonly CroakData d;
        public FrogLeapScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "FrogLeap", "FrogLeapRecast" }; } }
        public override string Mechanism { get { return "TravelBuff leap (Movement); landing at Duration: Radius area Damage+EnergyGain; TwinStrikesBuff, JungleToad heal, MaimingCut"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { o.Scratch["stealth"] = d.Stealthed(ctx, o.Owner); }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (!CroakKit.Measured.LeapLandsAtDuration || o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")); if (dur <= 0) dur = o.Type.Single("Duration");
            if (ctx.NowMillis - o.SpawnMillis >= dur * 1000 - 0.5f) Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!CroakKit.Measured.LeapLandsAtDuration && !o.Get("landed", false) && reason != KitRemoveReason.Interrupted) Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            o.Scratch["landed"] = true;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            float dmg = o.Type.Single("Damage");
            bool hit = false;
            var dir = o.State.Vec("Direction"); if (V2.Len(dir) < 0.1f) dir = ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            float r = o.Type.Single("Radius"), ang = o.Type.Single("Angle");
            var cands = new List<KeyValuePair<float, CharacterView>>();
            foreach (var c in ctx.Characters.ToList())
            {
                if (!CroakData.Enemy(c, o.Team)) continue;
                Vector2 q = c.Position; ctx.TryPosition(c.Id, out q);
                if (ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                bool inside = CroakKit.Measured.LeapCone && ang > 0 ? DataHost.Strikes.RetailGeometry.Cone(p, r, V2.Norm(dir), ang, q, c.SpellCollisionRadius)
                    : V2.Dist(q, p) <= r + (CroakKit.Measured.TargetRadiusInAreas ? c.SpellCollisionRadius : 0);
                if (!inside) continue;
                if (CroakKit.Measured.LeapSingleTarget) { float key = CroakKit.Measured.LeapPickByAngle ? DataHost.Strikes.RetailGeometry.AngleDeg(dir, q - p) : V2.Dist(q, p); cands.Add(new KeyValuePair<float, CharacterView>(key, c)); continue; }
                hit = true;
                d.Damage(ctx, o, c.Id, dmg);
                if (!d.IsCharacter(c)) continue;
                d.EnergyOnce(ctx, o, o.Type.Single("EnergyGain"));
                if (ctx.HasRite(o.Owner, d.MaimingCutRite)) d.Buff(ctx, o, c.Id, d.MaimingBuff, d.MaimingDuration, "MaimingCut");
            }
            if (cands.Count > 0)
            {
                var c = cands.OrderBy(kv => kv.Key).First().Value; hit = true;
                d.Damage(ctx, o, c.Id, dmg);
                if (d.IsCharacter(c))
                {
                    d.EnergyOnce(ctx, o, o.Type.Single("EnergyGain"));
                    if (ctx.HasRite(o.Owner, d.MaimingCutRite)) d.Buff(ctx, o, c.Id, d.MaimingBuff, d.MaimingDuration, "MaimingCut");
                }
            }
            if (ctx.HasRite(o.Owner, d.TwinStrikesRite)) d.Buff(ctx, o, o.Owner, d.TwinStrikesBuff.Id, d.TwinStrikesDuration, "TwinStrikes");
            if (ctx.HasRite(o.Owner, d.JungleToadRite) && (hit || !CroakKit.Measured.JungleToadOnlyOnHit)) d.Heal(ctx, o, o.Owner, d.JungleToadHealing, "JungleToad");
        }
    }

    // ---------------------------------------------------------------- Noxious Lunge / Frog Slice (piercing Dash)
    /// <summary>Dash = Movement (piercing). Bespoke: each enemy the dash body (Radius + SpellCollisionRadius) sweeps over takes Damage
    /// (+FrogSliceNew rite BonusDamage on the swapped FrogSliceNew object) and Croak gains EnergyGain once; Noxious Reaction debuff on hit.</summary>
    public sealed class LungeScript : KitScript
    {
        readonly CroakData d;
        public LungeScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "NoxiousLunge", "FrogSlice", "FrogSliceNew" }; } }
        public override string Mechanism { get { return "Piercing Dash (Movement); swept contacts: Damage (+FrogSliceNew BonusDamage) once per enemy, EnergyGain once; NoxiousReaction debuff"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { DashSweep.Start(ctx, o); }
        public override void OnTick(IKitContext ctx, KitObject o) { if (CroakKit.Measured.ScriptSweepsDashContacts) foreach (var c in DashSweep.Contacts(ctx, o, o.Type.Single("Radius"))) OnHit(ctx, o, c, c.Position); }
        /// <summary>Dash contact (host event: the piercing-dash contact finder, DashSweep rule, or the recorded hit in the replay gate).</summary>
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView c, Vector2 at)
        {
            if (c.Team == o.Team || c.IsDead) return;
            var seen = o.Get<HashSet<EntityId>>("dealt", null); if (seen == null) o.Scratch["dealt"] = seen = new HashSet<EntityId>();
            if (!seen.Add(c.Id)) return;
            float dmg = o.Type.Single("Damage") + (o.Type.Name == "FrogSliceNew" && ctx.HasRite(o.Owner, d.FrogSliceNewRite) ? d.FrogSliceNewBonus : 0);
            d.Damage(ctx, o, c.Id, dmg);
            if (!d.IsCharacter(c)) return;
            d.EnergyOnce(ctx, o, o.Type.Single("EnergyGain"));
            if (ctx.HasRite(o.Owner, d.NoxiousReactionRite)) d.Buff(ctx, o, c.Id, d.NoxiousReactionBuff, d.NoxiousReactionDuration, "NoxiousReaction");
        }
    }

    /// <summary>Swept-circle contacts of a piercing dash (owner previous pose to current pose; each enemy once per object). With
    /// the DashSweep rule the call happens in OnTick (pre-move poses: the step made during the previous tick).</summary>
    public static class DashSweep
    {
        public static void Start(IKitContext ctx, KitObject o) { Vector2 p; if (ctx.TryPosition(o.Owner, out p)) o.Scratch["prev"] = p; }
        public static List<CharacterView> Contacts(IKitContext ctx, KitObject o, float radius)
        {
            var res = new List<CharacterView>();
            Vector2 b; if (!ctx.TryPosition(o.Owner, out b)) return res;
            var a = o.Get("prev", b); o.Scratch["prev"] = b;
            var hit = o.Get<HashSet<EntityId>>("hit", null); if (hit == null) o.Scratch["hit"] = hit = new HashSet<EntityId>();
            var ab = b - a; float L2 = V2.Dot(ab, ab);
            foreach (var c in ctx.Characters)
            {
                if (!CroakData.Enemy(c, o.Team) || hit.Contains(c.Id)) continue;
                var p = c.Position;
                float t = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(p - a, ab) / L2)) : 0;
                var q2 = a + ab * t;
                if (V2.Dist(q2, p) <= radius + (CroakKit.Measured.TargetRadiusInDashes ? c.SpellCollisionRadius : 0) + CroakKit.Measured.DashSlack) { hit.Add(c.Id); res.Add(c); }
            }
            return res;
        }
    }

    // ---------------------------------------------------------------- Venom Wind (EX dash)
    /// <summary>Dash = Movement (piercing, Radius 1). Bespoke: every enemy swept gets BuffType VenomWindDebuff; Momentum rite grants
    /// MomentumBuffType on Croak.</summary>
    public sealed class VenomWindScript : KitScript
    {
        readonly CroakData d;
        public VenomWindScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "VenomWind" }; } }
        public override string Mechanism { get { return "Piercing Dash (Movement); contacts get VenomWindDebuff; Momentum haste buff on dash end"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            DashSweep.Start(ctx, o);
        }
        /// <summary>Momentum rite (measured 1/1): the haste buff is granted when the dash ends (removal tick), not at the release.</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (ctx.HasRite(o.Owner, d.MomentumRite)) d.Buff(ctx, o, o.Owner, d.VenomWindMomentumBuff.Id, d.VenomWindMomentumBuff.Single("Duration"), "Momentum");
        }
        public override void OnTick(IKitContext ctx, KitObject o) { if (CroakKit.Measured.ScriptSweepsDashContacts) foreach (var c in DashSweep.Contacts(ctx, o, o.Type.Single("Radius"))) OnHit(ctx, o, c, c.Position); }
        /// <summary>Dash contact (host event: piercing-dash contact finder, DashSweep rule).</summary>
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView c, Vector2 at)
        {
            if (!CroakData.Enemy(c, o.Team) || !d.IsCharacter(c)) return;
            var seen = o.Get<HashSet<EntityId>>("dealt", null); if (seen == null) o.Scratch["dealt"] = seen = new HashSet<EntityId>();
            if (seen.Add(c.Id)) d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), d.VenomWindDebuff.Single("Duration"), "VenomWind");
        }
    }

    /// <summary>VenomWindDebuff (Duration 2, TickCount 3, TickOnImpact): Damage per tick on the holder (impact tick on the frame after the
    /// spawn, then at the measured times), and AreaDamage to every enemy within Radius of the holder when it expires (Duration).</summary>
    public sealed class VenomWindDebuffScript : KitScript
    {
        readonly CroakData d;
        public VenomWindDebuffScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "VenomWindDebuff" }; } }
        public override string Mechanism { get { return "Ticks: Damage per tick on the holder (impact + 2 measured ticks); expiry: AreaDamage in Radius around the holder"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (ctx.NowMillis <= o.SpawnMillis) return;
            int done = o.Get("ticks", 0); float age = o.AgeSeconds(ctx.NowMillis);
            float[] times = { 0f, CroakKit.Measured.VenomTick1, CroakKit.Measured.VenomTick2 };
            int count = Math.Min(times.Length, o.Type.Int("TickCount"));
            while (done < count && age >= times[done] - 1e-4f) { done++; d.Damage(ctx, o, o.Target, o.Type.Single("Damage"), "tick"); }
            o.Scratch["ticks"] = done;
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Duration) return;
            Vector2 p; if (!ctx.TryPosition(o.Target, out p)) return;
            foreach (var c in CroakData.InCircle(ctx, p, o.Type.Single("Radius"), true).ToList())
                if (CroakData.Enemy(c, o.Team)) d.Damage(ctx, o, c.Id, o.Type.Single("AreaDamage"), "burst");
        }
    }

    // ---------------------------------------------------------------- Camouflage (stealth)
    /// <summary>NewCamouflage buff (stealth). Bespoke: on spawn GradualHaste (HasteFactor, GradualHasteDuration) on Croak; Slippery Skin rite
    /// grants SlipperySkinBuff. Ends on Croak's next attack (read by the Blade Strike scripts via the buff mirror).</summary>
    public sealed class CamouflageScript : KitScript
    {
        readonly CroakData d;
        public CamouflageScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "NewCamouflage", "LesserNewCamouflage" }; } }
        public override string Mechanism { get { return "stealth buff; spawn: GradualHaste on Croak (+SlipperySkinBuff rite)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.Type.Bool("LesserStealth")) return;
            // Time To Strike rite: the GradualHaste ramp lasts HasteDuration (2 s) with HasteFactor 0.45 instead of GradualHasteDuration 1 / 0.4
            bool tts = ctx.HasRite(o.Owner, d.TimeToStrikeRite);
            if (d.GradualHaste != null) d.Buff(ctx, o, o.Owner, d.GradualHaste.Id, tts ? d.TimeToStrikeDuration : o.Type.Single("GradualHasteDuration"), "GradualHaste", tts ? d.TimeToStrikeFactor : o.Type.Single("HasteFactor"));
            if (ctx.HasRite(o.Owner, d.SlipperySkinRite)) d.Buff(ctx, o, o.Owner, d.SlipperySkinBuff.Id, d.SlipperyDuration, "SlipperySkin");
        }
    }

    /// <summary>TwinStrikesBuff: counts Blade Strike swings that hit; after MaxHits the buff is consumed.</summary>
    public sealed class TwinStrikesBuffScript : KitScript
    {
        readonly CroakData d;
        public TwinStrikesBuffScript(CroakData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TwinStrikesBuff" }; } }
        public override string Mechanism { get { return "empower buff: +BonusDamage on Blade Strike hits, consumed after MaxHits"; } }
        static readonly Dictionary<EntityId, int> hits = new Dictionary<EntityId, int>();
        static readonly Dictionary<EntityId, EntityId> counted = new Dictionary<EntityId, EntityId>();
        public static void Hit(IKitContext ctx, KitObject strike, KitBuffView buff, CroakData d)
        {
            EntityId last; if (counted.TryGetValue(buff.Id, out last) && last == strike.Id) return;  // one count per swing
            counted[buff.Id] = strike.Id;
            int n; hits.TryGetValue(buff.Id, out n); hits[buff.Id] = ++n;
            if (n >= d.TwinStrikesBuff.Int("MaxHits")) d.Remove(ctx, strike, strike.Owner, d.TwinStrikesBuff.Id, "consumed");
        }
    }
}
