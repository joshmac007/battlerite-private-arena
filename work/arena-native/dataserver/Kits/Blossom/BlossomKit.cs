// Blossom kit scripts on the data-driven host. NOTE: Blossom's retail folder is Characters\Druid (champion type Druid, 543520739).
// Only the bespoke residue lives here: flights (Projectile component incl. pierce), Thwack/ForceOfNature knockback targets
// (KnockbackRules), throws (Strikes Throw: MrStumpyThrow / ForestSanctuaryThrow create their object), dash motion (Movement Dash),
// buff timing and stat folds come from the family components. Every number is a retail constant read from Gameplay.go.bin by name;
// measured rules are marked "measured" with the gate that settles them (outputs/Data host - Blossom kit gate.json, v409 replays:
// Blossom has no v410 recording; v409 gameplay data is identical, see Data host - v409 round trip.json).
//
// Install: BlossomKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Blossom
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Druid.</summary>
    public sealed class BlossomData
    {
        public const string Folder = @"Characters\Druid";
        public readonly RetailCatalog Cat;
        public readonly RetailType BoomBloom, LesserBoomBloom, NourishBuff, InstinctStealth, ForceOfNatureProjectile, Weaken;
        public readonly int WeakeningPitchRite, NaturesCycleRite, KindheartedRite, FlutteringGraceRite, FarewellGiftRite, HopAndSkipRite,
            NaturesPresenceRite, CautiousRite, RefreshingSeedRite, SharingRite, GrowingPowerRite, PollenRite, PuffRite, CrescendoRite,
            BloomBurstRite, HealthfulBarkRite;
        public readonly float WeakeningPitchFactor, KindheartedHeal, KindheartedHoT, PollenDuration, CrescendoDamage, RefreshingSeedDuration,
            RefreshingSeedHaste, NaturesPresenceDuration, NaturesPresenceRadius, HealthfulBarkBonusHealing, NaturesPresenceEmpower;
        public readonly int WeakeningPitchType, CautiousBuff, RefreshingSeedBuff, NaturesPresenceBuff;
        public readonly int ToxicBoltDebuff, WeakeningToxicRite; public readonly float WeakeningToxicReduction;
        public readonly int SandsOfTimeBuff, DehydrationRite; public readonly float DehydrationReduction; public readonly HashSet<int> SharingTypes = new HashSet<int>();

        public BlossomData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            BoomBloom = T("BoomBloom"); LesserBoomBloom = T("LesserBoomBloom"); NourishBuff = T("NourishBuff"); InstinctStealth = T("InstinctStealth");
            ForceOfNatureProjectile = T("ForceOfNatureProjectile"); Weaken = cat.Get(ForceOfNatureProjectile.TypeId("DebuffType"));
            var wp = T("WeakeningPitchUpgrade"); WeakeningPitchRite = wp.Id; WeakeningPitchFactor = wp.Single("WeakeningPitchWeakenFactor"); WeakeningPitchType = wp.TypeId("WeakeningPitchWeakenType");
            NaturesCycleRite = T("NaturesCycleUpgrade").Id;
            var kh = T("KindheartedUpgrade"); KindheartedRite = kh.Id; KindheartedHeal = kh.Single("KindheartedBonusHealing"); KindheartedHoT = kh.Single("KindheartedBonusHealOverTime");
            FlutteringGraceRite = T("FlutteringGraceUpgrade").Id; FarewellGiftRite = T("FarewellGiftUpgrade").Id; HopAndSkipRite = T("HopAndSkipUpgrade").Id;
            var np = T("NaturesPresenceNewUpgrade"); NaturesPresenceRite = np.Id; NaturesPresenceBuff = np.TypeId("BuffType"); NaturesPresenceDuration = np.Single("BuffDuration"); NaturesPresenceRadius = np.Single("Radius"); NaturesPresenceEmpower = np.Single("EmpowerFactor");
            var ca = T("CautiousUpgrade"); CautiousRite = ca.Id; CautiousBuff = ca.TypeId("CautiousBuff");
            var rs = T("RefreshingSeedUpgrade"); RefreshingSeedRite = rs.Id; RefreshingSeedBuff = rs.TypeId("BuffType"); RefreshingSeedDuration = rs.Single("Duration"); RefreshingSeedHaste = rs.Single("HasteFactor");
            SharingRite = T("SharingUpgrade").Id; GrowingPowerRite = T("GrowingPowerUpgrade").Id;
            var po = T("PollenUpgrade"); PollenRite = po.Id; PollenDuration = po.Single("Duration");
            PuffRite = T("PuffUpgrade").Id;
            var cr = T("CrescendoUpgrade"); CrescendoRite = cr.Id; CrescendoDamage = cr.Single("CrescendoBonusDamage");
            BloomBurstRite = T("BloomBurstUpgrade").Id;
            var tb = cat.Find("ToxicBoltDebuff"); ToxicBoltDebuff = tb != null ? tb.Id : 0;
            var wt = cat.Find("WeakeningToxicUpgrade"); WeakeningToxicRite = wt != null ? wt.Id : 0; WeakeningToxicReduction = wt != null ? wt.Single("WeakeningToxicHealingModifier") : 0;
            var sot = cat.Find("SandsOfTimeBuff"); SandsOfTimeBuff = sot != null ? sot.Id : 0;
            var dh = cat.Find("DehydrationNewUpgrade"); DehydrationRite = dh != null ? dh.Id : 0; DehydrationReduction = dh != null ? dh.Single("IncomingHealingReduction") : 0;
            var sh = T("SharingUpgrade"); foreach (var n in new[] { "SharingType", "SharingType2", "SharingType3", "SharingType4" }) { int id = sh.TypeId(n); if (id != 0) SharingTypes.Add(id); }
            var hb = T("HealthfulBarkUpgrade"); HealthfulBarkRite = hb.Id; HealthfulBarkBonusHealing = hb.Single("BonusHealing");
        }

        /// <summary>Champion or ArenaDummy (EnergyGain / debuffs apply to characters, not to Living objects such as an enemy MrStumpy).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy")); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }
        public static Vector2 PoseOf(IKitContext ctx, CharacterView c) { Vector2 p; return ctx.TryPosition(c.Id, out p) ? p : c.Position; }

        /// <summary>Measured: the owner's live Empower buff (NaturesPresence HealthfulBarkBuff) raises its outgoing damage (and heals, see Measured)
        /// by NaturesPresence EmpowerFactor (Thwack 13 = 10 x 1.3).</summary>
        public float Empowered(IKitContext ctx, EntityId owner, float amount)
        {
            return amount * (1 + EmpowerOn(ctx, owner));
        }
        /// <summary>Empower factor held by <paramref name="holder"/> (0 when none): NaturesPresence EmpowerFactor per live HealthfulBarkBuff.</summary>
        public float EmpowerOn(IKitContext ctx, EntityId holder)
        {
            if (holder.IsNone) return 0;
            foreach (var b in ctx.BuffsOn(holder)) if (b.TypeId == NaturesPresenceBuff) return NaturesPresenceEmpower;
            return 0;
        }
        /// <summary>Receiver-side healing reduction (measured, additive with Empower: 12 x (1 + 0.3 - 0.25) = 12.6): Oldur's SandsOfTimeBuff when its owner has
        /// Dehydration (IncomingHealingReduction 0.25). Belongs in an Effects healing fold (change request).</summary>
        public float ReceivedReduction(IKitContext ctx, EntityId target)
        {
            if (!BlossomKit.Measured.DehydrationReduces || SandsOfTimeBuff == 0) return 0;
            float r = 0;
            foreach (var b in ctx.BuffsOn(target))
            {
                if (b.TypeId == SandsOfTimeBuff && ctx.HasRite(b.Owner, DehydrationRite)) r += DehydrationReduction;
                else if (b.TypeId == ToxicBoltDebuff && ctx.HasRite(b.Owner, WeakeningToxicRite)) r += WeakeningToxicReduction;
            }
            return r;
        }
        public bool IsDummy(CharacterView c) { RetailType t; return Cat.TryGet(c.TypeId, out t) && t.Name == "ArenaDummy"; }
        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null, bool character = true)
        {
            // host (ApplyOwnModifiers off): HitModifiers applies the owner's Empower
            if (BlossomKit.ApplyOwnModifiers && (character || !BlossomKit.Measured.EmpowerCharactersOnly)) amount = Empowered(ctx, o.Owner, amount);
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        /// <summary>Heal raised by the owner's Empower (and the healing object's own Empower, <paramref name="healer"/>: an empowered MrStumpy).
        /// Payload EmpowerBonus = the added amount (measured: the Support stat credits it once more to the Empower's provider).</summary>
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null, EntityId healer = default(EntityId))
        {
            if (amount <= 0) return;
            float f = BlossomKit.Measured.EmpowerHeals ? EmpowerOn(ctx, o.Owner) + EmpowerOn(ctx, healer) : 0;
            float red = ReceivedReduction(ctx, target);
            // host (ApplyOwnModifiers off): HitModifiers applies the owner's Empower; the healer object's Empower and the rite-keyed reductions stay here
            float applied = BlossomKit.ApplyOwnModifiers || !BlossomKit.Measured.EmpowerHeals ? f : EmpowerOn(ctx, healer);
            var e = new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = Math.Max(0, amount * (1 + applied - red)), Cause = o.Id, AbilityType = o.AbilityType, Note = note };
            RetailType rt; int tt = ctx.TypeIdOf(target);
            if (f > 0 && (!BlossomKit.Measured.CreditChampionsOnly || (Cat.TryGet(tt, out rt) && rt.Is("Character")))) e = e.With("EmpowerBonus", amount * f);
            ctx.Emit(e);
        }
        public static void Energy(IKitContext ctx, KitObject o, float amount, string note = null)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Cause = o.Id, Note = note });
        }
        public static void Buff(IKitContext ctx, KitObject o, EntityId target, int type, float duration = 0, float amount = 0, string note = null)
        {
            if (type != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = type, Duration = duration, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public static void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir, float range = -1)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Norm(dir); float r = range >= 0 ? range : s.Range;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = s.Duration,
                Position = target.Position + d * r, Direction = d, Amount = r, Cause = o.Id, AbilityType = o.AbilityType });
        }
        /// <summary>Position of a projectile-family object: the host's Projectile component (KitObject.Component) or the synced state.</summary>
        public static Vector2 ProjectilePos(KitObject o)
        {
            var p = o.Component as Projectile; if (p != null) return p.Position;
            return o.State.Vec("Position");
        }
    }

    public static class BlossomKit
    {
        public static BlossomData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Off (default): the host applies the shared damage/heal modifier rule (Effects HitModifiers.Factor) to this kit's effects, so the kit
        /// leaves out the multipliers that rule covers. The kit gate runs scripts without the host and turns this on to keep its own multipliers.</summary>
        public static bool ApplyOwnModifiers = false;

        /// <summary>Measured switches (settled by BlossomGate on the v409 replays; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>NourishBuff / MrStumpy Healing is the total over TickCount ticks (else per tick).</summary>
            public static bool HoTHealingIsTotal = true;
            /// <summary>Nourish EnergyGain once per landing that heals an ally (else once per ally healed).</summary>
            public static bool NourishEnergyOncePerLanding = true; // superseded by NourishEnergyScales
            /// <summary>Nourish lands on the first tick with age >= |Target-Start|/Speed (else on the host's removal).</summary>
            public static bool NourishLandsOnLifeTime = false;
            /// <summary>BoomBloom detonation tests enemies on the removal tick's post-move poses (else pre-move).</summary>
            public static bool BloomPostMove = true;
            /// <summary>ThwackHeavy (AppliesDebuff) only applies the Slow; Thwack never does.</summary>
            public static bool OnlyHeavySlows = true;
            /// <summary>EnergyGain only for hits on characters (champions / dummies), not Living objects.</summary>
            public static bool EnergyOnCharactersOnly = true;
            /// <summary>The Empower factor also raises heals.</summary>
            public static bool EmpowerHeals = true;
            /// <summary>Heals (Nourish, MrStumpy) also land on allied Living objects (MrStumpy, ForestSanctuary).</summary>
            public static bool HealsLivingObjects = true;
            /// <summary>No knockback on ArenaDummy (it has no movement).</summary>
            public static bool NoDummyKnockback = false;
            /// <summary>Light Thwack (AppliesDebuff False) never knocks back (its KnockbackRange 0.5 is unused; ThwackHeavy does).</summary>
            public static bool LightThwackKnockback = false;
            /// <summary>Nourish heals only the nearest ally (champion or allied Living object) within Radius.</summary>
            public static bool NourishSingleTarget = true;
            /// <summary>Nourish energy = floor(EnergyGain x effective heal / HealAmount), champions only.</summary>
            public static bool NourishEnergyScales = true;
            /// <summary>Empower raises damage only on characters.</summary>
            public static bool EmpowerCharactersOnly = true;
            /// <summary>Support stat = effective heal + the Empower bonus part of it once more (credited to the Empower provider).</summary>
            public static bool SupportCreditsEmpowerBonus = true;
            /// <summary>The Empower Support credit only counts heals on champions (an empowered heal on a MrStumpy adds no credit).</summary>
            public static bool CreditChampionsOnly = true;
            /// <summary>NaturesPresence also empowers allied Living objects (MrStumpy) in Radius.</summary>
            public static bool PresenceOnLivingObjects = true;
            /// <summary>Dehydration (enemy Oldur rite) reduces heals received by a SandsOfTimeBuff holder.</summary>
            public static bool DehydrationReduces = true;
            /// <summary>Sharing rite: a Nourish heal on a MrStumpy / ForestSanctuary also heals allied champions within that object's Radius (HealAmount, no buff).</summary>
            public static bool SharingNourish = true;
            /// <summary>HealthfulBark BonusHealing is added to MrStumpy ticks (measured false: ticks stay 6).</summary>
            public static bool HealthfulBarkTickBonus = false;
            /// <summary>Kindhearted BonusHealing only on Nourish heals of allies other than Blossom (self heal stays 12; HoT bonus applies to all).</summary>
            public static bool KindheartedOthersOnly = true;
            /// <summary>Nourish energy rounding of EnergyGain x healed / HealAmount: 0 floor, 1 round half up, 2 ceil.</summary>
            public static float NourishEnergyRounding = 0;
            /// <summary>BoomBloom spawns at the hit target's position (else at the projectile position).</summary>
            public static bool BloomAtTarget = true;
            /// <summary>Dance of the Dryads knockback distance scales with the projectile's travel (else KnockbackMaxRange).</summary>
            public static bool DryadsKnockbackByTravel = true;
            /// <summary>Heavy Thwack / BoomBloomProjectile knockbacks also land on Living objects (RiteOfMap objects).</summary>
            public static bool KnockbackOnObjects = true;
            /// <summary>RefreshingSeed: MrStumpy's spawn gives BuffType (Haste) for Duration to allies within Radius, the tree itself included.</summary>
            public static bool RefreshingSeedOnSpawn = false;   // measured: 0/102 hastes on the spawn tick; trigger open
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new BlossomData(cat);
            Scripts.AddRange(new KitScript[] {
                new ThwackScript(Data), new BoomBloomProjectileScript(Data), new BoomBloomScript(Data), new NourishScript(Data), new NourishBuffScript(Data),
                new MrStumpyScript(Data), new ForceOfNatureProjectileScript(Data), new InstinctScript(Data), new CreateObjectThrowScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Thwack! (Thwack, ThwackHeavy = charged Thwack via NatureEnergy)
    /// <summary>Projectile flight. Hit (enemy): Damage + EnergyGain, knockback KnockbackRange/KnockbackDuration along the travel Direction
    /// (KnockbackRules); ThwackHeavy (AppliesDebuff): DebuffType Slow (DebuffFactor, DebuffDuration); WeakeningPitch rite: Weaken
    /// (WeakeningPitchWeakenFactor) on the heavy hit.</summary>
    public sealed class ThwackScript : KitScript
    {
        readonly BlossomData d;
        public ThwackScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Thwack", "ThwackHeavy" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage+EnergyGain, knockback along Direction; heavy: Slow DebuffFactor/DebuffDuration; WeakeningPitch Weaken"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ch = d.IsCharacter(target);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"), null, ch);
            if (ch || !BlossomKit.Measured.EnergyOnCharactersOnly) BlossomData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            bool heavy = o.Type.Bool("AppliesDebuff");
            // measured: knockbacks also land on dummies and allied-to-nobody Living objects (RiteOfMap objects)
            if ((heavy || BlossomKit.Measured.LightThwackKnockback) && (ch || BlossomKit.Measured.KnockbackOnObjects) && !(BlossomKit.Measured.NoDummyKnockback && d.IsDummy(target))) BlossomData.Knockback(ctx, o, target, KnockbackRules.For(o.Type), o.State.Vec("Direction"));
            if (!ch) return;
            if (heavy || !BlossomKit.Measured.OnlyHeavySlows)
                BlossomData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), o.Type.Single("DebuffFactor"), "Slow");
            if (heavy && ctx.HasRite(o.Owner, d.WeakeningPitchRite))
                BlossomData.Buff(ctx, o, target.Id, d.WeakeningPitchType, o.Type.Single("DebuffDuration"), d.WeakeningPitchFactor, "WeakeningPitch");
        }
    }

    // ---------------------------------------------------------------- Boom Bloom
    /// <summary>Projectile flight. Hit (enemy): Damage + EnergyGain + knockback (data). The flight's end (hit, range end, wall) spawns
    /// ObjectType (BoomBloom) at the projectile's position.</summary>
    public sealed class BoomBloomProjectileScript : KitScript
    {
        readonly BlossomData d;
        public BoomBloomProjectileScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BoomBloomProjectile" }; } }
        public override string Mechanism { get { return "Projectile flight; hit Damage+EnergyGain+knockback; flight end spawns BoomBloom at the projectile position"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            bool ch = d.IsCharacter(target);
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage"), null, ch);
            if (ch || !BlossomKit.Measured.EnergyOnCharactersOnly) BlossomData.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if ((ch || BlossomKit.Measured.KnockbackOnObjects) && !(BlossomKit.Measured.NoDummyKnockback && d.IsDummy(target))) BlossomData.Knockback(ctx, o, target, KnockbackRules.For(o.Type), o.State.Vec("Direction"));
            o.Scratch["hitPos"] = target.Position;
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != KitRemoveReason.Hit && reason != KitRemoveReason.RangeEnd && reason != KitRemoveReason.Wall) return;
            int bloom = o.Type.TypeId("ObjectType");
            if (bloom != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = bloom, Position = BlossomKit.Measured.BloomAtTarget && o.Scratch.ContainsKey("hitPos") ? o.Get("hitPos", default(Vector2)) : BlossomData.ProjectilePos(o), Direction = o.State.Vec("Direction"), Cause = o.Id, AbilityType = o.AbilityType, Note = reason });
        }
    }

    /// <summary>BoomBloom / LesserBoomBloom (FarewellGift): an inert object for Duration; on its removal enemies within Radius (+ their
    /// SpellCollisionRadius) of Position get DebuffType (Stun) for DebuffDuration (+Pollen Duration when UseUpgrades).</summary>
    public sealed class BoomBloomScript : KitScript
    {
        readonly BlossomData d;
        public BoomBloomScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "BoomBloom", "LesserBoomBloom" }; } }
        public override string Mechanism { get { return "inert for Duration; removal: Stun DebuffDuration (+Pollen) on enemies within Radius of Position"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Removed) return;
            var at = o.State.Vec("Position"); float r = o.Type.Single("Radius");
            float dur = o.Type.Single("DebuffDuration") + (o.Type.Bool("UseUpgrades") && ctx.HasRite(o.Owner, d.PollenRite) ? d.PollenDuration : 0);
            foreach (var c in ctx.Characters)
            {
                if (!BlossomData.Enemy(c, o.Team) || !d.IsCharacter(c)) continue;
                var p = BlossomKit.Measured.BloomPostMove ? BlossomData.PoseOf(ctx, c) : c.Position;
                if (V2.Dist(p, at) > r + c.SpellCollisionRadius) continue;
                BlossomData.Buff(ctx, o, c.Id, o.Type.TypeId("DebuffType"), dur, 0, "bloom");
            }
        }
    }

    // ---------------------------------------------------------------- Nourish
    /// <summary>AOEProjectile (LifeTime = |Target-Start|/Speed). Landing (measured): allies within Radius (+SpellCollisionRadius) of
    /// TargetPosition get HealAmount (+Kindhearted) and BuffType (NourishBuff); the owner gains EnergyGain.</summary>
    public sealed class NourishScript : KitScript
    {
        readonly BlossomData d;
        public NourishScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Nourish" }; } }
        public override string Mechanism { get { return "AOEProjectile; lands at LifeTime: allies in Radius of TargetPosition: HealAmount (+Kindhearted) + NourishBuff; owner EnergyGain"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (!BlossomKit.Measured.NourishLandsOnLifeTime || o.Get("done", false)) return;
            float speed = o.Type.Single("Speed"), life = speed > 0 ? V2.Dist(o.State.Vec("StartPosition"), o.State.Vec("TargetPosition")) / speed : 0;
            if (ctx.NowMillis - o.SpawnMillis < life * 1000f - 0.5f) return;
            Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!o.Get("done", false) && reason != KitRemoveReason.Removed) Land(ctx, o);
        }
        void Land(IKitContext ctx, KitObject o)
        {
            o.Scratch["done"] = true;
            var at = o.State.Vec("TargetPosition"); float r = o.Type.Single("Radius");
            float baseHeal = o.Type.Single("HealAmount"), kind = ctx.HasRite(o.Owner, d.KindheartedRite) ? d.KindheartedHeal : 0;
            var hits = new List<CharacterView>(); CharacterView best = default(CharacterView); float bestD = float.MaxValue;
            foreach (var c in ctx.Characters)
            {
                if (!BlossomData.Ally(c, o.Team) || !(d.IsCharacter(c) || BlossomKit.Measured.HealsLivingObjects)) continue;
                float dist = V2.Dist(BlossomData.PoseOf(ctx, c), at);
                if (dist > r + c.SpellCollisionRadius) continue;
                hits.Add(c); if (dist < bestD) { bestD = dist; best = c; }
            }
            if (hits.Count == 0) return;
            if (BlossomKit.Measured.NourishSingleTarget) { hits.Clear(); hits.Add(best); }
            foreach (var c in hits)
            {
                float amount = baseHeal + (BlossomKit.Measured.KindheartedOthersOnly && c.Id == o.Owner ? 0 : kind);
                d.Heal(ctx, o, c.Id, amount, "nourish");
                BlossomData.Buff(ctx, o, c.Id, o.Type.TypeId("BuffType"));
                if (BlossomKit.Measured.SharingNourish && ctx.HasRite(o.Owner, d.SharingRite) && d.SharingTypes.Contains(c.TypeId))
                {
                    RetailType st; float sr = d.Cat.TryGet(c.TypeId, out st) ? st.Single("Radius") : 0;
                    foreach (var a in ctx.Characters)
                        if (BlossomData.Ally(a, o.Team) && d.IsCharacter(a) && V2.Dist(BlossomData.PoseOf(ctx, a), BlossomData.PoseOf(ctx, c)) <= sr + a.SpellCollisionRadius)
                            d.Heal(ctx, o, a.Id, amount, "Sharing");
                }
                if (!d.IsCharacter(c) && BlossomKit.Measured.NourishEnergyScales) continue;
                // ScaleByHealed: the host scales Amount by effective heal / Duration (= the nominal heal), floored (Lucie potion rule)
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = o.Type.Single("EnergyGain"), Cause = o.Id,
                    Duration = BlossomKit.Measured.NourishEnergyScales ? amount : 0, Note = BlossomKit.Measured.NourishEnergyScales ? "ScaleByHealed" : null });
            }
        }
    }

    /// <summary>Ticks HoT (TickOnImpact False): Healing (+Kindhearted HealOverTime) split over TickCount ticks at (k+1)*D/n; LastTick removal.</summary>
    public sealed class NourishBuffScript : KitScript
    {
        readonly BlossomData d;
        public NourishBuffScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "NourishBuff" }; } }
        public override string Mechanism { get { return "Ticks HoT ((k+1)*D/n): (Healing + Kindhearted)/TickCount per tick"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount"); float dur = o.State.Float("Duration", o.Type.Single("Duration"));
            int fire = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            float total = o.Type.Single("Healing") + (ctx.HasRite(o.Owner, d.KindheartedRite) ? d.KindheartedHoT : 0);
            float per = BlossomKit.Measured.HoTHealingIsTotal ? total / Math.Max(1, n) : total;
            for (int i = 0; i < fire; i++) d.Heal(ctx, o, o.Target, per, "hot");
        }
    }

    // ---------------------------------------------------------------- MrStumpyThrow / ForestSanctuaryThrow (Strikes Throw, TimeUntilHit 0)
    /// <summary>The throw's CreateObject appears at TargetPosition on the throw's removal tick; with HealthfulBark the rite's variant
    /// (HealthfulBarkTreeOfLife = HealthfulBarkMrStumpy, HealthfulBarkForestSanctuary) replaces it (v409 240402-044801: HealthfulBarkMrStumpy
    /// spawned on the MrStumpyThrow removal tick; the host never created either object before, so Tree of Life heals were missing).</summary>
    public sealed class CreateObjectThrowScript : KitScript
    {
        readonly BlossomData d;
        public CreateObjectThrowScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MrStumpyThrow", "ForestSanctuaryThrow" }; } }
        public override string Mechanism { get { return "Throw (instant); removal: CreateObject at TargetPosition (HealthfulBark variant)"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var obj = o.Type.TypeRef("CreateObject"); if (obj == null) return;
            if (ctx.HasRite(o.Owner, d.HealthfulBarkRite))
            {
                var hb = ctx.Catalog.Get(d.HealthfulBarkRite);
                foreach (var n in new[] { "HealthfulBarkTreeOfLife", "HealthfulBarkForestSanctuary" }) { var v = hb.TypeRef(n); if (v != null && v.Is(obj.Id)) { obj = v; break; } }
            }
            Vector2 tp = o.State.Vec("TargetPosition"), sp = o.State.Has("StartPosition") ? o.State.Vec("StartPosition") : tp; var dir = tp - sp;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = obj.Id, Position = tp, Direction = V2.Len(dir) > 1e-4f ? V2.Norm(dir) : new Vector2(1, 0), AbilityType = o.AbilityType, Cause = o.Id, Note = obj.Name });
        }
    }

    // ---------------------------------------------------------------- Tree of Life (MrStumpy; HealthfulBark variant)
    /// <summary>Living Ticks object created by MrStumpyThrow (Strikes Throw). Spawn: InitialHealing to allies within Radius; ticks
    /// (k+1)*D/n: Healing/TickCount to allies within Radius (+HealthfulBark BonusHealing); RefreshingSeed: haste buff on healed allies.</summary>
    public sealed class MrStumpyScript : KitScript
    {
        readonly BlossomData d;
        public MrStumpyScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MrStumpy", "HealthfulBarkMrStumpy" }; } }
        public override string Mechanism { get { return "Ticks area: spawn InitialHealing, ticks Healing/TickCount to allies within Radius (+HealthfulBark); RefreshingSeed haste"; } }
        void Pulse(IKitContext ctx, KitObject o, float amount, string note)
        {
            if (o.State.Float("Health", 1) <= 0) return;   // killed (removal KillerId follows)
            var at = o.State.Vec("Position"); float r = o.Type.Single("Radius");
            foreach (var c in ctx.Characters)
            {
                if (!BlossomData.Ally(c, o.Team) || !(d.IsCharacter(c) || BlossomKit.Measured.HealsLivingObjects)) continue;
                if (c.Id == o.Id || V2.Dist(c.Position, at) > r + c.SpellCollisionRadius) continue;
                d.Heal(ctx, o, c.Id, amount, note, o.Id);
            }
        }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Pulse(ctx, o, o.Type.Single("InitialHealing"), "initial");
            if (!BlossomKit.Measured.RefreshingSeedOnSpawn || !ctx.HasRite(o.Owner, d.RefreshingSeedRite)) return;
            var at = o.State.Vec("Position"); float r = o.Type.Single("Radius");
            BlossomData.Buff(ctx, o, o.Id, d.RefreshingSeedBuff, d.RefreshingSeedDuration, d.RefreshingSeedHaste, "RefreshingSeed");
            foreach (var c in ctx.Characters)
                if (c.Id != o.Id && BlossomData.Ally(c, o.Team) && V2.Dist(c.Position, at) <= r + c.SpellCollisionRadius) BlossomData.Buff(ctx, o, c.Id, d.RefreshingSeedBuff, d.RefreshingSeedDuration, d.RefreshingSeedHaste, "RefreshingSeed");
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int n = o.Type.Int("TickCount"); float dur = o.Type.Single("Duration");
            int fire = KitTicks.Due(o, ctx, dur, n, o.Type.Bool("TickOnImpact"), true);
            float total = o.Type.Single("Healing");
            float per = (BlossomKit.Measured.HoTHealingIsTotal ? total / Math.Max(1, n) : total) + (BlossomKit.Measured.HealthfulBarkTickBonus && ctx.HasRite(o.Owner, d.HealthfulBarkRite) ? d.HealthfulBarkBonusHealing : 0);
            for (int i = 0; i < fire; i++) Pulse(ctx, o, per, "tick");
        }
    }

    // ---------------------------------------------------------------- Dance of the Dryads (ultimate)
    /// <summary>Piercing projectile spawned by ForceOfNatureChannel ticks. Each enemy pierced: Damage (+Crescendo), DebuffType (Weaken,
    /// DebuffFactor) for DebuffDuration, knockback along the travel Direction (KnockbackMaxRange; min/max scaling measured).</summary>
    public sealed class ForceOfNatureProjectileScript : KitScript
    {
        readonly BlossomData d;
        public ForceOfNatureProjectileScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ForceOfNatureProjectile" }; } }
        public override string Mechanism { get { return "piercing Projectile; per enemy: Damage (+Crescendo), Weaken DebuffFactor/DebuffDuration, knockback along Direction"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var hit = o.Get<HashSet<EntityId>>("hit", null); if (hit == null) o.Scratch["hit"] = hit = new HashSet<EntityId>();
            if (!hit.Add(target.Id)) return;
            d.Damage(ctx, o, target.Id, o.Type.Single("Damage") + (ctx.HasRite(o.Owner, d.CrescendoRite) ? d.CrescendoDamage : 0), null, d.IsCharacter(target));
            if (!d.IsCharacter(target)) return;
            BlossomData.Buff(ctx, o, target.Id, o.Type.TypeId("DebuffType"), o.Type.Single("DebuffDuration"), o.Type.Single("DebuffFactor"), "Weaken");
            BlossomData.Knockback(ctx, o, target, KnockbackRules.For(o.Type), o.State.Vec("Direction"), KnockbackDistance(o));
        }
        /// <summary>Measured: distance falls linearly with the distance travelled, KnockbackMaxRange at the start to KnockbackMinRange at Range,
        /// floored at MinKnockbackRange (travel 0.6 m: 1.43; 4.9 m: 0.90; 9.1 m: 0.50).</summary>
        public static float KnockbackDistance(KitObject o)
        {
            float max = o.Type.Single("KnockbackMaxRange"), min = o.Type.Single("KnockbackMinRange"), floor = o.Type.Single("MinKnockbackRange");
            if (!BlossomKit.Measured.DryadsKnockbackByTravel) return max;
            var p = o.Component as Projectile; float range = o.State.Float("Range", o.Type.Single("Range"));
            float travel = p != null ? V2.Dist(p.Position, p.StartPosition) : 0;
            float k = range > 0 ? Math.Min(1f, travel / range) : 0;
            return Math.Max(floor, max - (max - min) * k);
        }
    }

    // ---------------------------------------------------------------- Hop (Instinct, InstinctRecast) / Tag (Surprise, EX)
    /// <summary>Dash (Movement). Bespoke: FarewellGift spawns FarewellGiftType (LesserBoomBloom) at the start pose; the dash end (not
    /// interrupted) applies StealthBuff (InstinctStealth, or the Cautious rite's InstinctStealthCautious) when YieldStealth, and
    /// NaturesPresence applies its BuffType (HealthfulBarkBuff) for BuffDuration to allies within Radius.</summary>
    public sealed class InstinctScript : KitScript
    {
        readonly BlossomData d;
        public InstinctScript(BlossomData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Instinct", "InstinctRecast", "Surprise" }; } }
        public override string Mechanism { get { return "Dash; FarewellGift LesserBoomBloom at start; end: InstinctStealth (Cautious variant) when YieldStealth, NaturesPresence HealthfulBarkBuff to allies in Radius"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p;
            if (o.Type.Bool("YieldStealth") && ctx.HasRite(o.Owner, d.FarewellGiftRite) && ctx.TryPosition(o.Owner, out p))
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, TypeId = d.LesserBoomBloom.Id, Position = p, Cause = o.Id, AbilityType = o.AbilityType, Note = "FarewellGift" });
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == KitRemoveReason.Interrupted || reason == KitRemoveReason.Removed) return;
            if (o.Type.Bool("YieldStealth"))
            {
                int st = ctx.HasRite(o.Owner, d.CautiousRite) ? d.CautiousBuff : o.Type.TypeId("StealthBuff");
                BlossomData.Buff(ctx, o, o.Owner, st, 0, 0, "stealth");
            }
            if (ctx.HasRite(o.Owner, d.NaturesPresenceRite))
            {
                Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
                foreach (var c in ctx.Characters)
                {
                    if (!BlossomData.Ally(c, o.Team) || !(d.IsCharacter(c) || BlossomKit.Measured.PresenceOnLivingObjects)) continue;
                    if (c.Id != o.Owner && V2.Dist(BlossomData.PoseOf(ctx, c), p) > d.NaturesPresenceRadius + c.SpellCollisionRadius) continue;
                    BlossomData.Buff(ctx, o, c.Id, d.NaturesPresenceBuff, d.NaturesPresenceDuration, 0, "NaturesPresence");
                }
            }
        }
    }
}
