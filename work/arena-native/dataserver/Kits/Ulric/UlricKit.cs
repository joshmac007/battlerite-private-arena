// Ulric kit scripts on the data-driven host. Ulric's retail folder is Characters\Paladin (champion type Paladin, 1455985392 = the
// ledger champion id). Only the bespoke residue lives here: flights (Projectile: Smite x3, DivineShieldProjectile, LawBringerProjectile,
// AegisOfValor curve), melee hit lists (Strikes Melee/AreaMelee: HammerOfJustice*), throw landing (Strikes Throw: HolyLight), dash and
// leap motion (Movement: Intervene UseMinRange clamp [DashMinRange 4, Range 6] + Duration*D/Range, ForcedStop; LawBringerLeap in place),
// buff timing and stat folds (Effects), Rage/JusticeCharge and CooldownBooster (Cast/Vitals) come from the family components. Every number
// is a retail constant read from Gameplay.go.bin by name; measured rules are marked "measured" with the gate that settles them
// (outputs/Data host - Ulric kit gate.json, replays 261124-060238 and 261126-032744).
//
// Install: UlricKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Ulric
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Paladin.</summary>
    public sealed class UlricData
    {
        public const string Folder = @"Characters\Paladin";
        public readonly RetailCatalog Cat;
        public readonly RetailType Lightbringer, Penitence, HaloShield, RadiantHit, Blind, SanctuaryShield, AegisBuff, RadiantShieldBuff, SmiteBuff,
            DivineShieldProjectile, AegisOfValor, LawBringerProjectile, HolyLightAbility;
        public readonly int EnchantedWeaponRite, CleaveRite, DevotionRite, FaithRite, PenitenceRite, InitiationRite, RadiantShieldRite, HaloRite,
            HolyFireRite, HolyShacklesRite, VindicatorRite, AegisOfPowerRite, LightsEmbraceRite, DivineProtectionNewRite, DivineAbundanceRite,
            DivineProtectionRite, RighteousnessRite;
        public readonly float EnchantedBonusDamage, EnchantedBonusStun, CleaveBonusDamage, DevotionHealingBonus, PenitenceBonusDamage, PenitenceDuration,
            HaloShieldAmount, HolyFireAreaDamage, HolyFireBonusDamage, HolyFireRadius, ShacklesDuration, VindicatorInterveneReduction,
            LightsEmbraceRadius, DivProtShield, DivProtShieldDuration, AbundanceSelfHealing, HealingIncrease;
        public readonly double[] LightsEmbraceHealing, ShacklesSlow;
        public readonly int LightsEmbraceTriggers, ShacklesBuff, InterveneAbility;

        public UlricData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            Lightbringer = T("Lightbringer"); Penitence = T("Penitence"); HaloShield = T("HaloShieldBuff"); RadiantHit = T("RadiantHitBuff");
            Blind = T("BlindingLightBlind"); SanctuaryShield = T("SanctuaryShield"); AegisBuff = T("AegisOfValorBuff"); RadiantShieldBuff = T("RadiantShieldBuff");
            SmiteBuff = T("SmiteBuff"); DivineShieldProjectile = T("DivineShieldProjectile"); AegisOfValor = T("AegisOfValor"); LawBringerProjectile = T("LawBringerProjectile");
            HolyLightAbility = T("HolyLightAbility"); InterveneAbility = T("InterveneAbility").Id;
            HealingIncrease = Lightbringer.Single("HealingIncrease");
            var ew = T("EnchantedWeaponUpgrade"); EnchantedWeaponRite = ew.Id; EnchantedBonusDamage = ew.Single("BonusDamage"); EnchantedBonusStun = ew.Single("BonusStunDuration");
            var cl = T("CleaveUpgrade"); CleaveRite = cl.Id; CleaveBonusDamage = cl.Single("BonusDamage");
            var dv = T("DevotionUpgrade"); DevotionRite = dv.Id; DevotionHealingBonus = dv.Single("HealingBonus");
            FaithRite = T("FaithUpgrade").Id;
            var pe = T("PenitenceUpgrade"); PenitenceRite = pe.Id; PenitenceBonusDamage = pe.Single("BonusDamage"); PenitenceDuration = pe.Single("BuffDuration");
            InitiationRite = T("InitiationUpgrade").Id; RadiantShieldRite = T("RadiantShieldUpgrade").Id;
            var ha = T("HaloUpgrade"); HaloRite = ha.Id; HaloShieldAmount = ha.Single("ShieldAmount");
            var hf = T("HolyFireUpgrade"); HolyFireRite = hf.Id; HolyFireAreaDamage = hf.Single("AreaDamage"); HolyFireBonusDamage = hf.Single("BonusDamage"); HolyFireRadius = hf.Single("Radius");
            var hs = T("HolyShacklesUpgrade"); HolyShacklesRite = hs.Id; ShacklesBuff = hs.TypeId("BuffType"); ShacklesDuration = hs.Single("Duration"); ShacklesSlow = hs.FloatList("SlowFactors");
            var vi = T("VindicatorUpgrade"); VindicatorRite = vi.Id; VindicatorInterveneReduction = vi.Single("InterveneCooldownReduction");
            AegisOfPowerRite = T("AegisOfPowerUpgrade").Id;
            var le = T("LightsEmbraceUpgrade"); LightsEmbraceRite = le.Id; LightsEmbraceHealing = le.FloatList("Healing"); LightsEmbraceTriggers = le.Int("HealTriggers"); LightsEmbraceRadius = le.Single("Radius");
            var dp = T("DivineProtectionNewUpgrade"); DivineProtectionNewRite = dp.Id; DivProtShield = dp.Single("ShieldAmount"); DivProtShieldDuration = dp.Single("ShieldDuration");
            var da = T("DivineAbundanceUpgrade"); DivineAbundanceRite = da.Id; AbundanceSelfHealing = da.Single("SelfHealing");
            DivineProtectionRite = T("DivineProtectionUpgrade").Id; RighteousnessRite = T("RighteousnessUpgrade").Id;
        }

        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        public bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public bool HasLiveBuffFrom(IKitContext ctx, EntityId target, int typeId, EntityId owner) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId && b.Owner == owner); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }

        /// <summary>AegisOfValorBuff on Ulric (measured): his damage is x(1 + DamageFactor 0.25) (Hammer 12.5, charged 25, Intervene 18.75).</summary>
        public float Dmg(IKitContext ctx, EntityId owner, float amount)
        {
            if (UlricKit.Measured.AegisDamageFactor && amount > 0 && HasLiveBuff(ctx, owner, AegisBuff.Id))
            {
                float df = AegisBuff.Single("DamageFactor"), full = 1 + df * (ctx.HasRite(owner, AegisOfPowerRite) ? Cat.Get(AegisOfPowerRite).Single("Factor") : 1);
                // host (ApplyOwnModifiers off) already applies 1 + DamageFactor (HitModifiers); the kit adds only the AegisOfPower part
                amount *= UlricKit.ApplyOwnModifiers ? full : full / (1 + df);
            }
            return amount;
        }
        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            amount = Dmg(ctx, o.Owner, amount);
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        /// <summary>Energy scaled by the effective heal on <paramref name="healed"/> (measured: HolyLight 5 for a 12-of-14 heal, 7 for 16.1, 0 on a
        /// full-health recipient; Intervene favor 0 when the ally is full). The host scales: floor(Amount x effective / base Healing) (measured: 16.1 -> 6, 18.2 -> 7, 12 -> 5, 4 -> 1) (Note
        /// "ScaleByHealed:index:gen", Duration = nominal heal) until scripts can read recipient vitals.</summary>
        public void EnergyByHeal(IKitContext ctx, KitObject o, float amount, EntityId healed, float nominal)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Duration = nominal, Cause = o.Id, Note = "ScaleByHealed:" + healed.Index + ":" + healed.Generation });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id, Note = note });
        }
        /// <summary>Heal (measured): x(1 + HealingIncrease 0.15 per carrier of this Ulric's Lightbringer among {Ulric, recipient}), additive:
        /// 16.1 with one carrier, 18.2 = 14 x 1.3 when Ulric and the ally both carry it (a self-heal counts it twice for Support/energy; his Health rises 16.1, open). Returns the amount.</summary>
        public float Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount <= 0) return 0;
            if (UlricKit.ApplyOwnModifiers && UlricKit.Measured.LightbringerAmplifiesOwnHeals)   // host: HitModifiers HealingIncrease (healer + recipient Lightbringer)
            {
                int n = (HasLiveBuffFrom(ctx, target, Lightbringer.Id, o.Owner) ? 1 : 0) + (UlricKit.Measured.LightbringerOnSourceToo && (target != o.Owner || !UlricKit.Measured.LightbringerSelfOnce) && HasLiveBuffFrom(ctx, o.Owner, Lightbringer.Id, o.Owner) ? 1 : 0);
                amount *= 1 + HealingIncrease * n;
            }
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
            return amount;
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration, string note = null, float amount = 0)
        {
            if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Shield(IKitContext ctx, KitObject o, EntityId target, float amount, float duration, string note)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = target, Amount = amount, Duration = duration, Cause = o.Id, Note = note });
        }
        public void Spawn(IKitContext ctx, KitObject o, int typeId, Vector2 pos, Vector2 dir, string note = null, float amount = 0)
        {
            if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = o.Owner, TypeId = typeId, Position = pos, Direction = dir, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Len(dir) > 1e-4f ? V2.Norm(dir) : new Vector2(1, 0);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = s.Duration,
                Position = target.Position + d * s.Range, Direction = d, Amount = s.Range, Cause = o.Id, AbilityType = o.AbilityType, Note = s.Condition });
        }
        public Vector2 OwnerPos(IKitContext ctx, KitObject o) { Vector2 p; return ctx.TryPosition(o.Owner, out p) ? p : new Vector2(0, 0); }
        public Vector2 Aim(IKitContext ctx, KitObject o) { return ctx.AimOf(o.Owner) ?? (V2.Len(o.State.Vec("Direction")) > 0.1f ? V2.Norm(o.State.Vec("Direction")) : new Vector2(1, 0)); }
    }

    public static class UlricKit
    {
        public static UlricData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Off (default): the host applies the shared damage/heal modifier rule (Effects HitModifiers.Factor) to this kit's effects, so the kit
        /// leaves out the multipliers that rule covers. The kit gate runs scripts without the host and turns this on to keep its own multipliers.</summary>
        public static bool ApplyOwnModifiers = false;

        /// <summary>Measured switches (settled by UlricGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Heals by this Ulric on a recipient carrying his Lightbringer are x(1 + HealingIncrease).</summary>
            public static bool LightbringerAmplifiesOwnHeals = true;
            /// <summary>Ulric carrying his own Lightbringer adds another HealingIncrease to his heals (additive with the recipient's).</summary>
            public static bool LightbringerOnSourceToo = true;
            /// <summary>A self-heal counts Ulric's Lightbringer once. Measured split: his Health rises 16.1 but Support/energy credit 18.2 (twice); twice scores higher (95.5 vs 95.3).</summary>
            public static bool LightbringerSelfOnce = false;
            /// <summary>EnchantedWeapon: while the owner carries Lightbringer, Hammer of Justice (all three) deals +BonusDamage; the charged stun +BonusStunDuration.</summary>
            public static bool EnchantedNeedsLightbringer = true;
            /// <summary>EnchantedWeapon bonus damage also on the normal (uncharged) swings.</summary>
            public static bool EnchantedOnNormalSwings = true;
            /// <summary>HammerOfJusticeCharged: the first listed target takes Damage (20) + Stun, the others AreaDamage (12) (else every target Damage + Stun).</summary>
            public static bool ChargedPrimaryOnly = true;
            /// <summary>HammerOfJusticeCharged EnergyGain once per swing (else per target).</summary>
            public static bool ChargedEnergyOnce = true;
            /// <summary>HolyLight EnergyGain once per landing that heals someone (else per recipient).</summary>
            public static bool HolyLightEnergyOnce = true;
            /// <summary>HolyLight heals the owner too when inside the radius.</summary>
            public static bool HolyLightHealsOwner = true;
            /// <summary>HolyLight heals one recipient: the ally (self included) nearest TargetPosition (78/78 landings raise at most one Health).</summary>
            public static bool HolyLightSingleTarget = true;
            /// <summary>HolyLight recipient poses: post-move (removal snapshot) instead of pre-move (Strikes T8 says S-1).</summary>
            public static bool HolyLightPostMove = false;
            /// <summary>HammerOfJusticeCharged primary (Damage + Stun) = the hit nearest the owner (else the first listed).</summary>
            public static bool ChargedPrimaryNearest = true;
            /// <summary>Intervene ally contact: Lightbringer + Healing on both Ulric and the ally; EnergyGain on ally contact too.</summary>
            public static bool InterveneAllyEnergy = true;
            /// <summary>Intervene dash end without contact: allies within DashEndRadius get Lightbringer + Healing.</summary>
            public static bool InterveneEndFavor = true;
            /// <summary>DivineShield waves: 1 projectile per stack below ProjectilesLevel2, ProjectilesLevel2Count at >= Level2, Level3Count at >= Level3; 0 stacks = none.</summary>
            public static bool WavesNeedStacks = true;
            /// <summary>DivineShieldProjectile: a target already carrying RadiantHitBuff takes RadiantHitBuff.BonusDamage more.</summary>
            public static bool RadiantHitBonus = true;
            /// <summary>HolyFire: the SmiteProjectileThird target also takes AreaDamage (measured: no - it takes +BonusDamage 6, 28 = 22 + 6; others AreaDamage 16).</summary>
            public static bool HolyFireHitsPrimary = false;
            /// <summary>LightsEmbrace: each of the first HealTriggers shield stacks heals allies within Radius (owner included) by Healing[n-1].</summary>
            public static bool LightsEmbraceOnStack = true;
            /// <summary>AegisOfValorBuff multiplies the owner's damage by 1 + DamageFactor.</summary>
            public static bool AegisDamageFactor = true;
            /// <summary>AegisOfValor damage from RangeCurve(flight age) (else linear in |hit - origin| between MinDamageRange and MaxDamageRange).</summary>
            public static bool AegisDamageByCurveAge = true;
            /// <summary>Intervene knockback pushes owner -> target (else along the dash direction).</summary>
            public static bool InterveneKnockOwnerToTarget = false;
            /// <summary>LawBringerLeap spawns its projectile one frame early (look-ahead) instead of at age >= Duration.</summary>
            public static bool LawBringerLookAhead = false;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(UlricKit).Assembly.GetTypes())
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
            Data = new UlricData(cat);
            Scripts.AddRange(new KitScript[] {
                new HammerScript(Data), new HammerChargedScript(Data), new HolyLightScript(Data), new InterveneScript(Data), new CrusadeScript(Data),
                new DivineShieldScript(Data), new DivineShieldProjectileScript(Data), new SanctuaryScript(Data), new SmiteBuffScript(Data), new SmiteProjectileScript(Data),
                new LawBringerLeapScript(Data), new LawBringerProjectileScript(Data), new AegisOfValorScript(Data), new AegisOfValorBuffScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Hammer of Justice (HammerOfJustice, HammerOfJusticeSecond)
    /// <summary>Melee hit list = Strikes Melee (Angle 90, Radius 1.9, one target). Bespoke: Damage 10 + EnergyGain 6 per enemy;
    /// EnchantedWeapon (measured): +BonusDamage 3 while the owner carries Lightbringer.</summary>
    public sealed class HammerScript : KitScript
    {
        readonly UlricData d;
        public HammerScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HammerOfJustice", "HammerOfJusticeSecond" }; } }
        public override string Mechanism { get { return "Melee hit list (Strikes); Damage 10 + EnergyGain 6; EnchantedWeapon +3 while Lightbringer"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            float dmg = o.Type.Single("Damage") + (UlricKit.Measured.EnchantedOnNormalSwings ? HammerChargedScript.Enchanted(ctx, d, o) : 0);
            d.Damage(ctx, o, target.Id, dmg);
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
        }
    }

    /// <summary>HammerOfJusticeCharged (JusticeCharge Rage=1 swap, Cast library): AreaMelee (Angle 140, Radius 2.4) hit list = Strikes.
    /// Bespoke: primary target Damage 20 + BuffType Stun BuffDuration 0.5, other targets AreaDamage 12 (measured); EnergyGain 5;
    /// EnchantedWeapon +3 damage, +0.2 s stun while Lightbringer; Cleave +BonusDamage (no v410 evidence).</summary>
    public sealed class HammerChargedScript : KitScript
    {
        readonly UlricData d;
        public HammerChargedScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HammerOfJusticeCharged" }; } }
        public override string Mechanism { get { return "AreaMelee hit list (Strikes); first target Damage 20 + Stun 0.5, others AreaDamage 12; EnergyGain 5; EnchantedWeapon +3/+0.2 s while Lightbringer"; } }
        internal static bool EnchantedLive(IKitContext ctx, UlricData d, KitObject o)
        {
            if (!ctx.HasRite(o.Owner, d.EnchantedWeaponRite)) return false;
            if (!UlricKit.Measured.EnchantedNeedsLightbringer) return true;
            bool live; if (o.Scratch.ContainsKey("ench")) return (bool)o.Scratch["ench"];
            live = d.HasLiveBuff(ctx, o.Owner, d.Lightbringer.Id); o.Scratch["ench"] = live; return live;
        }
        internal static float Enchanted(IKitContext ctx, UlricData d, KitObject o) { return EnchantedLive(ctx, d, o) ? d.EnchantedBonusDamage : 0; }
        public override void OnSpawn(IKitContext ctx, KitObject o) { EnchantedLive(ctx, d, o); }
        public override void OnTick(IKitContext ctx, KitObject o) { if (!o.Scratch.ContainsKey("from")) o.Scratch["from"] = d.OwnerPos(ctx, o); }
        /// <summary>Hits of one tick are collected and resolved in OnMoved (same tick) so the primary can be the nearest.</summary>
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var pend = o.Get<List<CharacterView>>("pend", null); if (pend == null) o.Scratch["pend"] = pend = new List<CharacterView>();
            pend.Add(target);
            // Hosts that spawn melee after the tick's OnMoved phase (MatchSim: casts run after KitMoved) deliver the whole hit list right after
            // OnSpawn; resolve it on the spawn tick once every enemy of the component's list has arrived (replay gates attach no Melee component).
            var m = o.Component as Melee;
            if (m != null && pend.Count >= m.TargetsHit.Count(id => ctx.Characters.Any(c => c.Id == id && c.Team != o.Team))) OnMoved(ctx, o);
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            var pend = o.Get<List<CharacterView>>("pend", null); if (pend == null || pend.Count == 0) return;
            var p = o.Get("from", d.OwnerPos(ctx, o));
            var order = UlricKit.Measured.ChargedPrimaryNearest && o.Get("hits", 0) == 0 ? pend.OrderBy(c => V2.Dist(c.Position, p)).ToList() : pend.ToList();
            pend.Clear();
            foreach (var target in order)
            {
                int n = o.Get("hits", 0); o.Scratch["hits"] = n + 1;
                bool primary = n == 0 || !UlricKit.Measured.ChargedPrimaryOnly;
                float bonus = Enchanted(ctx, d, o) + (ctx.HasRite(o.Owner, d.CleaveRite) ? d.CleaveBonusDamage : 0);
                d.Damage(ctx, o, target.Id, (primary ? o.Type.Single("Damage") : o.Type.Single("AreaDamage")) + bonus);
                if (d.IsCharacter(target) && (!UlricKit.Measured.ChargedEnergyOnce || n == 0)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                if (primary) d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration") + (EnchantedLive(ctx, d, o) ? d.EnchantedBonusStun : 0), "stun");
            }
        }
    }

    // ---------------------------------------------------------------- Holy Light
    /// <summary>Throw landing (Strikes, TimeUntilHit 0.25, AlliesAndSelf). Bespoke on landing at TargetPosition: allies within Radius 1.4 +
    /// SpellCollisionRadius are healed Healing 14 (x1.15 on this Ulric's Lightbringer); EnergyGain 6; Devotion +HealingBonus vs Lightbringer and
    /// DivineAbundance SelfHealing (no v410 evidence). The HolyLightCooldownBooster (0.5 s per hit) is the Cast library's CooldownBooster.</summary>
    public sealed class HolyLightScript : KitScript
    {
        readonly UlricData d;
        public HolyLightScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HolyLight" }; } }
        public override string Mechanism { get { return "Throw landing; allies in Radius 1.4: Healing 14 (Lightbringer x1.15); EnergyGain 6; Devotion/DivineAbundance unverified"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            // measured: exactly one recipient, the ally (self included) nearest TargetPosition by centre distance inside Radius + body
            CharacterView best = default(CharacterView); float bd = float.MaxValue; int inside = 0;
            foreach (var c in ctx.Characters)
            {
                if (!UlricData.Ally(c, o.Team) || c.IsUnHitable) continue;
                if (!UlricKit.Measured.HolyLightHealsOwner && c.Id == o.Owner) continue;
                Vector2 p = c.Position; Vector2 q; if (UlricKit.Measured.HolyLightPostMove && ctx.TryPosition(c.Id, out q)) p = q;
                float dist = V2.Dist(p, at);
                if (dist > r + c.SpellCollisionRadius) continue;
                inside++;
                if (dist < bd) { bd = dist; best = c; }
            }
            var targets = UlricKit.Measured.HolyLightSingleTarget ? (inside > 0 ? new[] { best } : new CharacterView[0])
                : ctx.Characters.Where(c => UlricData.Ally(c, o.Team) && !c.IsUnHitable && V2.Dist(c.Position, at) <= r + c.SpellCollisionRadius).ToArray();
            int healed = 0;
            foreach (var c in targets)
            {
                float h = o.Type.Single("Healing");
                bool lb = d.HasLiveBuffFrom(ctx, c.Id, d.Lightbringer.Id, o.Owner);
                if (ctx.HasRite(o.Owner, d.DevotionRite) && lb) h += d.DevotionHealingBonus;
                float given = d.Heal(ctx, o, c.Id, h);
                if (ctx.HasRite(o.Owner, d.DivineAbundanceRite) && lb && c.Id != o.Owner) d.Heal(ctx, o, o.Owner, d.AbundanceSelfHealing, "DivineAbundance (unverified)");
                if (!UlricKit.Measured.HolyLightEnergyOnce || healed == 0) d.EnergyByHeal(ctx, o, o.Type.Single("EnergyGain"), c.Id, o.Type.Single("Healing"));
                healed++;
            }
        }
    }

    // ---------------------------------------------------------------- Intervene (Intervene, InterveneExtended)
    /// <summary>Dash (Movement: UseMinRange clamp [DashMinRange 4, Range 6], Duration*D/Range, ForcedStop on contact, IsUnHitable).
    /// Bespoke contacts (host events): ally (Radius 0.7) or dash end without contact (allies within DashEndRadius 2.4): Lightbringer
    /// BuffDuration 5.5 + Healing 9 on Ulric and the ally (the ally's JusticeCharge Rage refill is the Vitals stream); enemy (EnemyRadius 0.4
    /// at ForwardRange): Damage 12 (+Penitence 3), EnergyGain 5, Knockback 0.6/0.1 along the dash, Penitence debuff 3 s;
    /// DivineProtectionNew: HaloShieldBuff + 12 on contact (no v410 evidence).</summary>
    public class InterveneScript : KitScript
    {
        protected readonly UlricData d;
        public InterveneScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Intervene", "InterveneExtended" }; } }
        public override string Mechanism { get { return "Dash (Movement); ally contact / dash end: Lightbringer 5.5 s + Healing 9 on both; enemy contact: Damage 12 (+3 Penitence), EnergyGain 5, Knockback 0.6/0.1, Penitence 3 s"; } }
        protected Vector2 DashDir(KitObject o)
        {
            var dir = o.State.Vec("Direction"); if (V2.Len(dir) > 0.1f) return V2.Norm(dir);
            var tp = o.State.Vec("TargetPosition") - o.State.Vec("StartPosition"); return V2.Len(tp) > 0.1f ? V2.Norm(tp) : new Vector2(1, 0);
        }
        protected virtual void Favor(IKitContext ctx, KitObject o, EntityId ally)
        {
            var seen = o.Get<HashSet<EntityId>>("favored", null); if (seen == null) o.Scratch["favored"] = seen = new HashSet<EntityId>();
            float dur = o.Type.Single("BuffDuration");
            float allyGiven = o.Type.Single("Healing");
            foreach (var m in new[] { o.Owner, ally })
            {
                if (!seen.Add(m)) continue;
                float given = d.Heal(ctx, o, m, o.Type.Single("Healing"), "favor"); if (m == ally) allyGiven = given;
                d.Buff(ctx, o, m, o.Type.TypeId("BuffType"), dur, "favor");
                if (ctx.HasRite(o.Owner, d.DivineProtectionNewRite)) { d.Buff(ctx, o, m, d.HaloShield.Id, d.DivProtShieldDuration, "DivineProtection (unverified)"); d.Shield(ctx, o, m, d.DivProtShield, d.DivProtShieldDuration, "DivineProtection (unverified)"); }
            }
            if (UlricKit.Measured.InterveneAllyEnergy) d.EnergyByHeal(ctx, o, o.Type.Single("EnergyGain"), ally, o.Type.Single("Healing"));
        }
        protected virtual void EnemyHit(IKitContext ctx, KitObject o, CharacterView target)
        {
            bool pen = ctx.HasRite(o.Owner, d.PenitenceRite);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (pen ? d.PenitenceBonusDamage : 0));
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), UlricKit.Measured.InterveneKnockOwnerToTarget ? target.Position - d.OwnerPos(ctx, o) : DashDir(o));
            if (pen) d.Buff(ctx, o, target.Id, d.Penitence.Id, d.PenitenceDuration, "Penitence");
        }
        /// <summary>Host event: the dash touched <paramref name="target"/> (ally = favor, enemy = impact).</summary>
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            o.Scratch["contact"] = true;
            if (target.Team == o.Team) { if (target.Id != o.Owner) Favor(ctx, o, target.Id); }
            else if (!target.IsDead) EnemyHit(ctx, o, target);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!UlricKit.Measured.InterveneEndFavor || o.Get("contact", false) || reason == "Interrupted" || reason == "Blocked") return;
            Vector2 p = d.OwnerPos(ctx, o); float r = o.Type.Single("DashEndRadius");
            foreach (var c in ctx.Characters)
            {
                if (c.Id == o.Owner || !UlricData.Ally(c, o.Team)) continue;
                Vector2 q; if (!ctx.TryPosition(c.Id, out q)) q = c.Position;
                if (V2.Dist(p, q) <= r + c.SpellCollisionRadius) Favor(ctx, o, c.Id);
            }
        }
    }

    /// <summary>Crusade (EX Intervene): Dash (Movement). Contacts: enemies Damage 12 + DebuffType (GradualSlow) DebuffDuration 1.5; allies
    /// Healing 9 + Lightbringer BuffDuration 4 on both; dash end: allies within DashEndRadius. 1 v410 cast.</summary>
    public sealed class CrusadeScript : InterveneScript
    {
        public CrusadeScript(UlricData d) : base(d) { }
        public override string[] Types { get { return new[] { "Crusade" }; } }
        public override string Mechanism { get { return "EX dash (Movement); enemies Damage 12 + GradualSlow 1.5 s; allies Healing 9 + Lightbringer 4 s on both"; } }
        protected override void EnemyHit(IKitContext ctx, KitObject o, CharacterView target)
        {
            var hit = o.Get<HashSet<EntityId>>("hit", null); if (hit == null) o.Scratch["hit"] = hit = new HashSet<EntityId>();
            if (!hit.Add(target.Id)) return;
            bool pen = ctx.HasRite(o.Owner, d.PenitenceRite);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (pen ? d.PenitenceBonusDamage : 0));
            d.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "slow");
            if (pen) d.Buff(ctx, o, target.Id, d.Penitence.Id, d.PenitenceDuration, "Penitence");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) { if (target.Id != o.Owner) Favor(ctx, o, target.Id); }
            else if (!target.IsDead) EnemyHit(ctx, o, target);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted") return;
            Vector2 p = d.OwnerPos(ctx, o); float r = o.Type.Single("DashEndRadius");
            foreach (var c in ctx.Characters)
            {
                if (c.Id == o.Owner || !UlricData.Ally(c, o.Team)) continue;
                Vector2 q; if (!ctx.TryPosition(c.Id, out q)) q = c.Position;
                if (V2.Dist(p, q) <= r + c.SpellCollisionRadius) Favor(ctx, o, c.Id);
            }
        }
    }

    // ---------------------------------------------------------------- Divine Shield (Radiant Shield in the old host)
    /// <summary>DirectionalShield buff (Angle 150, Duration 1.5): blocked hits are host events (ShieldStacks, synced). Bespoke on removal:
    /// fires DivineShieldProjectile waves through DivineShieldFireHelper (Angle 6 spread): 1 at ShieldStacks 1, ProjectilesLevel2Count 3 at
    /// >= ProjectilesLevel2, ProjectilesLevel3Count 5 at >= ProjectilesLevel3 (measured); LightsEmbrace: each of the first HealTriggers stacks
    /// heals allies within Radius 3 by Healing[n-1] (12/6/3); RadiantShield: RadiantShieldBuff haste per stack (no v410 evidence).</summary>
    public sealed class DivineShieldScript : KitScript
    {
        readonly UlricData d;
        public DivineShieldScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DivineShieldBuff" }; } }
        public override string Mechanism { get { return "DirectionalShield; blocks = ShieldStacks (host); removal: waves 1 / 3 (>=2) / 5 (>=3) DivineShieldProjectile; LightsEmbrace heal 12/6/3 per stack in Radius 3"; } }
        public static int Waves(RetailType t, int stacks)
        {
            if (stacks >= t.Int("ProjectilesLevel3")) return t.Int("ProjectilesLevel3Count");
            if (stacks >= t.Int("ProjectilesLevel2")) return t.Int("ProjectilesLevel2Count");
            return stacks > 0 || !UlricKit.Measured.WavesNeedStacks ? 1 : 0;
        }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit) { OnHit(ctx, o, attacker, hit.At); }
        /// <summary>Host event: a hit was blocked by the shield (ShieldStacks +1).</summary>
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView attacker, Vector2 at)
        {
            int n = o.Get("stacks", 0) + 1; o.Scratch["stacks"] = n;
            if (UlricKit.Measured.LightsEmbraceOnStack && ctx.HasRite(o.Owner, d.LightsEmbraceRite) && n <= d.LightsEmbraceTriggers && d.LightsEmbraceHealing.Length > 0)
            {
                float h = (float)d.LightsEmbraceHealing[Math.Min(n, d.LightsEmbraceHealing.Length) - 1];
                Vector2 p = d.OwnerPos(ctx, o);
                foreach (var c in ctx.Characters)
                {
                    if (!UlricData.Ally(c, o.Team)) continue;
                    Vector2 q; if (!ctx.TryPosition(c.Id, out q)) q = c.Position;
                    if (c.Id == o.Owner || V2.Dist(p, q) <= d.LightsEmbraceRadius + c.SpellCollisionRadius) d.Heal(ctx, o, c.Id, h, "LightsEmbrace");
                }
            }
            if (ctx.HasRite(o.Owner, d.RadiantShieldRite)) d.Buff(ctx, o, o.Owner, d.RadiantShieldBuff.Id, 0, "RadiantShield (unverified)", n);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Replaced") return;
            int stacks = Math.Max(o.Get("stacks", 0), o.State.Int("ShieldStacks"));
            int n = Waves(o.Type, stacks);
            var aim = d.Aim(ctx, o); var p = d.OwnerPos(ctx, o);
            for (int i = 0; i < n; i++) d.Spawn(ctx, o, o.Type.TypeId("ProjectileType"), p, aim, "wave", stacks);
        }
    }

    /// <summary>DivineShieldProjectile: piercing Projectile flight (Range 9, Speed 26). Bespoke per enemy pierced (host event): Damage 12
    /// (+RadiantHitBuff.BonusDamage 6 if the target still carries RadiantHitBuff from an earlier wave, measured), EnergyGain 4, Knockback
    /// 0.6/0.1 along the flight, BlindingLightBlind BuffDuration 2, HitBuff RadiantHitBuff 0.5 s.</summary>
    public sealed class DivineShieldProjectileScript : KitScript
    {
        readonly UlricData d;
        public DivineShieldProjectileScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DivineShieldProjectile" }; } }
        public override string Mechanism { get { return "piercing Projectile; per enemy: Damage 12 (+6 vs RadiantHitBuff), EnergyGain 4, Knockback 0.6/0.1, Blind 2 s, RadiantHitBuff 0.5 s"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool rh = d.HasLiveBuff(ctx, target.Id, d.RadiantHit.Id);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (UlricKit.Measured.RadiantHitBonus && rh ? d.RadiantHit.Single("BonusDamage") : 0));
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), o.State.Vec("Direction"));
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "blind");
            d.Buff(ctx, o, target.Id, o.Type.TypeId("HitBuff"), 0, "radiant hit");
        }
    }

    // ---------------------------------------------------------------- Sanctuary (EX Divine Shield)
    /// <summary>PBAoE (Radius 4, IgnoreEnemies). Bespoke: allies inside (owner included): Healing 18 + SanctuaryShield (ShieldAmount 18, 2.5 s);
    /// dispel (DispelLevel 4) of debuffs is the Effects dispel. 1 v410 cast.</summary>
    public sealed class SanctuaryScript : KitScript
    {
        readonly UlricData d;
        public SanctuaryScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Sanctuary" }; } }
        public override string Mechanism { get { return "PBAoE allies Radius 4: Healing 18 + SanctuaryShield 18 (2.5 s)"; } }
        /// <summary>Impact on spawn+1 (Strikes PBAoE rule A7; SanctuaryShield recorded one tick after the Sanctuary spawn).</summary>
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (ctx.NowMillis == o.SpawnMillis || o.Get("done", false)) return;
            o.Scratch["done"] = true;
            Vector2 p = o.State.Has("Position") && V2.Len(o.State.Vec("Position")) > 0 ? o.State.Vec("Position") : d.OwnerPos(ctx, o);
            foreach (var c in ctx.Characters)
            {
                if (!UlricData.Ally(c, o.Team)) continue;
                if (c.Id != o.Owner && V2.Dist(c.Position, p) > o.Type.Single("Radius") + c.SpellCollisionRadius) continue;
                d.Heal(ctx, o, c.Id, o.Type.Single("Healing"));
                d.Buff(ctx, o, c.Id, d.SanctuaryShield.Id, d.SanctuaryShield.Single("Duration"), "shield");
                d.Shield(ctx, o, c.Id, d.SanctuaryShield.Single("ShieldAmount"), d.SanctuaryShield.Single("Duration"), "Sanctuary");
            }
        }
    }

    // ---------------------------------------------------------------- Smite
    /// <summary>SmiteBuff (Charges 3, Duration 5): the slot becomes SmiteProjectileAbility (cast pipeline AbilityNext chain); Halo: HaloShieldBuff +
    /// ShieldAmount 12 on Ulric at cast. Charges/expiry are Effects bookkeeping.</summary>
    public sealed class SmiteBuffScript : KitScript
    {
        readonly UlricData d;
        public SmiteBuffScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SmiteBuff" }; } }
        public override string Mechanism { get { return "Charges 3 buff: slot AbilitySlot (0-based) casts ProjectileAbility while live (AbilityNext chain), restored on removal; Halo: HaloShieldBuff + 12 shield on Ulric at cast"; } }
        // AbilitySlot is 0-based (4 = Ability5 = SmiteAbility). v410 261124-060238: the recording Paladin's slot-5 presses during SmiteBuff
        // start SmiteProjectileAbility / Second (the sim rejected SmiteAbility on cooldown without the swap).
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var tg = o.Target.IsNone ? o.Owner : o.Target;
            int proj = o.Type.TypeId("ProjectileAbility");
            if (proj != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.SwapAbility, Target = tg, TypeId = proj, Amount = o.Type.Int("AbilitySlot") + 1, Cause = o.Id, Note = "SmiteBuff" });
            if (!ctx.HasRite(o.Owner, d.HaloRite)) return;
            d.Buff(ctx, o, tg, d.HaloShield.Id, d.HaloShield.Single("Duration"), "Halo");
            d.Shield(ctx, o, tg, d.HaloShieldAmount, d.HaloShield.Single("Duration"), "Halo");
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var tg = o.Target.IsNone ? o.Owner : o.Target;
            if (o.Type.TypeId("ProjectileAbility") != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.SwapAbility, Target = tg, TypeId = 0, Amount = o.Type.Int("AbilitySlot") + 1, Cause = o.Id, Note = reason });
        }
    }

    /// <summary>SmiteProjectile / Second / Third: Projectile flight (Speed 22, Range 8.5). Bespoke: Damage 14/18/22 + EnergyGain 7;
    /// HolyFire (TriggerSpell = SmiteProjectileThird): AreaDamage 16 to enemies within Radius 2.6 of the hit (measured); HolyShackles slow
    /// SlowFactors[ProjectileNumber] for Duration 1.2 (no v410 evidence).</summary>
    public sealed class SmiteProjectileScript : KitScript
    {
        readonly UlricData d;
        public SmiteProjectileScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SmiteProjectile", "SmiteProjectileSecond", "SmiteProjectileThird" }; } }
        public override string Mechanism { get { return "Projectile; Damage 14/18/22 + EnergyGain 7; HolyFire: third hit AreaDamage 16 Radius 2.6; HolyShackles slow; the last charge consumes SmiteBuff"; } }
        /// <summary>The projectile spending SmiteBuff's last charge (ProjectileNumber + 1 = Charges) removes the buff on its spawn tick
        /// (v409 240402-051833: SmiteBuff removal on the SmiteProjectileThird spawn tick, every Smite with three casts).</summary>
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.Type.Int("ProjectileNumber") + 1 < d.SmiteBuff.Int("Charges", 3)) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = d.SmiteBuff.Id, Cause = o.Id, Note = KitRemoveReason.Consumed });
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool holyFire = ctx.HasRite(o.Owner, d.HolyFireRite) && o.Type.Name == "SmiteProjectileThird";
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (holyFire ? d.HolyFireBonusDamage : 0));
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (ctx.HasRite(o.Owner, d.HolyShacklesRite) && d.ShacklesSlow.Length > 0)
                d.Buff(ctx, o, target.Id, d.ShacklesBuff, d.ShacklesDuration, "HolyShackles (unverified)", (float)d.ShacklesSlow[Math.Min(o.Type.Int("ProjectileNumber"), d.ShacklesSlow.Length - 1)]);
            if (holyFire)
            {
                foreach (var c in ctx.Characters)
                {
                    if ((!UlricData.Enemy(c, o.Team) || !d.IsCharacter(c)) && c.Id != target.Id) continue;
                    if (c.Id == target.Id ? !UlricKit.Measured.HolyFireHitsPrimary : V2.Dist(c.Position, at) > d.HolyFireRadius + c.SpellCollisionRadius) continue;
                    d.Damage(ctx, o, c.Id, d.HolyFireAreaDamage, "HolyFire");
                }
            }
        }
    }

    // ---------------------------------------------------------------- Law Bringer
    /// <summary>LawBringerLeap: TravelBuff in place (Movement MaxRange 0, Duration 0.7, PostWait 0.1). Bespoke: AreaSpell LawBringerProjectile
    /// spawned along the leap Direction at the landing (age >= Duration on the world clock, measured spawn tick).</summary>
    public sealed class LawBringerLeapScript : KitScript
    {
        readonly UlricData d;
        public LawBringerLeapScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "LawBringerLeap" }; } }
        public override string Mechanism { get { return "TravelBuff hop in place; landing at Duration: spawns LawBringerProjectile along Direction"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            if (ctx.NowMillis - o.SpawnMillis + LawBringerLookAhead(ctx) < dur * 1000 - 0.5f) return;
            o.Scratch["landed"] = true;
            d.Spawn(ctx, o, o.Type.TypeId("AreaSpell"), d.OwnerPos(ctx, o), d.Aim(ctx, o), "landing");
        }
        static int LawBringerLookAhead(IKitContext ctx) { return UlricKit.Measured.LawBringerLookAhead ? ctx.FrameMillis : 0; }
    }

    /// <summary>LawBringerProjectile: Projectile flight with PositionCurve (Range 6, Speed 24). Bespoke per enemy hit: Damage 10, BuffType
    /// LawBringerInAir (StunDuration 1.8, airborne); Vindicator: Intervene cooldown -InterveneCooldownReduction (no v410 evidence).</summary>
    public sealed class LawBringerProjectileScript : KitScript
    {
        readonly UlricData d;
        public LawBringerProjectileScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "LawBringerProjectile" }; } }
        public override string Mechanism { get { return "Projectile (PositionCurve); per enemy: Damage 10 + LawBringerInAir 1.8 s; Vindicator Intervene cooldown"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("StunDuration"), "airborne");
            if (ctx.HasRite(o.Owner, d.VindicatorRite)) ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Target = o.Owner, TypeId = d.InterveneAbility, Amount = d.VindicatorInterveneReduction, Note = "Vindicator" });
        }
    }

    // ---------------------------------------------------------------- Aegis of Valor (ultimate)
    /// <summary>AegisOfValor: CurveProjectile toward TargetPosition (Projectile component, guide = owner). Bespoke on the enemy hit (host event):
    /// damage MinDamage 28 .. MaxDamage 44 linear in the travelled distance between MinDamageRange 2 and MaxDamageRange 10 (measured),
    /// BuffType Incapacitate BuffDuration 2.2, ThrowPickupSpell AegisOfValorInAirSpell spawned at the hit (Strikes Throw lands it).</summary>
    public sealed class AegisOfValorScript : KitScript
    {
        readonly UlricData d;
        public AegisOfValorScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AegisOfValor" }; } }
        public override string Mechanism { get { return "Curve projectile; enemy hit: damage 28..44 by distance 2..10 m, Incapacitate 2.2 s, AegisOfValorInAirSpell at the hit"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { o.Scratch["origin"] = d.OwnerPos(ctx, o); }
        /// <summary>Measured (5/5 within 0.1): damage = MinDamage + (MaxDamage - MinDamage) x clamp(RangeCurve(age / MaxLifeTime) x MaxDamageRange / MaxRange),
        /// age = world-clock flight age at the hit (t3568: 272 ms -> 37.1, t13102: 136 ms -> 33.1).</summary>
        public static float DamageAtAge(RetailType t, float ageSeconds)
        {
            var rc = CurveSampler.For(t, "RangeCurve"); float lt = t.Single("MaxLifeTime");
            float u = lt > 0 ? Math.Min(1, ageSeconds / lt) : 1;
            float f = (rc != null ? rc.Sample(u) : u) * t.Single("MaxDamageRange") / Math.Max(1e-3f, t.Single("MaxRange"));
            f = Math.Max(0, Math.Min(1, f));
            return t.Single("MinDamage") + f * (t.Single("MaxDamage") - t.Single("MinDamage"));
        }
        public static float DamageAt(RetailType t, float dist)
        {
            float a = t.Single("MinDamageRange"), b = t.Single("MaxDamageRange");
            float f = b > a ? Math.Max(0, Math.Min(1, (dist - a) / (b - a))) : 1;
            return t.Single("MinDamage") + f * (t.Single("MaxDamage") - t.Single("MinDamage"));
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var origin = o.Get("origin", d.OwnerPos(ctx, o));
            float dist = V2.Dist(origin, at); o.Scratch["dist"] = dist;
            float aimDist = V2.Dist(origin, o.State.Vec("TargetPosition")), age = ctx.NowMillis - o.SpawnMillis, ownNow = V2.Dist(d.OwnerPos(ctx, o), at);
            var rc = CurveSampler.For(o.Type, "RangeCurve"); float lt = o.Type.Single("MaxLifeTime");
            string curve = rc == null ? "no curve" : "rc(u) " + rc.Sample(age / 1000f / lt).ToString("0.000") + " rc(u+1f) " + rc.Sample((age + 34) / 1000f / lt).ToString("0.000") + " rc(.25) " + rc.Sample(0.25f).ToString("0.000") + " rc(.5) " + rc.Sample(0.5f).ToString("0.000") + " rc(1) " + rc.Sample(1f).ToString("0.000");
            float dmg = UlricKit.Measured.AegisDamageByCurveAge ? DamageAtAge(o.Type, age / 1000f) : DamageAt(o.Type, dist);
            d.Damage(ctx, o, target.Id, (float)Math.Round(dmg, 1), "dist " + dist.ToString("0.00") + " aim " + aimDist.ToString("0.00") + " age " + age + " ms own " + ownNow.ToString("0.00") + " " + curve);
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), o.Type.Single("BuffDuration"), "incapacitate");
            d.Spawn(ctx, o, o.Type.TypeId("ThrowPickupSpell"), at, V2.Norm(o.State.Vec("Direction")), "pickup throw");
        }
    }

    /// <summary>AegisOfValorBuff (pickup of the returned shield, PickUp host event): Shield 24 for Duration 5; DamageFactor/HasteFactor 0.25 are
    /// the Effects fold; AegisOfPower x Factor (no v410 evidence).</summary>
    public sealed class AegisOfValorBuffScript : KitScript
    {
        readonly UlricData d;
        public AegisOfValorBuffScript(UlricData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AegisOfValorBuff" }; } }
        public override string Mechanism { get { return "pickup buff: Shield 24 for 5 s (haste/damage 0.25 = Effects fold)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var tg = o.Target.IsNone ? o.Owner : o.Target;
            d.Shield(ctx, o, tg, o.Type.Single("Shield"), o.Type.Single("Duration"), "AegisOfValorBuff");
        }
    }
}
