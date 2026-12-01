// Raigon (retail folder Characters\Swordmaster) kit scripts on the data-driven host. Only the bespoke residue lives here; melee hit lists
// (SwordSlash*, SlicingWinds*, ParryCounterattack: Strikes Melee, ParryCounterattack aim = StrikeRules exception), projectile flight
// (SeismicShock, TectonicShock, SlicingWinds*Projectile: Projectile component, piercing), dash / travel / knockback motion (Movement:
// Retribution and DragonPalm hold rules, KnockbackRules), buff timing and speed folds come from the family components. Every number is a
// retail constant read from Gameplay.go.bin by name; measured rules are marked "measured" with the gate that settles them
// (outputs/Data host - Raigon kit gate.json, RaigonGate.exe on the v410 recording 261124-053721, the only one with a Swordmaster).
//
// Kit-level state (RaigonData.Ledger): the Rage component (Swordmaster MaxRage 3: +Rage per primary hit, spent by Retribution) and the
// Slicing Winds charges (SlicingWindsBuff MaxCharges 3, alternating SlicingWindsBuff / SlicingWindsBuffSecond). KitApi has no resource
// effect, so the host reads RaigonKit.Data.RageOf(champion) (change request in the gate report).
//
// Install: RaigonKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Raigon
{
    /// <summary>Per-champion kit state the scripts share (server-only on retail: Rage is a synced Character field, charges live on the buffs).</summary>
    public sealed class RaigonLedger
    {
        public int Rage, WindCharges;
        /// <summary>The live Slicing Winds stance buff type (0 = none).</summary>
        public int WindBuff;
        /// <summary>Target of the last Slicing Winds melee hit (the projectile's Targets list starts with it).</summary>
        public EntityId WindMeleeTarget; public int WindMeleeMillis = -1;
        public int LastCounterMillis = int.MinValue / 2;
        /// <summary>Target of the last Wrath of the Tiger dash contact (first slash pass).</summary>
        public EntityId WrathTarget;
    }

    /// <summary>Kit-wide type ids and rite constants, resolved by name.</summary>
    public sealed class RaigonData
    {
        public readonly RetailCatalog Cat;
        public readonly int MaxRage, Knockback = 39, RetributionAbility, WindBuff1, WindBuff2, WindMaxCharges;
        public readonly int OverflowingRite, RoyalDescentRite, HawkDiveRite, BindingLightRite, HeadlongRushRite, InvigorateRite, RiposteRite, DuelistRite,
            AerialStrikeRite, PerilousHeightRite, SeismicRetributionRite, DragonMasteryRite, TigerDragonRite, SoaringSpeedRite, AcrobaticsRite;
        public readonly int OverflowingCharges, RoyalSlowType, HawkBuff, BindingSlowType, PerilousBuff, PerilousBuffEX, PerilousArea, DuelistActivate,
            RiposteRecastAbility, RiposteRecastBuff, RiposteSlot, SeismicRageGain, SoaringHasteType, DuelistMaxCharge;
        public readonly float RoyalBonus, RoyalSlowDuration, HawkDuration, HawkFactor, BindingBase, BindingPerRage, InvigorateHealing, InvigorateRadius,
            DuelistHealing, RiposteMinRecast, SeismicCooldown, SoaringHasteDuration, SoaringHasteFactor;
        readonly Dictionary<EntityId, RaigonLedger> ledgers = new Dictionary<EntityId, RaigonLedger>();

        public RaigonData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(@"Characters\Swordmaster", StringComparison.Ordinal)) ?? cat.Find(n);
            MaxRage = T("Swordmaster").Int("MaxRage", 3);
            RetributionAbility = T("SwordSlash").TypeId("AbilityType");
            WindBuff1 = T("SlicingWindsBuff").Id; WindBuff2 = T("SlicingWindsBuffSecond").Id; WindMaxCharges = T("SlicingWindsBuff").Int("MaxCharges", 3);
            var op = T("OverflowingPowerUpgrade"); OverflowingRite = op.Id; OverflowingCharges = op.Int("OverflowingPowerCharges", 1);
            var rd = T("RoyalDescentUpgrade"); RoyalDescentRite = rd.Id; RoyalBonus = rd.Single("RoyalDescentBonusDamage"); RoyalSlowType = rd.TypeId("SlowType"); RoyalSlowDuration = rd.Single("SlowDuration");
            var hd = T("HawkDiveUpgrade"); HawkDiveRite = hd.Id; HawkBuff = hd.TypeId("BuffType"); HawkDuration = hd.Single("BuffDuration"); HawkFactor = hd.Single("WeakenFactor");
            var bl = T("BindingLightUpgrade"); BindingLightRite = bl.Id; BindingSlowType = bl.TypeId("SlowType"); BindingBase = bl.Single("SlowDuration"); BindingPerRage = bl.Single("SlowBonusDuration");
            HeadlongRushRite = T("HeadlongRushUpgrade").Id;
            var iv = T("InvigorateUpgrade"); InvigorateRite = iv.Id; InvigorateHealing = iv.Single("Healing"); InvigorateRadius = iv.Single("Radius");
            var rp = T("RiposteUpgrade"); RiposteRite = rp.Id; RiposteRecastAbility = rp.TypeId("RecastAbility"); RiposteRecastBuff = rp.TypeId("RecastBuff"); RiposteSlot = rp.Int("RecastAbilitySlot", 3); RiposteMinRecast = rp.Single("MinRecastAbilityDuration");
            var du = T("DuelistUpgrade"); DuelistRite = du.Id; DuelistHealing = du.Single("Healing"); DuelistActivate = du.TypeId("SlicingWindsActivateSpell"); DuelistMaxCharge = du.Int("MaxChargeGain", 1);
            AerialStrikeRite = T("AerialStrikeUpgrade").Id;
            var ph = T("PerilousHeightUpgrade"); PerilousHeightRite = ph.Id; PerilousBuff = ph.TypeId("BuffType"); PerilousBuffEX = ph.TypeId("BuffTypeEX"); PerilousArea = ph.TypeId("AreaSpell");
            var sr = T("SeismicRetributionUpgrade"); SeismicRetributionRite = sr.Id; SeismicRageGain = sr.Int("WeaponCharges", 2); SeismicCooldown = sr.Single("CooldownReduction");
            DragonMasteryRite = T("DragonMasteryUpgrade").Id; TigerDragonRite = T("TheTigerAndTheDragonUpgrade").Id; AcrobaticsRite = T("AcrobaticsUpgrade").Id;
            var ss = T("SoaringSpeedUpgrade"); SoaringSpeedRite = ss.Id; SoaringHasteType = ss.TypeId("HasteType"); SoaringHasteDuration = ss.Single("HasteDuration"); SoaringHasteFactor = ss.Single("HasteFactor");
        }

        public RaigonLedger Ledger(EntityId champion) { RaigonLedger l; if (!ledgers.TryGetValue(champion, out l)) ledgers[champion] = l = new RaigonLedger(); return l; }
        /// <summary>Rage the host writes to the champion's Rage field.</summary>
        public int RageOf(EntityId champion) { RaigonLedger l; return ledgers.TryGetValue(champion, out l) ? l.Rage : 0; }
        public void Reset() { ledgers.Clear(); }

        /// <summary>Champions and training dummies (ArenaDummy takes debuffs, knockbacks and gives energy like a champion; measured) as opposed to Living objects.</summary>
        public bool IsChampion(CharacterView c) { RetailType t; return c.TypeId != 0 && Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy"); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead && !c.IsUnHitable; }

        public static void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Energy(IKitContext ctx, KitObject o, float amount)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id }); }
        public static void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration = 0, string note = null, float amount = 0)
        { if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void Unbuff(IKitContext ctx, KitObject o, EntityId target, int type, string note = null)
        { if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = target, TypeId = type, Cause = o.Id, Note = note }); }
        public static void Knock(IKitContext ctx, KitObject o, EntityId target, Vector2 from, Vector2 push, int type, float range, float duration)
        {
            var d = V2.Norm(push);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Position = from + d * range,
                Direction = d, Amount = range, Cause = o.Id, AbilityType = o.AbilityType });
        }
        public static void Spawn(IKitContext ctx, KitObject o, int type, Vector2 pos, Vector2 dir, EntityId target = default(EntityId), string note = null)
        { if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = target, TypeId = type, Position = pos, Direction = dir, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public static void CooldownCut(IKitContext ctx, EntityId champion, int ability, float seconds, string note)
        { if (seconds > 0 && ability != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Target = champion, TypeId = ability, Amount = seconds, Note = note }); }
        public static void End(IKitContext ctx, KitObject o, string note)
        {
            if (o.Get("done", false)) return;
            o.Scratch["done"] = true;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Cause = o.Id, Note = note });
        }
        public static Vector2 Pos(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }

        /// <summary>Rage component: +gain capped at MaxRage (Swordmaster primary hits, SeismicRetribution).</summary>
        public void AddRage(EntityId champion, int gain) { var l = Ledger(champion); l.Rage = Math.Min(MaxRage, l.Rage + Math.Max(0, gain)); }

        /// <summary>Slicing Winds charges: +n (cap MaxCharges); the stance buff SlicingWindsBuff appears when charges go 0 -> n.</summary>
        public void GrantWind(IKitContext ctx, KitObject o, int n, string note)
        {
            var l = Ledger(o.Owner);
            if (n <= 0) return;
            bool was = l.WindCharges > 0;
            l.WindCharges = Math.Min(WindMaxCharges, l.WindCharges + n);
            if (!was) { l.WindBuff = WindBuff1; Buff(ctx, o, o.Owner, WindBuff1, 0, note); }
        }
    }

    public static class RaigonKit
    {
        public static RaigonData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();

        /// <summary>Measured switches (settled by RaigonGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>HeavenlyStrike lands on the first tick with age >= Duration (0 = no look-ahead, 1 = one-frame look-ahead).</summary>
            public static float HeavenlyLookAhead = 0;
            /// <summary>Landing shape: 0 = capsule from the landing point along Direction for Range (2.25) with Radius (0.5) + body (TeamArena),
            /// 1 = circle Range + body around the landing point.</summary>
            public static float HeavenlyShape = 0;
            /// <summary>Landing point: owner post-move pose (true) or the synced TargetPosition (false).</summary>
            public static bool HeavenlyLandAtOwner = true;
            /// <summary>HeavenlyStrike EnergyGain per champion hit (true) or once per landing that hit (false).</summary>
            public static bool HeavenlyEnergyPerTarget = true;
            /// <summary>OverflowingPower grants OverflowingPowerCharges per champion hit (true) or once per landing (false).</summary>
            public static bool OverflowingPerTarget = true;
            /// <summary>RetributionChannel strikes on the first tick with age (+ frame if look-ahead) >= ImpactDelay.</summary>
            public static bool ChannelLookAhead = false;
            /// <summary>RetributionChannel cone origin: owner post-move pose (true) or pre-move (false).</summary>
            public static bool ChannelPostMove = false;
            /// <summary>Retribution spends Rage at the strike even with no hit (true) or only after a hit (false; always at channel end).</summary>
            public static bool RageSpentOnStrike = false;
            /// <summary>RetributionChannel end clears Rage, hit or miss (measured: 4 drops with no hit land on the channel removal tick).</summary>
            public static bool RageResetAtChannelEnd = true;
            /// <summary>Primary hits on non-champion Living objects also give Rage (never energy).</summary>
            public static bool ObjectHitsGiveRage = true;
            /// <summary>Parry: a further trigger inside ParryAnimationTime of the previous counterattack spawns no new counter.</summary>
            public static bool CounterLockout = false;
            /// <summary>PerilousHeightArea: the landed target takes TargetDamage, other enemies in Radius AreaDamage (false: others take both).</summary>
            public static bool PerilousSplitDamage = true;
            /// <summary>SlicingWinds melee self-heal counts the Healing constant once per hit.</summary>
            public static bool WindMeleeHeals = true;
            /// <summary>DragonPalm knockback direction owner -> target (true) or the dash direction (false).</summary>
            public static bool PalmPushFromOwner = false;
            /// <summary>RetributionChannel knockback along the channel Direction (true) or radial from the owner (false).</summary>
            public static bool ChannelPushAlongDirection = true;
        }

        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears per-match script ledgers so state never leaks between matches/drills that reuse entity ids: static Dictionary/HashSet fields
        /// keyed by EntityId or string on any type of this assembly, and EntityId-keyed collections on the kit Data (Rage, last-hit clocks).
        /// Replay gates never call it.</summary>
        public static void Reset()
        {
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var t in typeof(RaigonKit).Assembly.GetTypes())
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
            Data = new RaigonData(cat);
            Scripts.AddRange(new KitScript[] {
                new SwordSlashScript(Data), new SlicingWindsScript(Data), new SlicingWindsProjectileScript(Data), new SlicingWindsBuffScript(Data),
                new SlicingWindsActivateScript(Data), new HeavenlyStrikeScript(Data), new RetributionScript(Data), new RetributionChannelScript(Data),
                new ParryScript(Data), new ParryCounterattackScript(Data), new RiposteScript(Data), new SeismicShockScript(Data), new ShockDebuffScript(Data),
                new PerilousHeightAreaScript(Data), new DragonPalmScript(Data), new DragonPalmWallScript(Data), new AerialStrikeScript(Data),
                new WrathDashScript(Data), new WrathAreaSlashScript(Data), new WrathTargetDebuffScript(Data), new WrathGenericScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    static class Ticks
    {
        /// <summary>Retail Ticks component (Effects B7): TickOnImpact k*D/(n-1) else (k+1)*D/n; a tick fires on the world tick where
        /// age + frame >= its time (one-frame look-ahead, as the Ashka/Lucie kits).</summary>
        public static int Due(KitObject o, IKitContext ctx, float duration, int count, bool onImpact)
        {
            if (count <= 0) return 0;
            int done = o.Get("ticks", 0), fired = 0;
            float look = (ctx.NowMillis - o.SpawnMillis + ctx.FrameMillis) / 1000f;
            while (done < count)
            {
                float at = onImpact ? (count <= 1 ? 0 : done * duration / (count - 1)) : (done + 1) * duration / count;
                if (look < at - 0.0005f) break;
                done++; fired++;
            }
            o.Scratch["ticks"] = done;
            return fired;
        }
    }

    // ---------------------------------------------------------------- Sword Slash chain
    /// <summary>SwordSlash -> SwordSlashSecond chain (Cast AbilityNext/AbilityResetTime), hit list = Strikes Melee (single target, 100%).
    /// Hit: Damage + EnergyGain (vocabulary), Rage +Rage (cap MaxRage), Retribution (AbilityType constant) cooldown -CooldownReduction.</summary>
    public sealed class SwordSlashScript : KitScript
    {
        readonly RaigonData d;
        public SwordSlashScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SwordSlash", "SwordSlashSecond" }; } }
        public override string Mechanism { get { return "Melee component hit; Damage+EnergyGain, Rage +1 (MaxRage 3), Retribution cooldown -CooldownReduction"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            PrimaryHit(d, ctx, o, target);
        }
        internal static void PrimaryHit(RaigonData d, IKitContext ctx, KitObject o, CharacterView target)
        {
            var v = HitVocabulary.From(o.Type);
            bool champ = d.IsChampion(target);
            RaigonData.Damage(ctx, o, target.Id, v.Damage);
            if (champ) RaigonData.Energy(ctx, o, v.EnergyGain);   // measured: Living-object hits give no energy (7/7) ...
            if (champ || RaigonKit.Measured.ObjectHitsGiveRage) d.AddRage(o.Owner, o.Type.Int("Rage", 0));   // ... but do give Rage (2/2)
            RaigonData.CooldownCut(ctx, o.Owner, o.Type.TypeId("AbilityType"), o.Type.Single("CooldownReduction"), "primary hit");
        }
    }

    // ---------------------------------------------------------------- Slicing Winds (empowered primary) + stance buffs + projectile
    /// <summary>Empowered primary while a SlicingWindsBuff stance is live (Cast swaps the primary to the buff's PrimaryAttack). Release: BuffRemoved
    /// leaves the owner, charges -1, BuffAdded appears when charges remain; CastProjectile spawns (host: next tick, owner pose, aim). Hit: as
    /// SwordSlash plus Healing to the owner.</summary>
    public sealed class SlicingWindsScript : KitScript
    {
        readonly RaigonData d;
        public SlicingWindsScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SlicingWinds", "SlicingWindsSecond" }; } }
        public override string Mechanism { get { return "Melee component hit; release: stance buff swap (charges-1), CastProjectile; hit: Damage+EnergyGain+Healing(owner), Rage, Retribution cooldown"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var l = d.Ledger(o.Owner);
            int removed = o.Type.TypeId("BuffRemoved"), added = o.Type.TypeId("BuffAdded");
            RaigonData.Unbuff(ctx, o, o.Owner, removed, "consumed");
            l.WindCharges = Math.Max(0, l.WindCharges - 1);
            if (l.WindCharges > 0) { l.WindBuff = added; RaigonData.Buff(ctx, o, o.Owner, added, 0, "next charge"); } else l.WindBuff = 0;
            Vector2 p; ctx.TryPosition(o.Owner, out p);
            RaigonData.Spawn(ctx, o, o.Type.TypeId("CastProjectile"), p, ctx.AimOf(o.Owner) ?? new Vector2(1, 0), default(EntityId), "next tick");
            l.WindMeleeTarget = default(EntityId); l.WindMeleeMillis = ctx.NowMillis;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            SwordSlashScript.PrimaryHit(d, ctx, o, target);
            if (RaigonKit.Measured.WindMeleeHeals) RaigonData.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "wind melee");
            var l = d.Ledger(o.Owner); l.WindMeleeTarget = target.Id; l.WindMeleeMillis = ctx.NowMillis;
        }
    }

    /// <summary>Piercing projectile (Projectile component, PierceHits seeded with the melee target: synced Targets starts with it). Each new
    /// target k (count including the seed): Damage*(1-DamageReduction)^k, owner Healing*(1-HealingReduction)^k.</summary>
    public sealed class SlicingWindsProjectileScript : KitScript
    {
        readonly RaigonData d;
        public SlicingWindsProjectileScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SlicingWindsProjectile", "SlicingWindsSecondProjectile" }; } }
        public override string Mechanism { get { return "Piercing projectile (component); per target k: Damage 10*0.65^k, owner heal 14*0.65^k; Targets seeded with the melee target"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var l = d.Ledger(o.Owner); var hits = new List<EntityId>();
            if (l.WindMeleeTarget.Index != 0 && ctx.NowMillis - l.WindMeleeMillis < 150) hits.Add(l.WindMeleeTarget);
            o.Scratch["hits"] = hits;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var hits = o.Get<List<EntityId>>("hits", null); if (hits == null) o.Scratch["hits"] = hits = new List<EntityId>();
            if (hits.Contains(target.Id)) return;
            int k = hits.Count; hits.Add(target.Id);
            RaigonData.Damage(ctx, o, target.Id, o.Type.Single("Damage") * (float)Math.Pow(1 - o.Type.Single("DamageReduction"), k), "pierce " + k);
            RaigonData.Heal(ctx, o, o.Owner, o.Type.Single("Healing") * (float)Math.Pow(1 - o.Type.Single("HealingReduction"), k), "pierce " + k);
        }
    }

    /// <summary>Stance buffs: no own behaviour (PrimaryAttack swap is the Cast pipeline's ability override); charges are kit state.</summary>
    public sealed class SlicingWindsBuffScript : KitScript
    {
        public SlicingWindsBuffScript(RaigonData d) { }
        public override string[] Types { get { return new[] { "SlicingWindsBuff", "SlicingWindsBuffSecond" }; } }
        public override string Mechanism { get { return "stance buff; PrimaryAttack override (Cast); charges in RaigonLedger (MaxCharges 3); spawn/removal by the wind scripts"; } }
    }

    /// <summary>EX Slicing Winds activation (BaseObject) and the Duelist variant: grant Charges of the stance (BuffType).</summary>
    public sealed class SlicingWindsActivateScript : KitScript
    {
        readonly RaigonData d;
        public SlicingWindsActivateScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SlicingWindsActivate", "DuelistSlicingWindsActivate" }; } }
        public override string Mechanism { get { return "BaseObject; spawn: +Charges Slicing Winds charges (stance buff on 0 -> n)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { d.GrantWind(ctx, o, o.Type.Int("Charges", 1), o.Type.Name); }
    }

    // ---------------------------------------------------------------- Heavenly Strike
    /// <summary>TravelBuff motion (Movement). Landing (first tick with age >= Duration): enemies in the landing shape take Damage (+RoyalDescent bonus)
    /// with RoyalDescent's SlowType (SlowDuration) and HawkDive's Weaken (unverified); EnergyGain; OverflowingPower grants Slicing Winds charges.</summary>
    public sealed class HeavenlyStrikeScript : KitScript
    {
        readonly RaigonData d;
        public HeavenlyStrikeScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HeavenlyStrike", "HeavenlyStrikeExtended" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); landing at Duration: capsule Range x Radius+body ahead of the landing point; Damage 20 (+8 RoyalDescent), slow, EnergyGain 7, OverflowingPower charges"; } }
        internal static bool InShape(Vector2 land, Vector2 dir, float range, float radius, Vector2 c, float cr)
        {
            if (RaigonKit.Measured.HeavenlyShape == 1) return V2.Dist(land, c) <= range + cr;
            if (RaigonKit.Measured.HeavenlyShape == 2) return V2.Dist(land, c) <= range;
            return RetailGeometry.ThickLine(c, cr, land, land + V2.Norm(dir) * range, radius, false);
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (o.Get("landed", false)) return;
            float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            float age = (ctx.NowMillis - o.SpawnMillis + RaigonKit.Measured.HeavenlyLookAhead * ctx.FrameMillis) / 1000f;
            if (age < dur - 0.0005f) return;
            o.Scratch["landed"] = true;
            Vector2 land; if (!RaigonKit.Measured.HeavenlyLandAtOwner || !ctx.TryPosition(o.Owner, out land)) land = o.State.Vec("TargetPosition");
            var dir = o.State.Vec("Direction");
            bool royal = ctx.HasRite(o.Owner, d.RoyalDescentRite), hawk = ctx.HasRite(o.Owner, d.HawkDiveRite), over = ctx.HasRite(o.Owner, d.OverflowingRite);
            float dmg = o.Type.Single("Damage") + (royal ? d.RoyalBonus : 0);
            int hits = 0;
            foreach (var c in ctx.Characters)
            {
                if (!RaigonData.Enemy(c, o.Team)) continue;
                var p = RaigonData.Pos(ctx, c);
                if (!InShape(land, dir, o.Type.Single("Range"), o.Type.Single("Radius"), p, c.SpellCollisionRadius)) continue;
                RaigonData.Damage(ctx, o, c.Id, dmg, royal ? "RoyalDescent" : null);
                if (!d.IsChampion(c)) continue;
                hits++;
                if (RaigonKit.Measured.HeavenlyEnergyPerTarget || hits == 1) RaigonData.Energy(ctx, o, o.Type.Single("EnergyGain"));
                if (royal) RaigonData.Buff(ctx, o, c.Id, d.RoyalSlowType, d.RoyalSlowDuration, "RoyalDescent");
                if (hawk) RaigonData.Buff(ctx, o, c.Id, d.HawkBuff, d.HawkDuration, "HawkDive (unverified)", d.HawkFactor);
            }
            if (over && hits > 0) d.GrantWind(ctx, o, d.OverflowingCharges * (RaigonKit.Measured.OverflowingPerTarget ? hits : 1), "OverflowingPower");
            o.Scratch["hits"] = hits;
        }
    }

    // ---------------------------------------------------------------- Retribution
    /// <summary>Dash (Movement exception: stops on contact/terrain, removal at Duration); SpellType RetributionChannel follows (host chain). HeadlongRush
    /// BonusRange is a Rites range modifier. No script residue; registered so the table names it.</summary>
    public sealed class RetributionScript : KitScript
    {
        public RetributionScript(RaigonData d) { }
        public override string[] Types { get { return new[] { "Retribution" }; } }
        public override string Mechanism { get { return "Dash = Movement (HoldUntilDuration rule); SpellType RetributionChannel chained by the host; HeadlongRush range = Rites"; } }
    }

    /// <summary>Channel buff on the owner (Duration 0.12). At ImpactDelay: enemies in the cone (Radius 2.4, Angle 120, synced Direction) nearest first:
    /// hit k takes (Damage + Rage*BonusDamage)*(1-DamageReductionPerHit)^k, owner heals (Healing + Rage*BonusHealing)*(1-HealingReductionPerHit)^k,
    /// EnergyGain per hit, Knockback 39 (KnockbackRange/Duration) radial; BindingLight slow SlowDuration + Rage*SlowBonusDuration. Rage spent.</summary>
    public sealed class RetributionChannelScript : KitScript
    {
        readonly RaigonData d;
        public RetributionChannelScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RetributionChannel" }; } }
        public override string Mechanism { get { return "Channel; strike at ImpactDelay: cone 2.4/120 nearest first, (11+3*Rage)*0.65^k dmg, (7+2*Rage)*0.65^k heal, EnergyGain, push 0.5/0.15, BindingLight slow; Rage -> 0"; } }
        void Strike(IKitContext ctx, KitObject o)
        {
            o.Scratch["struck"] = true;
            var l = d.Ledger(o.Owner); int rage = l.Rage; o.Scratch["rage"] = rage;
            Vector2 origin; ctx.TryPosition(o.Owner, out origin);
            var dir = o.State.Vec("Direction"); if (V2.Len(dir) < 1e-3f) dir = ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            float radius = o.Type.Single("Radius"), angle = o.Type.Single("Angle");
            var hits = new List<KeyValuePair<float, CharacterView>>();
            foreach (var c in ctx.Characters)
            {
                if (!RaigonData.Enemy(c, o.Team)) continue;
                var p = RaigonData.Pos(ctx, c);
                if (!RetailGeometry.Cone(origin, radius, dir, angle, p, c.SpellCollisionRadius)) continue;
                hits.Add(new KeyValuePair<float, CharacterView>(V2.Dist(p, origin), c));
            }
            int k = 0; bool binding = ctx.HasRite(o.Owner, d.BindingLightRite);
            foreach (var kv in hits.OrderBy(x => x.Key))
            {
                var c = kv.Value; var p = RaigonData.Pos(ctx, c);
                float dmg = (o.Type.Single("Damage") + rage * o.Type.Single("BonusDamage")) * (float)Math.Pow(1 - o.Type.Single("DamageReductionPerHit"), k);
                float heal = (o.Type.Single("Healing") + rage * o.Type.Single("BonusHealing")) * (float)Math.Pow(1 - o.Type.Single("HealingReductionPerHit"), k);
                RaigonData.Damage(ctx, o, c.Id, dmg, "rage " + rage + " hit " + k);
                RaigonData.Heal(ctx, o, o.Owner, heal, "rage " + rage + " hit " + k);
                k++;
                if (!d.IsChampion(c)) continue;
                RaigonData.Energy(ctx, o, o.Type.Single("EnergyGain"));
                var push = RaigonKit.Measured.ChannelPushAlongDirection ? dir : p - origin; if (V2.Len(push) < 1e-3f) push = dir;
                RaigonData.Knock(ctx, o, c.Id, p, push, o.Type.TypeId("KnockbackType"), o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"));
                if (binding) RaigonData.Buff(ctx, o, c.Id, d.BindingSlowType, d.BindingBase + rage * d.BindingPerRage, "BindingLight");
            }
            if (k > 0 || RaigonKit.Measured.RageSpentOnStrike) l.Rage = 0;
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (RaigonKit.Measured.ChannelPostMove || o.Get("struck", false)) return;
            float age = (ctx.NowMillis - o.SpawnMillis + (RaigonKit.Measured.ChannelLookAhead ? ctx.FrameMillis : 0)) / 1000f;
            if (age >= o.Type.Single("ImpactDelay") - 0.0005f) Strike(ctx, o);
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (!RaigonKit.Measured.ChannelPostMove || o.Get("struck", false)) return;
            float age = (ctx.NowMillis - o.SpawnMillis + (RaigonKit.Measured.ChannelLookAhead ? ctx.FrameMillis : 0)) / 1000f;
            if (age >= o.Type.Single("ImpactDelay") - 0.0005f) Strike(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { if (RaigonKit.Measured.RageResetAtChannelEnd) d.Ledger(o.Owner).Rage = 0; }
    }

    // ---------------------------------------------------------------- Parry / counterattack / Riposte
    /// <summary>Trance buff (Duration 1.5, SlowFactor = Effects fold). Host calls OnHit(attacker) when the owner receives a direct enemy hit (melee
    /// TargetsHit or projectile contact). Bespoke: spawn CounterAttack (ParryCounterattack melee, aim = owner AimDirection; measured lockout
    /// ParryAnimationTime between counters); Riposte rite: RecastBuff + slot swap (unverified); Duelist: heal + DuelistSlicingWindsActivate up to
    /// MaxChargeGain per parry (unverified). End: Invigorate heals allies (owner included) within Radius + body.</summary>
    public sealed class ParryScript : KitScript
    {
        readonly RaigonData d;
        public ParryScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Parry" }; } }
        public override string Mechanism { get { return "Trance; on incoming direct hit: ParryCounterattack (aim; lockout ParryAnimationTime), Riposte recast / Duelist hooks; end: Invigorate ally heal 8 in 2.5"; } }
        public override void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit) { OnHit(ctx, o, attacker, hit.At); }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView attacker, Vector2 at)
        {
            if (o.Get("done", false)) return;
            var l = d.Ledger(o.Owner);
            float anim = o.Type.Single("ParryAnimationTime");
            if (RaigonKit.Measured.CounterLockout && ctx.NowMillis - l.LastCounterMillis < anim * 1000f - 0.5f) return;
            l.LastCounterMillis = ctx.NowMillis;
            Vector2 p; ctx.TryPosition(o.Owner, out p);
            RaigonData.Spawn(ctx, o, o.Type.TypeId("CounterAttack"), p, ctx.AimOf(o.Owner) ?? new Vector2(1, 0), attacker.Id);
            if (ctx.HasRite(o.Owner, d.RiposteRite) && !o.Get("riposte", false))
            {
                o.Scratch["riposte"] = true;
                float remaining = Math.Max(0, o.State.Float("Duration", o.Type.Single("Duration")) - o.AgeSeconds(ctx.NowMillis)) + d.RiposteMinRecast;
                RaigonData.Buff(ctx, o, o.Owner, d.RiposteRecastBuff, remaining, "Riposte (unverified)");
                ctx.Emit(new KitEffect { Kind = KitEffectKind.SwapAbility, Target = o.Owner, TypeId = d.RiposteRecastAbility, Amount = d.RiposteSlot, Duration = remaining, Cause = o.Id, Note = "Riposte (unverified)" });
            }
            if (ctx.HasRite(o.Owner, d.DuelistRite))
            {
                RaigonData.Heal(ctx, o, o.Owner, d.DuelistHealing, "Duelist (unverified)");
                int gained = o.Get("duelist", 0);
                if (gained < d.DuelistMaxCharge) { o.Scratch["duelist"] = gained + 1; RaigonData.Spawn(ctx, o, d.DuelistActivate, p, default(Vector2), o.Owner, "Duelist (unverified)"); }
            }
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!ctx.HasRite(o.Owner, d.InvigorateRite)) return;
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            foreach (var c in ctx.Characters)
            {
                if (!RaigonData.Ally(c, o.Team) || !d.IsChampion(c)) continue;
                if (V2.Dist(RaigonData.Pos(ctx, c), at) > d.InvigorateRadius + c.SpellCollisionRadius) continue;
                RaigonData.Heal(ctx, o, c.Id, d.InvigorateHealing, "Invigorate");
            }
        }
    }

    /// <summary>Melee (Strikes; Direction = owner AimDirection exception). Hit: Damage and DebuffType (Stun) for DebuffDuration.</summary>
    public sealed class ParryCounterattackScript : KitScript
    {
        readonly RaigonData d;
        public ParryCounterattackScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ParryCounterattack" }; } }
        public override string Mechanism { get { return "Melee component (AimDirection rule); hit: Damage 14 + Stun 0.5"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            RaigonData.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            RaigonData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (d.IsChampion(target)) RaigonData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"));
        }
    }

    /// <summary>Riposte spin (RiposteUpgrade recast; no v410 evidence): Ticks TickCount 2 over Duration (TickOnImpact as data): enemies within Radius + body
    /// take Damage/TickCount and DebuffType for DebuffDuration.</summary>
    public sealed class RiposteScript : KitScript
    {
        readonly RaigonData d;
        public RiposteScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Riposte" }; } }
        public override string Mechanism { get { return "Ticks spin: Damage/TickCount + Stun to enemies within Radius (unverified)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount", 2);
            int fire = Ticks.Due(o, ctx, o.State.Float("Duration", o.Type.Single("Duration")), n, o.Type.Bool("TickOnImpact"));
            if (fire == 0) return;
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            foreach (var c in ctx.Characters)
                if (RaigonData.Enemy(c, o.Team) && V2.Dist(c.Position, at) <= o.Type.Single("Radius") + c.SpellCollisionRadius)
                {
                    RaigonData.Damage(ctx, o, c.Id, fire * o.Type.Single("Damage") / Math.Max(1, n), "unverified");
                    RaigonData.Buff(ctx, o, c.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), "unverified");
                }
        }
    }

    // ---------------------------------------------------------------- Seismic Shock / Tectonic Shock (EX) and Perilous Height
    /// <summary>Projectile component flight. Hit: Damage + EnergyGain; the knock-up debuff BuffType (PerilousHeight: BuffType / BuffTypeEX of the rite)
    /// for StunDuration and Knockback 39 with the debuff's KnockbackRange / KnockbackDuration along the flight Direction; SeismicRetribution: Rage
    /// +WeaponCharges and Retribution cooldown -CooldownReduction; SoaringSpeed haste on the owner (both unverified).</summary>
    public sealed class SeismicShockScript : KitScript
    {
        readonly RaigonData d;
        public SeismicShockScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SeismicShock", "TectonicShock" }; } }
        public override string Mechanism { get { return "Projectile component; hit: Damage+EnergyGain, knock-up debuff (PerilousHeight variant) StunDuration + Knockback 2/1.6 along Direction"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            RaigonData.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (!d.IsChampion(target)) return;
            RaigonData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            bool ex = o.Type.Name == "TectonicShock";
            int debuff = o.Type.TypeId("BuffType");
            if (ctx.HasRite(o.Owner, d.PerilousHeightRite)) debuff = ex ? d.PerilousBuffEX : d.PerilousBuff;
            RaigonData.Buff(ctx, o, target.Id, debuff, o.Type.Single("StunDuration"));
            RetailType dt; if (d.Cat.TryGet(debuff, out dt))
            {
                var dir = o.State.Vec("Direction");
                RaigonData.Knock(ctx, o, target.Id, RaigonData.Pos(ctx, target), dir, dt.TypeId("KnockbackType"), dt.Single("KnockbackRange"), dt.Single("KnockbackDuration"));
            }
            if (ctx.HasRite(o.Owner, d.SeismicRetributionRite)) { d.AddRage(o.Owner, d.SeismicRageGain); RaigonData.CooldownCut(ctx, o.Owner, d.RetributionAbility, d.SeismicCooldown, "SeismicRetribution (unverified)"); }
            if (ctx.HasRite(o.Owner, d.SoaringSpeedRite)) RaigonData.Buff(ctx, o, o.Owner, d.SoaringHasteType, d.SoaringHasteDuration, "SoaringSpeed (unverified)", d.SoaringHasteFactor);
        }
    }

    /// <summary>Knock-up debuffs (FlyDuration = Duration; height curve is presentation; ControlFactor/BuffResistance = Effects). Bespoke: the PerilousHeight
    /// variants spawn the rite's AreaSpell (PerilousHeightArea) at the target when they expire (Duration).</summary>
    public sealed class ShockDebuffScript : KitScript
    {
        readonly RaigonData d;
        public ShockDebuffScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SeismicShockDebuff", "SeismicShockDebuffPerilousHeight", "TectonicShockDebuff", "TectonicShockDebuffPerilousHeight" }; } }
        public override string Mechanism { get { return "knock-up debuff (Effects); PerilousHeight variants: expiry spawns PerilousHeightArea at the target"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (o.Type.Id != d.PerilousBuff && o.Type.Id != d.PerilousBuffEX) return;
            if (reason != "Duration" && reason != "Expired") return;
            Vector2 at; if (!ctx.TryPosition(o.Target, out at)) return;
            RaigonData.Spawn(ctx, o, d.PerilousArea, at, default(Vector2), o.Target, "PerilousHeight");
        }
    }

    /// <summary>PerilousHeightArea (BaseObject, removed 3 ticks after spawn, spawned when a PerilousHeight knock-up debuff expires): the landed target (the
    /// enemy whose PerilousHeight debuff ends now, still IsUnHitable) takes TargetDamage, every other enemy within Radius + body AreaDamage (measured
    /// 26 = 10 + 16, 42 = 10 + 2*16); FadingSnare (FadingSnareDuration) on the other champions only.</summary>
    public sealed class PerilousHeightAreaScript : KitScript
    {
        readonly RaigonData d;
        public PerilousHeightAreaScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PerilousHeightArea" }; } }
        public override string Mechanism { get { return "BaseObject; spawn: landed target TargetDamage 10, other enemies in Radius 2 AreaDamage 16, FadingSnare 1.2"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var at = o.State.Vec("Position"); float r = o.Type.Single("Radius");
            // the landed target is still IsUnHitable (airborne) on this tick: found by its expiring PerilousHeight debuff, not by the hit filter
            var landed = ctx.Characters.Where(c => c.Team != o.Team && !c.IsDead && ctx.BuffsOn(c.Id).Any(b => (b.TypeId == d.PerilousBuff || b.TypeId == d.PerilousBuffEX)
                && Math.Abs(b.CreateMillis + b.Duration * 1000f - ctx.NowMillis) < 80)).OrderBy(c => V2.Dist(RaigonData.Pos(ctx, c), at)).ToList();
            var target = landed.Count > 0 ? landed[0] : default(CharacterView);
            if (target.Id.Index != 0)
            {
                RaigonData.Damage(ctx, o, target.Id, o.Type.Single("TargetDamage"), "landed target");   // no FadingSnare on the landed target (measured 0/18)
            }
            foreach (var c in ctx.Characters)
            {
                if (c.Id == target.Id || !RaigonData.Enemy(c, o.Team) || V2.Dist(RaigonData.Pos(ctx, c), at) > r + c.SpellCollisionRadius) continue;
                RaigonData.Damage(ctx, o, c.Id, o.Type.Single("AreaDamage") + (RaigonKit.Measured.PerilousSplitDamage ? 0 : o.Type.Single("TargetDamage")), "area");
                if (d.IsChampion(c)) RaigonData.Buff(ctx, o, c.Id, o.Type.TypeId("FadingSnare"), o.Type.Single("FadingSnareDuration"));
            }
        }
    }

    // ---------------------------------------------------------------- Dragon Palm (EX)
    /// <summary>Dash (Movement exception: ForcedStop on hit). Contact (host Displacement.FindContact): Damage, KnockbackType (DragonPalmKnockbackWall)
    /// KnockbackRange/Duration along the dash direction, FadingSnareBuffType for FadingSnareBuffDuration. Once per dash.</summary>
    public sealed class DragonPalmScript : KitScript
    {
        readonly RaigonData d;
        public DragonPalmScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DragonPalm", "DragonPalmRecast" }; } }
        public override string Mechanism { get { return "Dash (Movement); contact: Damage 10, DragonPalmKnockbackWall 5/0.3 along the dash, FadingSnare 1"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || o.Get("hit", false)) return;
            o.Scratch["hit"] = true;
            RaigonData.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            if (!d.IsChampion(target)) return;
            RaigonData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            Vector2 op; ctx.TryPosition(o.Owner, out op);
            var dir = RaigonKit.Measured.PalmPushFromOwner ? RaigonData.Pos(ctx, target) - op : o.State.Vec("Direction");
            if (V2.Len(dir) < 1e-3f) dir = o.State.Vec("Direction");
            RaigonData.Knock(ctx, o, target.Id, RaigonData.Pos(ctx, target), dir, o.Type.TypeId("KnockbackType"), o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"));
            RaigonData.Buff(ctx, o, target.Id, o.Type.TypeId("FadingSnareBuffType"), o.Type.Single("FadingSnareBuffDuration"));
        }
    }

    /// <summary>KnockbackWall carrier (motion = Movement knockback). Bespoke: removed by a wall collision (payload -659385717) -> Damage to its target.
    /// ForceCurve / MinForceToAllowCast / InterruptType are Movement/Effects data.</summary>
    public sealed class DragonPalmWallScript : KitScript
    {
        readonly RaigonData d;
        public DragonPalmWallScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "DragonPalmKnockbackWall" }; } }
        public override string Mechanism { get { return "Knockback (Movement); wall collision removal: Damage 10 to the target"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        { if (reason == "WallHit") RaigonData.Damage(ctx, o, o.Target, o.Type.Single("Damage"), "wall"); }
    }

    // ---------------------------------------------------------------- Aerial Strike (rite ability, no v410 evidence)
    /// <summary>TravelBuff to the nearest enemy within TargetingRadius carrying one of TargetingBuff..4 (the knock-up debuffs); landing: Damage, AerialSlashDebuff
    /// (remaining debuff + DebuffBonusDuration) and Knockback KnockbackRange/Duration away from the owner. Unverified.</summary>
    public sealed class AerialStrikeScript : KitScript
    {
        readonly RaigonData d;
        public AerialStrikeScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AerialStrike", "AerialStrikeDebuff" }; } }
        public override string Mechanism { get { return "TravelBuff to a knocked-up enemy; landing Damage 6 + AerialSlashDebuff + knockback (unverified)"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (o.Type.Name != "AerialStrike") return;
            Vector2 at; if (!ctx.TryPosition(o.Owner, out at)) return;
            var targeting = new HashSet<int> { o.Type.TypeId("TargetingBuff"), o.Type.TypeId("TargetingBuff2"), o.Type.TypeId("TargetingBuff3"), o.Type.TypeId("TargetingBuff4") };
            foreach (var c in ctx.Characters.Where(c => RaigonData.Enemy(c, o.Team)).OrderBy(c => V2.Dist(c.Position, at)))
            {
                var b = ctx.BuffsOn(c.Id).FirstOrDefault(x => targeting.Contains(x.TypeId));
                if (b.TypeId == 0) continue;
                RaigonData.Damage(ctx, o, c.Id, o.Type.Single("Damage"), "unverified");
                float left = Math.Max(0, b.Duration - (ctx.NowMillis - b.CreateMillis) / 1000f);
                RaigonData.Buff(ctx, o, c.Id, o.Type.TypeId("AerialSlashDebuff"), left + o.Type.Single("DebuffBonusDuration"), "unverified");
                RaigonData.Knock(ctx, o, c.Id, c.Position, c.Position - at, o.Type.TypeId("KnockbackType"), o.Type.Single("KnockbackRange"), o.Type.Single("KnockbackDuration"));
                break;
            }
        }
    }

    // ---------------------------------------------------------------- Wrath of the Tiger (ultimate)
    /// <summary>Dash (Movement); contact: Damage to the target and SpellObject (WrathOfTheTigerAreaSlash) spawned at the owner.</summary>
    public sealed class WrathDashScript : KitScript
    {
        readonly RaigonData d;
        public WrathDashScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WrathOfTheTigerDash" }; } }
        public override string Mechanism { get { return "Dash (Movement); contact: Damage 20, spawns WrathOfTheTigerAreaSlash"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team || o.Get("hit", false)) return;
            o.Scratch["hit"] = true;
            RaigonData.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
            d.Ledger(o.Owner).WrathTarget = target.Id;
            Vector2 p; ctx.TryPosition(o.Owner, out p);
            RaigonData.Spawn(ctx, o, o.Type.TypeId("SpellObject"), p, o.State.Vec("Direction"), target.Id);
        }
    }

    /// <summary>Area buff on the owner (Duration 3, Ticks TickCount 15, TickOnImpact False; RecastBuff/RecastAbility = Cast). Each tick: the enemy within
    /// Radius of Position hit least recently gets DebuffType (WrathOfTheTigerTargetDebuff: the dash pass). EndSpell (DashAimChannel) = host chain.</summary>
    public sealed class WrathAreaSlashScript : KitScript
    {
        readonly RaigonData d;
        public WrathAreaSlashScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WrathOfTheTigerAreaSlash" }; } }
        public override string Mechanism { get { return "Ticks (k+1)*3/15: next enemy within Radius 5 gets WrathOfTheTigerTargetDebuff (alternating, least recent first)"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount", 15);
            int fire = Ticks.Due(o, ctx, o.State.Float("Duration", o.Type.Single("Duration")), n, o.Type.Bool("TickOnImpact"));
            if (fire == 0) return;
            var center = o.State.Vec("Position"); float r = o.Type.Single("Radius");
            var last = o.Get<Dictionary<EntityId, int>>("last", null);
            if (last == null) { o.Scratch["last"] = last = new Dictionary<EntityId, int>(); var first = d.Ledger(o.Owner).WrathTarget; if (first.Index != 0) last[first] = o.SpawnMillis; }   // the dash target counts as just hit (measured: passes alternate starting with the other enemy)
            var cand = ctx.Characters.Where(c => RaigonData.Enemy(c, o.Team) && V2.Dist(c.Position, center) <= r + c.SpellCollisionRadius).ToList();
            if (cand.Count == 0) return;
            int lk; var pick = cand.OrderBy(c => last.TryGetValue(c.Id, out lk) ? lk : -1).ThenBy(c => V2.Dist(c.Position, center)).First();
            last[pick.Id] = ctx.NowMillis;
            RaigonData.Buff(ctx, o, pick.Id, o.Type.TypeId("DebuffType"), 0, "slash pass");
        }
    }

    /// <summary>Per-pass debuff (Duration 0.1; StartPosition/EndPosition are presentation): Damage when it expires (measured: spawn+3 ticks).</summary>
    public sealed class WrathTargetDebuffScript : KitScript
    {
        readonly RaigonData d;
        public WrathTargetDebuffScript(RaigonData d) { this.d = d; }
        public override string[] Types { get { return new[] { "WrathOfTheTigerTargetDebuff" }; } }
        public override string Mechanism { get { return "debuff; expiry (Duration 0.1): Damage 6 to the target"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { if (reason == "Duration" || reason == "Expired") RaigonData.Damage(ctx, o, o.Target, o.Type.Single("Damage"), "pass"); }
    }

    /// <summary>Wrath of the Tiger follow-ups with no script residue: aim channel (Channeling; EndSpell = host chain), dash out (Dash = Movement),
    /// recast object (DestroyObjectType removes the AreaSlash: generic removal).</summary>
    public sealed class WrathGenericScript : KitScript
    {
        public WrathGenericScript(RaigonData d) { }
        public override string[] Types { get { return new[] { "WrathOfTheTigerDashAimChannel", "WrathOfTheTigerDashOut", "WrathOfTheTigerRecast" }; } }
        public override string Mechanism { get { return "channel / dash / recast chain (Cast + Movement); no script residue"; } }
    }
}
