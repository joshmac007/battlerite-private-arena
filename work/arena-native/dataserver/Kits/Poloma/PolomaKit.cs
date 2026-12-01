// Poloma kit scripts on the data-driven host. NOTE: Poloma's retail folder is Characters\Psychopomp (champion type Psychopomp,
// 1134478706; ledger id 1134478706). Only the bespoke residue lives here: flight (Projectile: SoulBolt, SoulBoltPixie, SpiritGuide,
// MalevolentSpirit(+Second), SoulTransfer), the PBAoE impact (Strikes PBAoE: SpiritRift, SoulDrain), travel motion (Movement TravelBuff
// for the recast move buffs), buff timing and haste folds come from the family components. Every number is a retail constant read from
// Gameplay.go.bin by name; measured rules are marked "measured" with the gate that settles them (outputs/Data host - Poloma kit gate.json,
// PolomaGate.exe on 261124-053721, the only v410 recording with a Psychopomp).
//
// Host events beyond KitApi (change request): SoulBindScript.Share (health lost by a bound target) and SpiritLinkScript.Share (health
// restored to a linked target) are public entry points the host calls from its vitals listeners; KitApi has no OnDamaged/OnHealed hook.
//
// Install: PolomaKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Kits.Poloma
{
    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\Psychopomp.</summary>
    public sealed class PolomaData
    {
        public const string Folder = @"Characters\Psychopomp";
        public readonly RetailCatalog Cat;
        public readonly RetailType SoulBolt, SoulBoltPixie, SoulBind, SpiritLink, Pixie, SpiritGuide, SpiritGuideRecastBuff, SoulTransferRecastBuff,
            MalevolentSpirit, MalevolentSpiritSecond, AffectionReturn, OtherSideBuff, AncestralSpirit, SpellPanic, Panic;
        public readonly int SpecterRite, SpiritWalkerRite, IntoTheRealmRite, SoulTheftRite, VengefulSpiritRite, PhantasmRite, GhostlyStrikeRite,
            SpiritualWindRite, SoulEssenceRite, DireWolfRite, PixieDustRite, ShimmeringBondRite, DarkSoulsRite, EquilibriumRite, CondemnRite, AffectionRite, SilverFangRite;
        public readonly float GhostlyBonusDamage, GhostlyKnockbackBonus, PhantasmDamageFactor, SpiritualWindDuration, SpiritWalkerBonus, IntoTheRealmHeal, ShimmeringBondFactor,
            DarkSoulsRadiusFactor, DarkSoulsShareFactor, CondemnStunDuration, DireWolfDuration;
        public readonly int SpiritualWindBuff, SoulEssenceDebuff, CondemnStunType, DireWolfDebuff, MalevolentSpiritAbility;

        // ledgers (server-only state shared between scripts)
        /// <summary>World ms of the last SoulBind application/refresh per target (measured: the hit that applies or refreshes a bind is not shared).</summary>
        public readonly Dictionary<EntityId, int> BindApplied = new Dictionary<EntityId, int>();
        /// <summary>Live SoulBind / SpiritLink objects (KitObject by buff id).</summary>
        public readonly Dictionary<EntityId, KitObject> Binds = new Dictionary<EntityId, KitObject>(), Links = new Dictionary<EntityId, KitObject>();
        /// <summary>Pixie per owner: position before and after this tick's step.</summary>
        public readonly Dictionary<EntityId, KitObject> Pixies = new Dictionary<EntityId, KitObject>();
        /// <summary>Spirit Guide / Soul Transfer recast: anchor per owner (RecastTarget, impact TargetPosition).</summary>
        public readonly Dictionary<EntityId, KitObject> Recasts = new Dictionary<EntityId, KitObject>();
        /// <summary>Malevolent Spirit chain: hits so far per owner, handed to the bounce that spawns this tick.</summary>
        public readonly Dictionary<EntityId, int> ChainHits = new Dictionary<EntityId, int>();

        public PolomaData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            SoulBolt = T("SoulBolt"); SoulBoltPixie = T("SoulBoltPixie"); SoulBind = SoulBolt.TypeRef("BuffType"); SpiritLink = SoulBolt.TypeRef("BuffType2");
            Pixie = SoulBolt.TypeRef("PixieBuff"); SpiritGuide = T("SpiritGuide"); SpiritGuideRecastBuff = SpiritGuide.TypeRef("RecastBuff");
            SoulTransferRecastBuff = T("SoulTransfer").TypeRef("RecastBuff"); MalevolentSpirit = T("MalevolentSpirit"); MalevolentSpiritSecond = T("MalevolentSpiritSecond");
            AffectionReturn = T("AffectionReturn"); OtherSideBuff = T("OtherSideBuff"); AncestralSpirit = T("AncestralSpirit");
            SpellPanic = T("SpiritRift").TypeRef("Debuff"); Panic = cat.Find("Panic");
            MalevolentSpiritAbility = T("MalevolentSpiritAbility").Id;
            SpecterRite = T("SpecterUpgrade").Id;
            var sw = T("SpiritWalkerUpgrade"); SpiritWalkerRite = sw.Id; SpiritWalkerBonus = sw.Single("BonusDuration");
            var itr = T("IntoTheRealmUpgrade"); IntoTheRealmRite = itr.Id; IntoTheRealmHeal = itr.Single("BonusHealing");
            SoulTheftRite = T("SoulTheftNewUpgrade").Id; VengefulSpiritRite = T("VengefulSpiritUpgrade").Id; PhantasmRite = T("PhantasmUpgrade").Id; PhantasmDamageFactor = T("PhantasmUpgrade").Single("DamageFactor");
            var gs = T("GhostlyStrikeUpgrade"); GhostlyStrikeRite = gs.Id; GhostlyBonusDamage = gs.Single("BonusDamage"); GhostlyKnockbackBonus = gs.Single("KnockbackBonus");
            var swu = T("SpiritualWindUpgrade"); SpiritualWindRite = swu.Id; SpiritualWindBuff = swu.TypeId("SpiritualWindBuff"); SpiritualWindDuration = swu.Single("SpiritualWindDuration");
            var se = T("SoulEssenceUpgrade"); SoulEssenceRite = se.Id; SoulEssenceDebuff = se.TypeId("DebuffType");
            var dw = T("DireWolfUpgrade"); DireWolfRite = dw.Id; DireWolfDebuff = dw.TypeId("DireWolfDebuff"); DireWolfDuration = dw.Single("DireWolfDuration");
            PixieDustRite = T("PixieDustUpgrade").Id;
            var sb = T("ShimmeringBondUpgrade"); ShimmeringBondRite = sb.Id; ShimmeringBondFactor = sb.Single("ShimmeringBondFactor");
            var ds = T("DarkSoulsUpgrade"); DarkSoulsRite = ds.Id; DarkSoulsRadiusFactor = ds.Single("BonusRadiusFactor"); DarkSoulsShareFactor = ds.Single("DarkSoulsDamageShareFactor");
            EquilibriumRite = T("EquilibriumUpgrade").Id;
            var cd = T("CondemnUpgrade"); CondemnRite = cd.Id; CondemnStunDuration = cd.Single("CondemnStunDuration"); CondemnStunType = cd.TypeId("CondemnStunType");
            AffectionRite = T("AffectionUpgrade").Id; SilverFangRite = T("SilverFangUpgrade").Id;
        }

        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy")); }
        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        public static bool Ally(CharacterView c, int team) { return c.Team == team && !c.IsDead; }
        public bool HasBuffFrom(IKitContext ctx, EntityId target, int typeId, EntityId owner) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId && b.Owner == owner); }

        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public void Energy(IKitContext ctx, KitObject o, float amount, string note = null, float scaleBy = 0)
        { if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Duration = scaleBy, Cause = o.Id, Note = note }); }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration, string note = null)
        { if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Cause = o.Id, AbilityType = o.AbilityType, Note = note }); }
        public void Spawn(IKitContext ctx, KitObject o, RetailType type, Vector2 pos, Vector2 dir, EntityId target = default(EntityId), string note = null, StateBag payload = null)
        { if (type != null) ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = target, TypeId = type.Id, Position = pos, Direction = dir, Cause = o.Id, AbilityType = o.AbilityType, Note = note, Payload = payload }); }

        /// <summary>SoulBind on an enemy (measured): a live bind from the same owner is refreshed in place (no new entity, Effects
        /// InPlaceBuffs); otherwise a new SoulBind (Duration 6) spawns. Either way the application time is recorded for the share rule.</summary>
        public void ApplyBind(IKitContext ctx, KitObject o, EntityId target, string note)
        {
            if (!PolomaKit.Measured.BindShareSkipsMalevolentOnly || note == "Malevolent") BindApplied[target] = ctx.NowMillis;
            var live = Binds.Values.FirstOrDefault(b => b.Target == target && b.Owner == o.Owner && b.SpawnMillis < ctx.NowMillis);
            if (live != null) { live.Scratch["refreshed"] = ctx.NowMillis; return; }
            Buff(ctx, o, target, SoulBind.Id, SoulBind.Single("Duration"), note);
        }
    }

    public static class PolomaKit
    {
        public static PolomaData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears the per-target ledgers so state never leaks between matches/drills that reuse entity ids. Replay gates never call it.</summary>
        public static void Reset() { if (Data != null) { Data.BindApplied.Clear(); Data.Binds.Clear(); Data.Links.Clear(); Data.Pixies.Clear(); Data.Recasts.Clear(); Data.ChainHits.Clear(); } }

        /// <summary>Measured switches (settled by PolomaGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Soul Bind share skips the health loss of a target whose bind was applied or refreshed this tick (the hit that marks).</summary>
            public static bool BindShareSkipsMarkingHit = true;
            /// <summary>Only Malevolent Spirit hits are excluded from the Soul Bind share (Soul Bolt / pixie copy hits on a bound target are shared).</summary>
            public static bool BindShareSkipsMalevolentOnly = true;
            /// <summary>Shared Soul Bind damage is credited one tick after the loss (measured: owner Damage and peer health move on the tick after the loss; Spirit Guide 20 -> share 6 on the next tick, pixie copy 7 -> 2.1 next tick).</summary>
            public static bool BindShareNextTick = true;
            /// <summary>Soul Bind share uses the peer's distance on the pre-move poses (false = post-move).</summary>
            public static bool BindSharePreMove = true;
            /// <summary>Soul Drain heals the owner Healing once (false = measured: Healing 20 per enemy hit, capped by missing health; 3/3 vs 1/3).</summary>
            public static bool SoulDrainHealOnce = false;
            /// <summary>Pixie follows the owner's pre-move pose (false = post-move).</summary>
            public static bool PixieFollowsPreMove = true;
            /// <summary>Affection return grants AffectionReturn.EnergyGain to the owner on arrival.</summary>
            public static bool AffectionEnergy = true;
            /// <summary>Recast move: locked destination from the target's pre-move pose (false = post-move).</summary>
            public static bool RecastTargetPreMove = true;
            /// <summary>Ancestral Spirit spawn hit uses pre-move poses.</summary>
            public static bool AncestralPreMove = true;
            /// <summary>Soul Bolt grants no energy while Poloma's Pixie lives (measured).</summary>
            public static bool NoBoltEnergyWithPixie = true;
            /// <summary>Soul Drain affects champions only (DefaultCategoryFilter 1; measured: no Damage credit for a summon inside).</summary>
            public static bool PBAoEChampionsOnly = true;
            /// <summary>SpiritualWind is granted only when the rift affects at least one enemy (measured: no buff after empty rifts).</summary>
            public static bool SpiritualWindOnHitOnly = true;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new PolomaData(cat);
            Scripts.AddRange(new KitScript[] {
                new SoulBoltScript(Data), new SoulBindScript(Data), new SpiritLinkScript(Data), new PixieScript(Data),
                new MalevolentSpiritScript(Data), new AffectionReturnScript(Data), new SpiritGuideScript(Data), new SoulTransferScript(Data),
                new RecastAnchorScript(Data), new RecastMoveScript(Data), new SpiritRiftScript(Data), new SpellPanicScript(Data),
                new OtherSideScript(Data), new AncestralSpiritTriggerScript(Data), new AncestralSpiritScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Soul Bolt (SoulBolt, SoulBoltPixie)
    /// <summary>Projectile flight (PriorityCollision ally contact = Projectile component). Bespoke ally/enemy rule: enemy hit = Damage +
    /// EnergyGain + SoulBind (BuffType; refresh in place); ally hit = Healing on the ally, SelfHealing on Poloma (SoulBolt only), EnergyGain
    /// scaled floor(EnergyGain x healed / Healing), SpiritLink (BuffType2) on the ally and on Poloma (new links replace live ones). The pixie
    /// copy (SoulBoltPixie: Damage 7, Healing 6, no energy, no self heal) is spawned by the SoulBolt release from the live Pixie's position.</summary>
    public sealed class SoulBoltScript : KitScript
    {
        readonly PolomaData d;
        public SoulBoltScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SoulBolt", "SoulBoltPixie" }; } }
        public override string Mechanism { get { return "Projectile flight; enemy: Damage+EnergyGain+SoulBind (refresh in place); ally: Healing, SelfHealing, energy x healed/Healing, SpiritLink on ally+owner; live Pixie: SoulBoltPixie copy from the pixie"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.Type.Id != d.SoulBolt.Id) return;
            KitObject px;
            if (!d.Pixies.TryGetValue(o.Owner, out px)) return;
            var at = px.Get("prevPos", px.State.Vec("Position"));
            d.Spawn(ctx, o, d.SoulBoltPixie, at, o.State.Vec("Direction"), default(EntityId), "pixie copy");
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            bool copy = o.Type.Id == d.SoulBoltPixie.Id;
            if (target.Team != o.Team)
            {
                d.Damage(ctx, o, target.Id, o.Type.Single("Damage"));
                if (!d.IsCharacter(target)) return;
                if (!copy && !(PolomaKit.Measured.NoBoltEnergyWithPixie && d.Pixies.ContainsKey(o.Owner))) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                if (!target.IsDead) d.ApplyBind(ctx, o, target.Id, copy ? "pixie" : null);
                return;
            }
            if (!d.IsCharacter(target)) { d.Heal(ctx, o, target.Id, o.Type.Single("Healing"), "object"); return; }
            float heal = o.Type.Single("Healing");
            d.Heal(ctx, o, target.Id, heal, "ally");
            if (!copy)
            {
                d.Heal(ctx, o, o.Owner, o.Type.Single("SelfHealing"), "self");
                if (!(PolomaKit.Measured.NoBoltEnergyWithPixie && d.Pixies.ContainsKey(o.Owner))) d.Energy(ctx, o, o.Type.Single("EnergyGain"), "ScaleByHealed", heal);
            }
            float dur = d.SpiritLink.Single("Duration");
            d.Buff(ctx, o, target.Id, d.SpiritLink.Id, dur, "link ally");
            d.Buff(ctx, o, o.Owner, d.SpiritLink.Id, dur, "link owner");
        }
    }

    // ---------------------------------------------------------------- Soul Bind (enemy mark)
    /// <summary>Debuff (Duration 6, MaxStacks 1). Bespoke share: health lost by a bound enemy is dealt DamageShareFactor 0.3 (DarkSouls 0.5)
    /// to every other enemy bound by the same Poloma within Radius 5 (DarkSouls x1.3), one tick later (measured); losses from the hit that
    /// applies/refreshes the bind and from shared damage itself do not propagate. Host entry point: Share(ctx, bind, lost).</summary>
    public sealed class SoulBindScript : KitScript
    {
        readonly PolomaData d;
        public SoulBindScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SoulBind" }; } }
        public override string Mechanism { get { return "mark; host-reported health loss of the bound target -> 0.3 x loss to other same-owner binds within Radius 5 next tick (not from the marking hit)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { d.Binds[o.Id] = o; }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { d.Binds.Remove(o.Id); FlushPending(ctx, o, true); }
        public override void OnTick(IKitContext ctx, KitObject o) { FlushPending(ctx, o, false); }
        void FlushPending(IKitContext ctx, KitObject o, bool all)
        {
            var q = o.Get<List<KitEffect>>("share", null); if (q == null || q.Count == 0) return;
            foreach (var e in q.ToList()) if (all || e.Position.X <= ctx.NowMillis) { var x = e; x.Position = default(Vector2); ctx.Emit(x); q.Remove(e); }
        }
        /// <summary>Host event: the bound target lost <paramref name="lost"/> health this tick (shared damage excluded by the host).</summary>
        public void Share(IKitContext ctx, KitObject o, float lost, bool postMove)
        {
            if (lost <= 0) return;
            int applied;
            if (PolomaKit.Measured.BindShareSkipsMarkingHit && d.BindApplied.TryGetValue(o.Target, out applied) && applied == ctx.NowMillis) return;
            bool dark = ctx.HasRite(o.Owner, d.DarkSoulsRite);
            float radius = o.Type.Single("Radius") * (dark ? 1 + d.DarkSoulsRadiusFactor : 1), factor = dark ? d.DarkSoulsShareFactor : o.Type.Single("DamageShareFactor");
            Vector2 p; if (!Pose(ctx, o.Target, postMove, out p)) return;
            foreach (var peer in d.Binds.Values.ToList())
            {
                if (peer.Id == o.Id || peer.Owner != o.Owner || peer.Target == o.Target) continue;
                Vector2 q; if (!Pose(ctx, peer.Target, postMove, out q) || V2.Dist(p, q) > radius) continue;
                var cv = ctx.Characters.FirstOrDefault(c => c.Id == peer.Target); if (cv.Id == peer.Target && cv.IsDead) continue;
                var e = new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = peer.Target, Amount = lost * factor, Cause = o.Id, AbilityType = o.AbilityType, Note = "SoulBind share" };
                if (!PolomaKit.Measured.BindShareNextTick) { ctx.Emit(e); continue; }
                e.Position = new Vector2(ctx.NowMillis + 1, 0);
                var qd = o.Get<List<KitEffect>>("share", null); if (qd == null) o.Scratch["share"] = qd = new List<KitEffect>(); qd.Add(e);
            }
        }
        static bool Pose(IKitContext ctx, EntityId id, bool postMove, out Vector2 p)
        {
            if (!PolomaKit.Measured.BindSharePreMove || postMove) return ctx.TryPosition(id, out p);
            foreach (var c in ctx.Characters) if (c.Id == id) { p = c.Position; return true; }
            return ctx.TryPosition(id, out p);
        }
    }

    // ---------------------------------------------------------------- Spirit Link (ally mark)
    /// <summary>Buff (Duration 6) on the Soul Bolt ally and on Poloma. Bespoke share: health restored to a linked target heals every other
    /// target linked by the same Poloma within Radius 10 by HealShareFactor 0.5 (ShimmeringBond 0.8), the same tick; the other direct recipient
    /// of the same heal (Soul Bolt ally + self heal) is excluded. Host entry point: Share(ctx, link, restored, excluded).</summary>
    public sealed class SpiritLinkScript : KitScript
    {
        readonly PolomaData d;
        public SpiritLinkScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SpiritLink" }; } }
        public override string Mechanism { get { return "link; host-reported heal on a linked target -> 0.5 x heal to the other same-owner links within Radius 10 (same tick, other direct recipient excluded)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { d.Links[o.Id] = o; }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { d.Links.Remove(o.Id); }
        public void Share(IKitContext ctx, KitObject o, float restored, ICollection<EntityId> excluded)
        {
            if (restored <= 0) return;
            float radius = o.Type.Single("Radius"), factor = ctx.HasRite(o.Owner, d.ShimmeringBondRite) ? d.ShimmeringBondFactor : o.Type.Single("HealShareFactor");
            Vector2 p; if (!ctx.TryPosition(o.Target, out p)) return;
            foreach (var peer in d.Links.Values.ToList())
            {
                if (peer.Id == o.Id || peer.Owner != o.Owner || peer.Target == o.Target || (excluded != null && excluded.Contains(peer.Target))) continue;
                Vector2 q; if (!ctx.TryPosition(peer.Target, out q) || V2.Dist(p, q) > radius) continue;
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = peer.Target, Amount = restored * factor, Cause = o.Id, AbilityType = o.AbilityType, Note = "SpiritLink share" });
            }
        }
    }

    // ---------------------------------------------------------------- Pixie
    /// <summary>Buff on Poloma (Duration 4) with a synced companion Position. Bespoke motion (measured): each tick the pixie moves toward the
    /// owner by (owner - pos) x min(1, dt x MovementFraction 0.5) unless within GuardianMinDistance 0.8. Soul Bolt releases read the pixie's
    /// position from before the tick's step (SoulBoltScript spawns SoulBoltPixie there).</summary>
    public sealed class PixieScript : KitScript
    {
        readonly PolomaData d;
        public PixieScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "Pixie" }; } }
        public override string Mechanism { get { return "companion follows the owner: pos += (owner-pos) x min(1, dt x MovementFraction) outside GuardianMinDistance; position read by Soul Bolt for the copy"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var p = o.State.Vec("Position"); o.Scratch["pos"] = p; o.Scratch["prevPos"] = p; o.Scratch["last"] = ctx.NowMillis; d.Pixies[o.Owner] = o;
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            int last = o.Get("last", ctx.NowMillis); if (ctx.NowMillis <= last) return;
            var pos = o.Get("pos", o.State.Vec("Position")); o.Scratch["prevPos"] = pos;
            Vector2 own; bool ok = false; own = default(Vector2);
            if (PolomaKit.Measured.PixieFollowsPreMove) { foreach (var c in ctx.Characters) if (c.Id == o.Owner) { own = c.Position; ok = true; } }
            if (!ok) ok = ctx.TryPosition(o.Owner, out own);
            if (!ok) return;
            var diff = own - pos; float stop = o.Type.Single("GuardianMinDistance");
            float dt = (ctx.NowMillis - last) / 1000f; o.Scratch["last"] = ctx.NowMillis;
            if (V2.Len(diff) <= stop) return;
            o.Scratch["pos"] = pos + diff * Math.Min(1f, dt * o.Type.Single("MovementFraction"));
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { KitObject cur; if (d.Pixies.TryGetValue(o.Owner, out cur) && cur == o) d.Pixies.Remove(o.Owner); }
    }

    // ---------------------------------------------------------------- Malevolent Spirit (MalevolentSpirit, MalevolentSpiritSecond, SilverFang)
    /// <summary>BouncingProjectile flight (Projectile; BounceDelay hold). Bespoke chain: hit k (0-based) deals DamageList[k] 20/15/10, EnergyGain 5,
    /// SoulBind (DebuffType, refresh in place); only the first flight knocks back (0.5 / 0.2; KnockbackRules NoKnockback for the Second). The
    /// chain bounces (MalevolentSpiritSecond from the target) to the nearest other enemy within BounceTargetingRange 6 while hits &lt; MaximumHits 3;
    /// when it ends on a hit, Affection spawns AffectionReturn at the target. DireWolf: Immobilize DireWolfDuration on the first hit (no v410 evidence).</summary>
    public sealed class MalevolentSpiritScript : KitScript
    {
        readonly PolomaData d;
        public MalevolentSpiritScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MalevolentSpirit", "MalevolentSpiritSecond", "SilverFang" }; } }
        public override string Mechanism { get { return "bouncing flight; hit k: DamageList[k] 20/15/10 + EnergyGain 5 + SoulBind; first flight knockback 0.5/0.2; bounce to nearest other enemy within 6 while hits < 3; Affection: AffectionReturn at the last target"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            // the bounce spawns on its parent's hit tick before the hit is reported: the chain count is read when the bounce hits
            if (o.Type.Id != d.MalevolentSpiritSecond.Id) d.ChainHits[o.Owner] = 0;
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            int k = 0;
            if (o.Type.Id == d.MalevolentSpiritSecond.Id) d.ChainHits.TryGetValue(o.Owner, out k);
            var list = o.Type.FloatList("DamageList");
            float dmg = list.Length == 0 ? o.Type.Single("Damage") : (float)list[Math.Min(k, list.Length - 1)];
            d.Damage(ctx, o, target.Id, dmg, "hit " + (k + 1));
            if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
            if (k == 0 && o.Type.Id != d.MalevolentSpiritSecond.Id)
            {
                var spec = KnockbackRules.For(o.Type);
                if (spec != null && spec.Type != null)
                {
                    var dir = V2.Norm(o.State.Vec("Direction"));
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = spec.Type.Id, Duration = spec.Duration, Position = target.Position + dir * spec.Range, Direction = dir, Amount = spec.Range, Cause = o.Id, AbilityType = o.AbilityType });
                }
                if (ctx.HasRite(o.Owner, d.DireWolfRite)) d.Buff(ctx, o, target.Id, d.DireWolfDebuff, d.DireWolfDuration, "DireWolf (unverified)");
            }
            if (d.IsCharacter(target) && !target.IsDead) d.ApplyBind(ctx, o, target.Id, "Malevolent");
            int hits = k + 1; d.ChainHits[o.Owner] = hits;
            CharacterView? next = null;
            if (hits < o.Type.Int("MaximumHits", 3))
            {
                float best = o.Type.Single("BounceTargetingRange");
                foreach (var c in ctx.Characters)
                    if (c.Id != target.Id && PolomaData.Enemy(c, o.Team) && d.IsCharacter(c) && V2.Dist(c.Position, target.Position) <= best) { best = V2.Dist(c.Position, target.Position); next = c; }
            }
            if (next.HasValue)
            {
                var pl = new StateBag(); pl["FiredFrom"] = target.Id;
                d.Spawn(ctx, o, d.MalevolentSpiritSecond, target.Position, V2.Norm(next.Value.Position - target.Position), next.Value.Id, "bounce", pl);
            }
            else if (ctx.HasRite(o.Owner, d.AffectionRite)) d.Spawn(ctx, o, d.AffectionReturn, target.Position, default(Vector2), default(EntityId), "Affection");
        }
    }

    /// <summary>Affection rite object: waits PreWaitTime 0.25 s at the last target, then homes on Poloma at Speed 20; within DespawnRange 0.5
    /// (+ her collision) it is removed and heals her Healing 12 and grants EnergyGain 5; the Malevolent Spirit cooldown shrinks by
    /// CooldownReduction 2 (not on the wire).</summary>
    public sealed class AffectionReturnScript : KitScript
    {
        readonly PolomaData d;
        public AffectionReturnScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AffectionReturn" }; } }
        public override string Mechanism { get { return "homing return: PreWait 0.25 s, Speed 20 to the owner, arrival within DespawnRange: Healing 12 + EnergyGain 5 + cooldown -2 s"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { o.Scratch["pos"] = o.State.Vec("Position"); o.Scratch["last"] = ctx.NowMillis; }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (o.Get("done", false)) return;
            int last = o.Get("last", ctx.NowMillis); float dt = (ctx.NowMillis - last) / 1000f; o.Scratch["last"] = ctx.NowMillis;
            if (ctx.NowMillis - o.SpawnMillis < o.Type.Single("PreWaitTime") * 1000 - 0.5f || dt <= 0) return;
            Vector2 own; if (!ctx.TryPosition(o.Owner, out own)) return;
            var pos = o.Get("pos", o.State.Vec("Position"));
            // measured: arrival is tested before the step (the object reaches DespawnRange on one tick and is removed on the next)
            if (V2.Dist(pos, own) > o.Type.Single("DespawnRange"))
            {
                var diff = own - pos; float len = V2.Len(diff), step = o.Type.Single("Speed") * dt;
                pos = len <= step ? own : pos + diff / len * step; o.Scratch["pos"] = pos;
            }
            else
            {
                o.Scratch["done"] = true;
                d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "Affection");
                if (PolomaKit.Measured.AffectionEnergy) d.Energy(ctx, o, o.Type.Single("EnergyGain"), "Affection");
                ctx.Emit(new KitEffect { Kind = KitEffectKind.ReduceCooldown, Target = o.Owner, TypeId = d.MalevolentSpiritAbility, Amount = o.Type.Single("CooldownReduction"), Note = "Affection" });
                ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Source = o.Owner, Target = o.Id, Cause = o.Id, Note = "Arrived" });
            }
        }
    }

    // ---------------------------------------------------------------- Spirit Guide
    /// <summary>Projectile flight (guide contact removal -613507725 names no Target; the hit target is the recast anchor's RecastTarget).
    /// Bespoke: enemy hit = Damage 12 (+GhostlyStrike BonusDamage 8) + EnergyGain 7 + knockback KnockbackRange 2.25 x (1 + GhostlyStrike
    /// KnockbackBonus 0.6) = 3.6 m / 0.3 s along the flight (the KnockbackRules 'x1.6, cause unknown' is the GhostlyStrike rite); ally hit =
    /// Healing 16 with energy floor(7 x healed / 16). Either hit opens the recast (SpiritGuideRecastBuff on Poloma, RecastDuration 3).</summary>
    public sealed class SpiritGuideScript : KitScript
    {
        readonly PolomaData d;
        public SpiritGuideScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SpiritGuide" }; } }
        public override string Mechanism { get { return "flight; enemy: Damage 12 (+8 GhostlyStrike) + EnergyGain 7 + knockback 2.25 x (1+0.6 GhostlyStrike)/0.3; ally: Healing 16, energy x healed/16; recast anchor RecastBuff 3 s"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            bool gs = ctx.HasRite(o.Owner, d.GhostlyStrikeRite);
            if (target.Team != o.Team)
            {
                // Phantasm DamageFactor 0.2: Rites class (a) <Stat>Factor = x(1+v) on Spirit Guide's Damage (no v410 evidence; matches RiteLoadout.Effective)
                float dmg = o.Type.Single("Damage") * (ctx.HasRite(o.Owner, d.PhantasmRite) ? 1 + d.PhantasmDamageFactor : 1);
                d.Damage(ctx, o, target.Id, dmg + (gs ? d.GhostlyBonusDamage : 0));
                if (d.IsCharacter(target)) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                int kt = o.Type.TypeId("KnockbackType");
                if (kt != 0 && !target.IsDead)
                {
                    float range = o.Type.Single("KnockbackRange") * (gs ? 1 + d.GhostlyKnockbackBonus : 1); var dir = V2.Norm(o.State.Vec("Direction"));
                    ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = kt, Duration = o.Type.Single("KnockbackDuration"), Position = target.Position + dir * range, Direction = dir, Amount = range, Cause = o.Id, AbilityType = o.AbilityType, Note = gs ? "GhostlyStrike" : null });
                }
            }
            else
            {
                float heal = o.Type.Single("Healing"); d.Heal(ctx, o, target.Id, heal, "ally");
                d.Energy(ctx, o, o.Type.Single("EnergyGain"), "ScaleByHealed", heal);
            }
            d.Buff(ctx, o, o.Owner, d.SpiritGuideRecastBuff.Id, o.Type.Single("RecastDuration"), "recast");
        }
    }

    /// <summary>Soul Transfer (EX Spirit Guide) flight; on its end (hit or range end, payload -6723727 with the end position) the recast anchor
    /// SoulTransferRecastBuff (RecastDuration 3) is granted to Poloma. One v410 release.</summary>
    public sealed class SoulTransferScript : KitScript
    {
        readonly PolomaData d;
        public SoulTransferScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SoulTransfer" }; } }
        public override string Mechanism { get { return "flight; end (hit/range): SoulTransferRecastBuff on the owner (RecastDuration 3)"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted") return;
            d.Buff(ctx, o, o.Owner, d.SoulTransferRecastBuff.Id, o.Type.Single("RecastDuration"), "recast");
        }
    }

    /// <summary>Recast anchors (SpiritGuideRecastBuff / SoulTransferRecastBuff): the recast window is the Cast library's (RecastOver at the recast's
    /// post-cast end); the script only records RecastTarget / TargetPosition for the move buff.</summary>
    public sealed class RecastAnchorScript : KitScript
    {
        readonly PolomaData d;
        public RecastAnchorScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SpiritGuideRecastBuff", "SoulTransferRecastBuff" }; } }
        public override string Mechanism { get { return "recast window (Cast library); records RecastTarget/TargetPosition for the move buff"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { d.Recasts[o.Owner] = o; }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason) { o.Scratch["over"] = true; }
    }

    // ---------------------------------------------------------------- recast travel to a moving target
    /// <summary>TravelBuff (Movement) whose destination follows the anchor. Bespoke (measured, TeamArena rule): the spawn publishes the default
    /// travel toward the world origin (TargetPosition = P x (1 - min(|P|, MaxRange)/|P|), Duration = that distance / (MaxRange/Duration));
    /// the next tick locks the path: destination = target pose pulled back by TargetOffsetDistance 0.5 toward the start (SoulTransfer: the
    /// anchor's TargetPosition), Duration = |destination - start| / (MaxRange 9 / Duration 0.6 = 15 m/s).</summary>
    public sealed class RecastMoveScript : KitScript
    {
        readonly PolomaData d;
        public RecastMoveScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SpiritGuideRecastMoveBuff", "SoulTransferRecastMoveBuff" }; } }
        public override string Mechanism { get { return "travel to a moving target: spawn = default path toward (0,0); next tick locks destination = target - 0.5 toward the start, Duration = distance / 15 m/s"; } }
        float Speed(KitObject o) { return o.Type.Single("MaxRange") / Math.Max(0.01f, o.Type.Single("Duration")); }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) return;
            o.Scratch["start"] = p;
            float r = V2.Len(p), max = o.Type.Single("MaxRange"), dist = Math.Min(r, max);
            o.Scratch["initDest"] = r > max ? p * (1 - dist / r) : new Vector2(0, 0);
            o.Scratch["initDur"] = dist / Speed(o);
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (ctx.NowMillis <= o.SpawnMillis || o.Scratch.ContainsKey("dest")) return;
            Vector2 start; if (!ctx.TryPosition(o.Owner, out start)) start = o.Get("start", default(Vector2));
            start = o.Get("start", start);
            KitObject anchor; d.Recasts.TryGetValue(o.Owner, out anchor);
            Vector2 target = anchor != null ? anchor.State.Vec("TargetPosition") : start;
            float offset = o.Type.Single("TargetOffsetDistance");
            if (anchor != null && !anchor.State.Id("RecastTarget").IsNone)
            {
                var id = anchor.State.Id("RecastTarget"); bool got = false;
                if (PolomaKit.Measured.RecastTargetPreMove) foreach (var c in ctx.Characters) if (c.Id == id && !c.IsDead) { target = c.Position; got = true; }
                if (!got) { Vector2 tp; if (ctx.TryPosition(id, out tp)) target = tp; }
            }
            var delta = target - start; float len = V2.Len(delta);
            var dest = start + (len > 0 ? delta * (Math.Max(0, len - offset) / len) : default(Vector2));
            o.Scratch["dest"] = dest; o.Scratch["dur"] = V2.Dist(dest, start) / Speed(o);
        }
    }

    // ---------------------------------------------------------------- Spirit Rift / Soul Drain (PBAoE)
    /// <summary>PBAoE (Strikes: Position = owner pose, impact on spawn+1, Radius 2.3 + body). Bespoke: enemies inside get the Debuff SpellPanic
    /// (SoulEssence: SoulEssenceSpellPanic) for SpellBlockBuffDuration 0.5; SoulDrain (EX) also deals Damage 10 to each and heals Poloma Healing 20
    /// once (measured). SpiritualWind: Poloma gets SpiritualWindBuff for SpiritualWindDuration 3 at the impact, hit or not.</summary>
    public sealed class SpiritRiftScript : KitScript
    {
        readonly PolomaData d;
        public SpiritRiftScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SpiritRift", "SoulDrain" }; } }
        public override string Mechanism { get { return "PBAoE impact spawn+1: enemies in Radius 2.3: SpellPanic (SoulEssenceSpellPanic) 0.5 s; SoulDrain Damage 10 each + owner Healing 20; SpiritualWind buff on the owner"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            o.Component = new PBAoE(PBAoEDef.For(o.Type), o.Id, o.Owner, o.Team, o.State.Vec("Position"), o.State.Vec("Direction"), ctx.NowMillis);
        }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            var a = o.Component as PBAoE; if (a == null) return;
            var r = a.Tick(ctx); if (r == null || !r.Impact) return;
            bool essence = ctx.HasRite(o.Owner, d.SoulEssenceRite);
            int debuff = essence && d.SoulEssenceDebuff != 0 ? d.SoulEssenceDebuff : o.Type.TypeId("Debuff");
            bool drain = o.Type.Name == "SoulDrain"; int hits = 0;
            foreach (var h in r.Affected)
            {
                var c = ctx.Characters.FirstOrDefault(x => x.Id == h.Target);
                if (!PolomaData.Enemy(c, o.Team) || (PolomaKit.Measured.PBAoEChampionsOnly && !d.IsCharacter(c))) continue;
                if (drain) d.Damage(ctx, o, c.Id, o.Type.Single("Damage"));
                if (d.IsCharacter(c)) { d.Buff(ctx, o, c.Id, debuff, o.Type.Single("SpellBlockBuffDuration"), essence ? "SoulEssence" : null); hits++; }
            }
            if (drain && hits > 0) { if (PolomaKit.Measured.SoulDrainHealOnce) d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "drain"); else for (int i = 0; i < hits; i++) d.Heal(ctx, o, o.Owner, o.Type.Single("Healing"), "drain"); }
            if (ctx.HasRite(o.Owner, d.SpiritualWindRite) && (hits > 0 || !PolomaKit.Measured.SpiritualWindOnHitOnly)) d.Buff(ctx, o, o.Owner, d.SpiritualWindBuff, d.SpiritualWindDuration, "SpiritualWind");
        }
    }

    /// <summary>CastTriggeredEffect (SpellPanic / SoulEssenceSpellPanic, Duration 0.5): when the carrier casts, the carrier is removed without a
    /// payload and its CastTriggeredBuff Panic (PanicBlockDuration 2 of the applier, haste from the applier) lands on the carrier the same tick.
    /// Removal with the Duration payload = expired without a cast.</summary>
    public sealed class SpellPanicScript : KitScript
    {
        readonly PolomaData d;
        public SpellPanicScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SoulEssenceSpellPanic", "SpellPanic" }; } }
        public override string Mechanism { get { return "cast-triggered carrier: removal without payload (carrier cast) -> Panic PanicBlockDuration 2 on the carrier"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != "Expired") return;   // empty payload = triggered by a cast (Duration payload = timed out)
            var src = d.Cat.Find("SpiritRift");
            d.Buff(ctx, o, o.Target, o.Type.TypeId("CastTriggeredBuff"), src.Single("PanicBlockDuration"), "cast-triggered");
        }
    }

    // ---------------------------------------------------------------- Other Side
    /// <summary>OtherSideBuff (Duration 1.8, +SpiritWalker 0.5) on the chosen ally (SingleTarget cast object, not on the wire): the immaterial /
    /// untargetable state and the HasteFactor 0.4 are the Effects fold. Bespoke end: when it ends (duration or cancel) allies within Radius 2.5 of
    /// the target (target included) are healed AreaHeal 12 (+IntoTheRealm BonusHealing 6). SoulTheft / Specter: no v410 evidence.</summary>
    public sealed class OtherSideScript : KitScript
    {
        readonly PolomaData d;
        public OtherSideScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "OtherSideBuff" }; } }
        public override string Mechanism { get { return "end (duration or cancel): AreaHeal 12 (+IntoTheRealm 6) to allies within Radius 2.5 of the target, post-move poses"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Replaced") return;
            Vector2 c; if (!ctx.TryPosition(o.Target, out c)) return;
            var tv = ctx.Characters.FirstOrDefault(x => x.Id == o.Target); if (tv.Id == o.Target && tv.IsDead) return;
            float heal = o.Type.Single("AreaHeal") + (ctx.HasRite(o.Owner, d.IntoTheRealmRite) ? d.IntoTheRealmHeal : 0), r = o.Type.Single("Radius");
            foreach (var a in ctx.Characters)
            {
                if (a.Team != o.Team || a.IsDead || !d.IsCharacter(a)) continue;
                Vector2 p; if (!ctx.TryPosition(a.Id, out p) || V2.Dist(p, c) > r + a.SpellCollisionRadius) continue;
                d.Heal(ctx, o, a.Id, heal, "OtherSide end");
            }
        }
    }

    // ---------------------------------------------------------------- Ancestral Spirit (ultimate)
    /// <summary>AncestralSpiritTrigger: channel buff (Duration 0.7) on Poloma with the TargetPosition; on its Duration end TriggerAbility
    /// AncestralSpirit spawns at TargetPosition (an interrupted channel spawns nothing).</summary>
    public sealed class AncestralSpiritTriggerScript : KitScript
    {
        readonly PolomaData d;
        public AncestralSpiritTriggerScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AncestralSpiritTrigger" }; } }
        public override string Mechanism { get { return "channel 0.7 s; Duration end: spawn AncestralSpirit at TargetPosition"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason != "Duration") return;
            d.Spawn(ctx, o, o.Type.TypeRef("TriggerAbility"), o.State.Vec("TargetPosition"), default(Vector2), default(EntityId), "channel end");
        }
    }

    /// <summary>AncestralSpirit (RagdollData area, Duration 2, Radius 2.75): on its spawn tick enemies inside take Damage 12 and SlowType
    /// GradualSlow for SlowDuration 3; allies inside are healed Healing 16. DamageEnd 36 / HealingEnd 24 and the CustomCollisionCheck drain
    /// over the lifetime are not modeled (open). Condemn (stun) / Equilibrium (marks): no v410 evidence.</summary>
    public sealed class AncestralSpiritScript : KitScript
    {
        readonly PolomaData d;
        public AncestralSpiritScript(PolomaData d) { this.d = d; }
        public override string[] Types { get { return new[] { "AncestralSpirit" }; } }
        public override string Mechanism { get { return "spawn: enemies in Radius 2.75: Damage 12 + GradualSlow 3 s; allies Healing 16; end damage/heal (DamageEnd/HealingEnd) open"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var c = o.State.Vec("Position"); float r = o.State.Float("Radius", 2.75f);
            foreach (var a in ctx.Characters)
            {
                Vector2 p = a.Position; if (!PolomaKit.Measured.AncestralPreMove) ctx.TryPosition(a.Id, out p);
                if (!RetailGeometry.Circle(c, r, p, a.SpellCollisionRadius)) continue;
                if (PolomaData.Enemy(a, o.Team))
                {
                    d.Damage(ctx, o, a.Id, o.Type.Single("Damage"));
                    if (d.IsCharacter(a)) d.Buff(ctx, o, a.Id, o.Type.TypeId("SlowType"), o.Type.Single("SlowDuration"), "slow");
                    if (ctx.HasRite(o.Owner, d.CondemnRite) && d.IsCharacter(a)) d.Buff(ctx, o, a.Id, d.CondemnStunType, d.CondemnStunDuration, "Condemn (unverified)");
                }
                else if (a.Team == o.Team && !a.IsDead && d.IsCharacter(a)) d.Heal(ctx, o, a.Id, o.Type.Single("Healing"), "ancestral");
            }
        }
        /// <summary>Measured: when the spirit ends (Duration 2) enemies inside take DamageEnd 36, allies are healed HealingEnd 24 (post-move poses).</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Replaced") return;
            var c = o.State.Vec("Position"); float r = o.State.Float("Radius", 2.75f);
            foreach (var a in ctx.Characters)
            {
                Vector2 p; if (!ctx.TryPosition(a.Id, out p) || !RetailGeometry.Circle(c, r, p, a.SpellCollisionRadius) || !d.IsCharacter(a)) continue;
                if (PolomaData.Enemy(a, o.Team)) d.Damage(ctx, o, a.Id, o.Type.Single("DamageEnd"), "end");
                else if (a.Team == o.Team && !a.IsDead) d.Heal(ctx, o, a.Id, o.Type.Single("HealingEnd"), "end");
            }
        }
    }
}
