// Bakko kit scripts on the data-driven host. Bakko's retail folder is Characters\Vanguard (champion type Vanguard, 1422481252 =
// roster ledger Bakko id). Only the bespoke residue lives here: melee hit lists (Strikes Melee), projectile flight (Projectile),
// dash / travel motion (Movement Dash / TravelBuff), knockback targets (KnockbackRules incl. the WarAxe ownerBuff:AdrenalineRushBuff
// variant), buff timing and stat folds come from the family components. Every number is a retail constant read from Gameplay.go.bin
// by name; measured rules are marked "measured" with the gate that settles them (outputs/Data host - Bakko kit gate.json, v409
// replays: gameplay identical to v410, only SharedSeason types differ).
//
// Rage (Vanguard Rage component, MaxRage 3) is a champion resource: War Axe hits add Rage, Blood Axe spends all of it at release
// (synced BloodAxe.RageOnCast). The kit keeps a ledger (BakkoData.Rage) and emits ChargeProgress Note "Rage" so a host can mirror it.
//
// Install: BakkoKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Bakko
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Vanguard.</summary>
    public sealed class BakkoData
    {
        public const string Folder = @"Characters\Vanguard";
        public readonly RetailCatalog Cat;
        public readonly RetailType Champion, WarAxe, BloodAxe, AdrenalineRushBuff, ControlDebuff, WarShoutShield, RampageBuff, BraveryBuff, HoldTheLineShield;
        public readonly int MaxRage, BloodAxeAbility, BulwarkAbility, StunType, SlowType;
        public readonly int TheRedAxeRite, HowlingAxesRite, HamstringRite, WarlordsAxeRite, AdrenalineRushRite, BraveryRite, HeroicLeapRite, ShieldBashRite,
            MobileDefenceRite, DizzyingDashRite, AdrenalineSlamRite, RagingRamRite, MammothStompRite, HoldTheLineRite, RampageRite, AxeAndShieldRite;
        public readonly float BattleLustHealing, BattleLustChargeHealing, HowlingAxesReduction, HamstringDuration, WarlordsBonus, WarlordsPerCharge,
            BraveryDuration, BraveryRadius, HeroicLeapRage, DizzyingBonus, DizzyingSnareDuration, DizzyingSnareFactor, RagingRamReduction,
            MammothStompDuration, HoldTheLineRadius, AxeAndShieldReduction;
        public readonly int HamstringBuff, DizzyingSnareType;
        /// <summary>Rage ledger per Vanguard champion (kit-side mirror of the champion Rage field).</summary>
        public readonly Dictionary<EntityId, int> Rage = new Dictionary<EntityId, int>();

        public BakkoData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Champion = T("Vanguard"); WarAxe = T("WarAxe"); BloodAxe = T("BloodAxe"); AdrenalineRushBuff = T("AdrenalineRushBuff");
            ControlDebuff = T("HeroicChargeControlDebuff"); WarShoutShield = T("WarShoutShield"); RampageBuff = T("RampageBuff"); BraveryBuff = T("BraveryBuff");
            HoldTheLineShield = T("HoldTheLineShield");
            MaxRage = Champion.Int("MaxRage", 3); if (MaxRage <= 0) MaxRage = 3;
            BloodAxeAbility = T("BloodAxeAbility").Id; BulwarkAbility = T("BulwarkAbility").Id;
            StunType = T("HeroicCharge").TypeId("StunType"); SlowType = T("ValiantLeap").TypeId("SlowType");
            var ra = T("TheRedAxeUpgrade"); TheRedAxeRite = ra.Id; BattleLustHealing = ra.Single("BattleLustHealing"); BattleLustChargeHealing = ra.Single("BattleLustChargeHealing");
            var ha = T("HowlingAxesUpgrade"); HowlingAxesRite = ha.Id; HowlingAxesReduction = ha.Single("HowlingAxesCooldownReduction");
            var hs = T("HamstringUpgrade"); HamstringRite = hs.Id; HamstringBuff = hs.TypeId("BuffType"); HamstringDuration = hs.Single("BuffDuration");
            var wa = T("WarlordsAxeUpgrade"); WarlordsAxeRite = wa.Id; WarlordsBonus = wa.Single("BonusDamage"); WarlordsPerCharge = wa.Single("BonusDamagePerCharge");
            AdrenalineRushRite = T("AdrenalineRushUpgrade").Id;
            var br = T("BraveryUpgrade"); BraveryRite = br.Id; BraveryDuration = br.Single("BraveryBuffDuration"); BraveryRadius = br.Single("BraveryRadius");
            var hl = T("HeroicLeapUpgrade"); HeroicLeapRite = hl.Id; HeroicLeapRage = hl.Int("Rage");
            ShieldBashRite = T("ShieldBashUpgrade").Id; MobileDefenceRite = T("MobileDefenceUpgrade").Id;
            var dd = T("DizzyingDashUpgrade"); DizzyingDashRite = dd.Id; DizzyingBonus = dd.Single("BonusDamage"); DizzyingSnareType = dd.TypeId("SnareType");
            DizzyingSnareDuration = dd.Single("SnareDuration"); DizzyingSnareFactor = dd.Single("SnareFactor");
            AdrenalineSlamRite = T("AdrenalineSlamUpgrade").Id;
            var rr = T("RagingRamUpgrade"); RagingRamRite = rr.Id; RagingRamReduction = rr.Single("CooldownReduction");
            var ms = T("MammothStompUpgrade"); MammothStompRite = ms.Id; MammothStompDuration = ms.Single("MammothStompDuration");
            var htl = T("HoldTheLineUpgrade"); HoldTheLineRite = htl.Id; HoldTheLineRadius = htl.Single("Radius");
            RampageRite = T("RampageUpgrade").Id;
            var axs = T("AxeAndShieldUpgrade"); AxeAndShieldRite = axs.Id; AxeAndShieldReduction = axs.Single("AxeAndShieldCooldownReduction");
        }

        /// <summary>Champions and ArenaDummy count as characters (energy, rage); objects with Health (totems, pets) take damage only.</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }

        public int RageOf(EntityId champ) { int r; return Rage.TryGetValue(champ, out r) ? r : 0; }
        /// <summary>Add (or spend, negative) Rage on the ledger, clamped to [0, MaxRage]; emits the ChargeProgress record.</summary>
        public void AddRage(IKitContext ctx, KitObject o, EntityId champ, int amount, string why)
        {
            int before = RageOf(champ), after = Math.Max(0, Math.Min(MaxRage, before + amount));
            Rage[champ] = after;
            if (after != before) ctx.Emit(new KitEffect { Kind = KitEffectKind.ChargeProgress, Source = champ, Target = champ, Amount = after - before, Cause = o.Id, Note = "Rage", AbilityType = o.AbilityType });
            LastRageCause = why;
        }
        public string LastRageCause;

        public void Damage(IKitContext ctx, KitObject o, CharacterView target, float amount, string note = null)
        {
            if (amount <= 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target.Id, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount, CharacterView? target = null)
        {
            if (target.HasValue && !IsCharacter(target.Value)) return;
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration, string note, float amount = 0)
        {
            if (type == 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir, string note = null)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = s.Duration,
                Position = target.Position + d * s.Range, Direction = d, Amount = s.Range, Cause = o.Id, AbilityType = o.AbilityType, Note = note ?? s.Condition });
        }
        public Vector2 OwnerToTarget(IKitContext ctx, KitObject o, CharacterView target)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            var v = target.Position - p; return V2.Len(v) > 1e-3f ? v : ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
        }
        public void ReduceCooldown(IKitContext ctx, KitObject o, int ability, float seconds, string note)
        {
            if (ability != 0 && seconds > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Source = o.Owner, Target = o.Owner, TypeId = ability, Amount = seconds, Cause = o.Id, Note = note });
        }
    }

    public static class BakkoKit
    {
        public static BakkoData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by BakkoGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>War Axe: Rage +WarAxe.Rage once per swing that hits a character (not per target).</summary>
            public static bool RagePerSwing = true;
            /// <summary>War Axe: AdrenalineRushBuff (owner) adds its BonusDamage + knockback to the swing and is consumed on the first hit.</summary>
            public static bool AdrenalineConsumedOnHit = true;
            /// <summary>Melee knockbacks push along the owner AimDirection (KnockbackRules PushFrom.OwnerAim) instead of owner -> target.</summary>
            public static bool MeleePushAlongAim = true;
            /// <summary>Valiant Leap / War Stomp land when age >= Duration on this tick's clock (else on the removal tick).</summary>
            public static bool LeapLandsAtDuration = true;
            /// <summary>Landing look-ahead: the landing fires when age + FrameMillis >= Duration (TravelBuff looks one frame ahead).</summary>
            public static bool LeapLookAhead = false;
            /// <summary>The Red Axe heal = BattleLustHealing + BattleLustChargeHealing x RageOnCast, on hit only.</summary>
            public static bool RedAxeHealOnHit = true;
            /// <summary>Shield Dash snare (Dizzying Dash) lands on the dash end (removal), not on contact.</summary>
            public static bool DizzyingSnareOnEnd = true;
            /// <summary>Heroic Charge carry debuff Duration = remaining charge time + ImpactDelay (measured 0.89 = 0.649 + 0.25, floored to 0.01).</summary>
            public static bool ChargeCarryIncludesImpactDelay = true;
            /// <summary>Leap landing area centred on the synced TargetPosition (the landing point) instead of the owner's pre-move pose.</summary>
            public static bool LeapCentreTargetPosition = true;
            /// <summary>AdrenalineRush grants AdrenalineRushBuff only when the landing hit at least one enemy.</summary>
            public static bool AdrenalineRushNeedsHit = true;
            /// <summary>Shield Dash deals its Damage when the carry ends (dash removal), not on contact (energy is on contact).</summary>
            public static bool ShieldDashDamageOnRelease = true;
            /// <summary>Shield Dash damage only when the carry ends against a wall (the wall slam that also stuns).</summary>
            public static bool ShieldDashDamageOnlyOnWall = true;
            /// <summary>Valiant Leap knockback pulls toward the landing point (TargetPosition) instead of pushing outward.</summary>
            public static bool LeapPullsInward = true;
            /// <summary>Bulwark counter: extra reach beyond Radius + attacker body, and the minimum shield age (s) before a melee hit stuns.</summary>
            /// <summary>Heroic Charge impact also knocks every damaged enemy back (KnockbackRange 1.2 / 0.3, owner -> target).</summary>
            public static bool ChargeImpactKnockback = true;
            /// <summary>Heroic Charge impact knockbacks push away from the carried target's position (the slam point) instead of Bakko's.</summary>
            public static bool ChargeKnockbackFromCarried = true;
            /// <summary>Heroic Charge without a grab still impacts (area damage) on its removal.</summary>
            public static bool ChargeImpactWithoutGrab = false;
            /// <summary>War Shout reaches allies whose body touches Radius (else centre within Radius).</summary>
            public static bool WarShoutAddsBody = true;
            /// <summary>Direct hits on a countering target (ctx.IsCountering: Parry, DivineShield, ...) deal nothing and give no energy / Rage.</summary>
            public static bool RespectCounters = true;
            public static float BulwarkReachSlack = 0.7f, BulwarkMinAge = 0f;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(BakkoKit).Assembly.GetTypes())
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
            Data = new BakkoData(cat);
            Scripts.AddRange(new KitScript[] {
                new WarAxeScript(Data), new BloodAxeScript(Data), new ValiantLeapScript(Data), new WarStompScript(Data), new ShieldDashScript(Data),
                new ShieldSlamScript(Data), new HeroicChargeScript(Data), new BulwarkScript(Data), new BulwarkBashScript(Data), new WarShoutScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- War Axe (WarAxe, WarAxeSecond)
    /// <summary>Melee hit list = Strikes Melee (Angle 90, Radius 1.9). Bespoke: per enemy hit Damage + EnergyGain (characters only);
    /// once per swing Rage +WarAxe.Rage (cap MaxRage) and Blood Axe cooldown -CooldownReduction; AxeAndShield: Bulwark cooldown
    /// -AxeAndShieldCooldownReduction. AdrenalineRush/AdrenalineSlam: the owner's AdrenalineRushBuff adds BonusDamage 8 and its
    /// knockback 0.7/0.15 (KnockbackRules ownerBuff variant) and is consumed by the swing.</summary>
    public sealed class WarAxeScript : KitScript
    {
        readonly BakkoData d;
        public WarAxeScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WarAxe", "WarAxeSecond" }; } }
        public override string Mechanism { get { return "Melee hit list (Strikes); hit Damage 9 + EnergyGain 6; Rage +1 per swing; Blood Axe cooldown -0.6; AdrenalineRushBuff: +8, knockback 0.7/0.15, consumed"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            o.Scratch["adrenaline"] = d.HasLiveBuff(ctx, o.Owner, d.AdrenalineRushBuff.Id);
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (BakkoKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            bool emp = o.Get("adrenaline", false) && !o.Get("consumed", false);
            float dmg = o.Type.Single("Damage") + (emp ? d.AdrenalineRushBuff.Single("BonusDamage") : 0);
            d.Damage(ctx, o, target, dmg);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            var spec = KnockbackRules.ForHit(o.Type, b => emp && b.Id == d.AdrenalineRushBuff.Id, null);
            if (spec != null) d.Knockback(ctx, o, target, spec, BakkoKit.Measured.MeleePushAlongAim && ctx.AimOf(o.Owner).HasValue ? ctx.AimOf(o.Owner).Value : d.OwnerToTarget(ctx, o, target));
            bool first = !o.Get("hitOnce", false); o.Scratch["hitOnce"] = true;
            if ((first || !BakkoKit.Measured.RagePerSwing) && d.IsCharacter(target))
            {
                d.AddRage(ctx, o, o.Owner, o.Type.Int("Rage", 1), "WarAxe");
            }
            if (first)
            {
                d.ReduceCooldown(ctx, o, d.BloodAxeAbility, o.Type.Single("CooldownReduction"), "WarAxe->BloodAxe");
                if (ctx.HasRite(o.Owner, d.AxeAndShieldRite)) d.ReduceCooldown(ctx, o, d.BulwarkAbility, d.AxeAndShieldReduction, "AxeAndShield");
            }
            if (emp && BakkoKit.Measured.AdrenalineConsumedOnHit)
            {
                o.Scratch["consumed"] = true;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = d.AdrenalineRushBuff.Id, Cause = o.Id, Note = "consumed" });
            }
        }
    }

    // ---------------------------------------------------------------- Blood Axe
    /// <summary>Projectile flight. Bespoke Rage spend: RageOnCast (synced at release = the owner's Rage, which drops to 0) adds
    /// BonusDamage 4 per Rage; WarlordsAxe +BonusDamage 2 +BonusDamagePerCharge 1 per Rage; TheRedAxe heals the owner
    /// BattleLustHealing 2 + BattleLustChargeHealing 2 per Rage on hit; Hamstring GradualSlow 1.2 s; HowlingAxes cooldown reduction.</summary>
    public sealed class BloodAxeScript : KitScript
    {
        readonly BakkoData d;
        public BloodAxeScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BloodAxe" }; } }
        public override string Mechanism { get { return "Projectile flight; spawn: spends all Rage (RageOnCast); hit Damage 16 + 4/Rage + EnergyGain 6; RedAxe heal 2 + 2/Rage; Hamstring GradualSlow 1.2; WarlordsAxe +2 +1/Rage"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            int rage = o.State.Has("RageOnCast") ? o.State.Int("RageOnCast", 0) : d.RageOf(o.Owner);
            o.Scratch["rage"] = rage;
            int ledger = d.RageOf(o.Owner);
            if (ledger > 0) d.AddRage(ctx, o, o.Owner, -ledger, "BloodAxe");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            if (BakkoKit.Measured.RespectCounters && ctx.IsCountering(target.Id, o.Owner, o.Type.Id)) return;
            int rage = o.Get("rage", 0);
            float dmg = o.Type.Single("Damage") + o.Type.Single("BonusDamage") * rage;
            if (ctx.HasRite(o.Owner, d.WarlordsAxeRite)) dmg += d.WarlordsBonus + d.WarlordsPerCharge * rage;
            d.Damage(ctx, o, target, dmg);
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            if (ctx.HasRite(o.Owner, d.TheRedAxeRite) && BakkoKit.Measured.RedAxeHealOnHit) d.Heal(ctx, o, o.Owner, d.BattleLustHealing + d.BattleLustChargeHealing * rage, "TheRedAxe");
            if (ctx.HasRite(o.Owner, d.HamstringRite)) d.Buff(ctx, o, target.Id, d.HamstringBuff, d.HamstringDuration, "Hamstring");
            if (ctx.HasRite(o.Owner, d.HowlingAxesRite)) d.ReduceCooldown(ctx, o, d.BloodAxeAbility, d.HowlingAxesReduction, "HowlingAxes");
        }
    }

    // ---------------------------------------------------------------- Valiant Leap (ValiantLeap, ExtendedValiantLeap)
    /// <summary>TravelBuff leap (Movement). Bespoke landing (measured: age &gt;= Duration on the world clock, no look-ahead): enemies within
    /// Radius 2.65 (2.42 extended) + body of the landing point (synced TargetPosition): Damage 22, EnergyGain 5, Slow (SlowType, SlowFactor
    /// 0.3, SlowDuration 1), and a 0.2 s knockback that pulls them toward the landing point by min(KnockbackRange 0.7, gap) (measured).
    /// AdrenalineRush: owner AdrenalineRushBuff 4 s when the landing hit an enemy; Bravery: BraveryBuff on allies within BraveryRadius;
    /// HeroicLeap: Rage +1 (no v409 evidence).</summary>
    public class ValiantLeapScript : KitScript
    {
        protected readonly BakkoData d;
        public ValiantLeapScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ValiantLeap", "ExtendedValiantLeap" }; } }
        public override string Mechanism { get { return "TravelBuff leap; landing at Duration: Radius 2.65 Damage 22 + EnergyGain 5, Slow 0.3/1 s, knockback 0.7/0.2; AdrenalineRush buff; Bravery; HeroicLeap Rage"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (!BakkoKit.Measured.LeapLandsAtDuration || o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration")) + o.Type.Single("PreWaitTime");
            int age = ctx.NowMillis - o.SpawnMillis + (BakkoKit.Measured.LeapLookAhead ? ctx.FrameMillis : 0);
            if (age < dur * 1000 - 0.5f) return;
            o.Scratch["landed"] = true;
            Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (BakkoKit.Measured.LeapLandsAtDuration || o.Get("landed", false) || reason == "Interrupted" || reason == "Replaced") return;
            o.Scratch["landed"] = true; Land(ctx, o);
        }
        protected virtual float Radius(IKitContext ctx, KitObject o) { return o.Type.Single("Radius"); }
        protected virtual void HitOne(IKitContext ctx, KitObject o, CharacterView c, Vector2 p)
        {
            d.Damage(ctx, o, c, o.Type.Single("Damage"));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
            int slow = o.Type.TypeId("SlowType");
            if (slow != 0) d.Buff(ctx, o, c.Id, slow, o.Type.Single("SlowDuration"), "Slow", o.Type.Single("SlowFactor"));
            var s = KnockbackRules.For(o.Type);
            if (s != null && BakkoKit.Measured.LeapPullsInward)
            {
                // measured: the landing pulls enemies toward the landing point by KnockbackRange (at most onto it); no input influence
                var v = p - c.Position; float g = V2.Len(v); var dir = g > 1e-3f ? v / g : new Vector2(1, 0);
                float dist = Math.Min(s.Range, g);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = c.Id, TypeId = s.Type.Id, Duration = s.Duration, Position = c.Position + dir * dist, Direction = dir, Amount = dist, Cause = o.Id, AbilityType = o.AbilityType, Note = "inward" });
            }
            else d.Knockback(ctx, o, c, s, c.Position - p);
        }
        protected void Land(IKitContext ctx, KitObject o)
        {
            Vector2 p;
            if (BakkoKit.Measured.LeapCentreTargetPosition && o.State.Has("TargetPosition")) p = o.State.Vec("TargetPosition");
            else if (!ctx.TryPosition(o.Owner, out p)) return;
            float r = Radius(ctx, o); int hits = 0;
            foreach (var c in ctx.Characters)
            {
                if (!BakkoData.Enemy(c, o.Team) || V2.Dist(c.Position, p) > r + c.SpellCollisionRadius) continue;
                if (BakkoKit.Measured.RespectCounters && ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                HitOne(ctx, o, c, p); hits++;
            }
            if (ctx.HasRite(o.Owner, d.AdrenalineRushRite) && (hits > 0 || !BakkoKit.Measured.AdrenalineRushNeedsHit)) d.Buff(ctx, o, o.Owner, d.AdrenalineRushBuff.Id, d.AdrenalineRushBuff.Single("Duration"), "AdrenalineRush");
            if (ctx.HasRite(o.Owner, d.BraveryRite))
                foreach (var c in ctx.Characters)
                    if (BakkoData.Ally(c, o.Team) && V2.Dist(c.Position, p) <= d.BraveryRadius + c.SpellCollisionRadius) d.Buff(ctx, o, c.Id, d.BraveryBuff.Id, d.BraveryDuration, "Bravery");
            if (ctx.HasRite(o.Owner, d.HeroicLeapRite) && d.HeroicLeapRage > 0) d.AddRage(ctx, o, o.Owner, (int)d.HeroicLeapRage, "HeroicLeap");
        }
    }

    /// <summary>War Stomp (EX Valiant Leap): same TravelBuff landing, Radius 2.2: Damage 8, BuffType Incapacitate for BuffDuration 2.2.</summary>
    public sealed class WarStompScript : ValiantLeapScript
    {
        public WarStompScript(BakkoData d) : base(d) { }
        public override string[] Types { get { return new[] { "WarStomp" }; } }
        public override string Mechanism { get { return "TravelBuff leap; landing at Duration: Radius 2.2 Damage 8 + Incapacitate 2.2 s"; } }
        protected override void HitOne(IKitContext ctx, KitObject o, CharacterView c, Vector2 p)
        {
            d.Damage(ctx, o, c, o.Type.Single("Damage"));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), c);
            d.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "Incapacitate");
        }
    }

    // ---------------------------------------------------------------- Shield Dash (ShieldDash, ExtendedShieldDash)
    /// <summary>Dash (Movement). Bespoke first contact (host event): EnergyGain 6 and HeroicChargeControlDebuff on the target for the rest of
    /// the dash (the carried body; Duration = remaining dash time, synced floored to 0.01); AdrenalineSlam: owner AdrenalineRushBuff.
    /// Dash end (removal) with a carried target: against a wall (removal payload 390104445 -> "Wall"): Damage 12 (+DizzyingDash 6) and
    /// WallSlamDebuffType Stun WallSlamDebuffDuration 0.45 (measured: no damage without the wall); DizzyingDash snare (SnareType, 0.25, 2.5 s).</summary>
    public sealed class ShieldDashScript : KitScript
    {
        readonly BakkoData d;
        public ShieldDashScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShieldDash", "ExtendedShieldDash" }; } }
        public override string Mechanism { get { return "Dash; first contact: Damage 12 (+6 Dizzying), EnergyGain 6, ControlDebuff for the remaining dash; end: Dizzying snare 0.25/2.5, wall Stun 0.45; AdrenalineSlam buff"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || o.Get("grabbed", false)) return;
            o.Scratch["grabbed"] = true; o.Scratch["carried"] = target.Id;
            if (!BakkoKit.Measured.ShieldDashDamageOnRelease) d.Damage(ctx, o, target, DamageOf(ctx, o));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            float left = Math.Max(0, dur - (ctx.NowMillis - o.SpawnMillis) / 1000f);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), left, "carry");
            if (ctx.HasRite(o.Owner, d.AdrenalineSlamRite)) d.Buff(ctx, o, o.Owner, d.AdrenalineRushBuff.Id, d.AdrenalineRushBuff.Single("Duration"), "AdrenalineSlam");
            if (!BakkoKit.Measured.DizzyingSnareOnEnd && ctx.HasRite(o.Owner, d.DizzyingDashRite)) d.Buff(ctx, o, target.Id, d.DizzyingSnareType, d.DizzyingSnareDuration, "DizzyingDash", d.DizzyingSnareFactor);
        }
        float DamageOf(IKitContext ctx, KitObject o) { return o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.DizzyingDashRite) ? d.DizzyingBonus : 0); }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!o.Get("grabbed", false)) return;
            var t = o.Get("carried", default(EntityId));
            if (BakkoKit.Measured.ShieldDashDamageOnRelease && (reason == "Wall" || !BakkoKit.Measured.ShieldDashDamageOnlyOnWall))
                foreach (var c in ctx.Characters) if (c.Id == t && !c.IsDead) d.Damage(ctx, o, c, DamageOf(ctx, o), "release");
            if (reason == "Wall") d.Buff(ctx, o, t, o.Type.TypeId("WallSlamDebuffType"), o.Type.Single("WallSlamDebuffDuration"), "wall");
            if (BakkoKit.Measured.DizzyingSnareOnEnd && ctx.HasRite(o.Owner, d.DizzyingDashRite)) d.Buff(ctx, o, t, d.DizzyingSnareType, d.DizzyingSnareDuration, "DizzyingDash", d.DizzyingSnareFactor);
        }
    }

    /// <summary>Shield Slam (EX Shield Dash): Dash; contact within Radius 1 (Angle 90): Damage 12, knockback 6/0.6 along the dash, GradualSlow
    /// (DebuffType) SlowDuration 2.5; a knockback into a wall becomes WallSlamKnockbackType + Stun 0.45 (KnockbackWallEffect, Movement).</summary>
    public sealed class ShieldSlamScript : KitScript
    {
        readonly BakkoData d;
        public ShieldSlamScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ShieldSlam" }; } }
        public override string Mechanism { get { return "Dash; contact: Damage 12, knockback 6/0.6 along the dash, GradualSlow 2.5 s; wall: Stun 0.45"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var seen = o.Get<HashSet<EntityId>>("seen", null); if (seen == null) o.Scratch["seen"] = seen = new HashSet<EntityId>();
            if (!seen.Add(target.Id)) return;
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("SlowDuration"), "slow");
            var dir = o.State.Has("Direction") ? o.State.Vec("Direction") : d.OwnerToTarget(ctx, o, target);
            d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), dir);
        }
    }

    // ---------------------------------------------------------------- Heroic Charge (ultimate)
    /// <summary>Dash (Movement, Range 14, IgnoreInterrupts). Bespoke: first enemy contact: Damage 35 and HeroicChargeControlDebuff for the rest
    /// of the charge + ImpactDelay (measured); impact (host event: the carry is released): AreaDamage 28 to the carried target and enemies
    /// within DamageRadius 2.5 of the owner; MammothStomp: StunType Stun MammothStompDuration on all of them; the non-carried ones are
    /// knocked back (KnockbackRange 1.2 / 0.3) away from the carried target (distance rule open: recorded 1.7 m).</summary>
    public sealed class HeroicChargeScript : KitScript
    {
        readonly BakkoData d;
        public HeroicChargeScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HeroicCharge" }; } }
        public override string Mechanism { get { return "Dash; first contact: Damage 35 + ControlDebuff; impact: AreaDamage 28 within 2.5, Stun (MammothStomp) on the carried, knockback 1.2/0.3"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || o.Get("grabbed", false)) return;
            o.Scratch["grabbed"] = true; o.Scratch["carried"] = target.Id; o.Scratch["grabMs"] = ctx.NowMillis;
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            d.Energy(ctx, o, o.Type.Single("EnergyGain"), target);
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            float left = Math.Max(0, dur - (ctx.NowMillis - o.SpawnMillis) / 1000f) + (BakkoKit.Measured.ChargeCarryIncludesImpactDelay ? o.Type.Single("ImpactDelay") : 0);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), left, "carry");
        }
        /// <summary>Impact: called by the host when the carried target is released (control debuff ends) or on the dash end.</summary>
        public void Impact(IKitContext ctx, KitObject o)
        {
            if (o.Get("impact", false)) return;
            o.Scratch["impact"] = true;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            var carried = o.Get("carried", default(EntityId));
            Vector2 centre = p; bool stomp = ctx.HasRite(o.Owner, d.MammothStompRite);
            foreach (var c in ctx.Characters) if (c.Id == carried && BakkoKit.Measured.ChargeKnockbackFromCarried) centre = c.Position;
            foreach (var c in ctx.Characters)
            {
                if (!BakkoData.Enemy(c, o.Team) && c.Id != carried) continue;
                if (c.Id != carried && V2.Dist(c.Position, p) > o.Type.Single("DamageRadius") + c.SpellCollisionRadius) continue;
                if (ctx.IsCountering(c.Id, o.Owner, o.Type.Id)) continue;
                d.Damage(ctx, o, c, o.Type.Single("AreaDamage"), "impact");
                // measured: the carried target is only stunned; the others in DamageRadius are stunned too and knocked away from the slam point
                if (stomp) d.Buff(ctx, o, c.Id, o.Type.TypeId("StunType"), d.MammothStompDuration, "MammothStomp");
                if (c.Id != carried && BakkoKit.Measured.ChargeImpactKnockback) d.Knockback(ctx, o, c, KnockbackRules.For(o.Type), c.Position - centre, "impact");
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { if (o.Get("grabbed", false) || BakkoKit.Measured.ChargeImpactWithoutGrab) Impact(ctx, o); }
    }

    // ---------------------------------------------------------------- Bulwark
    /// <summary>DirectionalShield (Angle 180, DamageFactor 0.2 = frontal damage x0.2, host Effects). Bespoke: a negated melee hit stuns the
    /// attacker (Debuff Stun, DebuffDuration 1.5) once per attacker. HoldTheLine: allies within Radius 5 get HoldTheLineShield (14) on cast;
    /// ShieldBash: recast swaps to BulwarkBash (Rites swap).</summary>
    public sealed class BulwarkScript : KitScript
    {
        readonly BakkoData d;
        public BulwarkScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BulwarkBuff" }; } }
        public override string Mechanism { get { return "DirectionalShield (frontal x0.2, host); negated melee hit: attacker Stun 1.5 s once; HoldTheLine shield 14 to allies within 5"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (!ctx.HasRite(o.Owner, d.HoldTheLineRite)) return;
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            foreach (var c in ctx.Characters)
            {
                if (!BakkoData.Ally(c, o.Team) || c.Id == o.Owner || V2.Dist(c.Position, p) > d.HoldTheLineRadius + c.SpellCollisionRadius) continue;
                d.Buff(ctx, o, c.Id, d.HoldTheLineShield.Id, d.HoldTheLineShield.Single("Duration"), "HoldTheLine");
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = c.Id, Amount = d.HoldTheLineShield.Single("ShieldAmount"), Duration = d.HoldTheLineShield.Single("Duration"), Cause = o.Id, Note = "HoldTheLine" });
            }
        }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit)
        {
            if (!hit.IsMelee || attacker.Team == o.Team) return;
            var holder = o.Target.IsNone ? o.Owner : o.Target;
            Vector2 hp; var aim = ctx.AimOf(holder);
            if (ctx.TryPosition(holder, out hp))
            {
                var v = attacker.Position - hp; float dist = V2.Len(v);
                // measured (13 recorded counters): the attacker is in front (within Angle/2 of the holder's aim), within Radius + its body
                // (+ BulwarkReachSlack), and the shield is at least BulwarkMinAge old
                if (aim.HasValue && dist > 1e-3f && V2.Dot(v / dist, aim.Value) < Math.Cos(o.Type.Single("Angle") * Math.PI / 360)) return;
                if (dist > o.Type.Single("Radius") + attacker.SpellCollisionRadius + BakkoKit.Measured.BulwarkReachSlack) return;
            }
            if (ctx.NowMillis - o.SpawnMillis < BakkoKit.Measured.BulwarkMinAge * 1000) return;
            var seen = o.Get<HashSet<EntityId>>("stunned", null); if (seen == null) o.Scratch["stunned"] = seen = new HashSet<EntityId>();
            if (!seen.Add(attacker.Id)) return;
            d.Buff(ctx, o, attacker.Id, o.Type.TypeId("Debuff"), o.Type.Single("DebuffDuration"), "Bulwark counter");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView attacker, Vector2 at)
        {
            OnNegated(ctx, o, attacker, new KitHitInfo { Source = attacker.Id, IsMelee = true, At = at });
        }
    }

    /// <summary>BulwarkBash (ShieldBash recast): Dash Range 3; contact (Angle 90): Damage 6, knockback 1/0.2 along the dash, Weaken (DebuffType,
    /// DebuffFactor 0.4) for DebuffDuration 1.5.</summary>
    public sealed class BulwarkBashScript : KitScript
    {
        readonly BakkoData d;
        public BulwarkBashScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BulwarkBash" }; } }
        public override string Mechanism { get { return "Dash; contact: Damage 6, knockback 1/0.2, Weaken 0.4 for 1.5 s"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var seen = o.Get<HashSet<EntityId>>("seen", null); if (seen == null) o.Scratch["seen"] = seen = new HashSet<EntityId>();
            if (!seen.Add(target.Id)) return;
            d.Damage(ctx, o, target, o.Type.Single("Damage"));
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "Weaken", o.Type.Single("DebuffFactor"));
            var dir = o.State.Has("Direction") ? o.State.Vec("Direction") : d.OwnerToTarget(ctx, o, target);
            d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), dir);
        }
    }

    // ---------------------------------------------------------------- War Shout
    /// <summary>PBAoE (Radius 4, IgnoreEnemies): every live ally within Radius of the cast position (Bakko included) gets WarShoutShield
    /// (ShieldAmount 40, Duration 2.5) on the tick after the cast object spawns (measured). Rampage: owner RampageBuff (Duration 4).</summary>
    public sealed class WarShoutScript : KitScript
    {
        readonly BakkoData d;
        public WarShoutScript(BakkoData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WarShout" }; } }
        public override string Mechanism { get { return "PBAoE allies within 4: WarShoutShield + 40 shield for 2.5 s (spawn+1); Rampage buff"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false) || ctx.NowMillis <= o.SpawnMillis) return;
            o.Scratch["done"] = true;
            Vector2 p = o.State.Has("Position") ? o.State.Vec("Position") : default(Vector2);
            if (!o.State.Has("Position") && !ctx.TryPosition(o.Owner, out p)) return;
            var sh = d.WarShoutShield;
            foreach (var c in ctx.Characters)
            {
                if (!BakkoData.Ally(c, o.Team) || V2.Dist(c.Position, p) > o.Type.Single("Radius") + (BakkoKit.Measured.WarShoutAddsBody ? c.SpellCollisionRadius : 0)) continue;
                d.Buff(ctx, o, c.Id, sh.Id, sh.Single("Duration"), "WarShout");
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = c.Id, Amount = sh.Single("ShieldAmount"), Duration = sh.Single("Duration"), Cause = o.Id, Note = "WarShout" });
            }
            if (ctx.HasRite(o.Owner, d.RampageRite)) d.Buff(ctx, o, o.Owner, d.RampageBuff.Id, d.RampageBuff.Single("Duration"), "Rampage");
        }
    }
}
