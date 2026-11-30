// Zander kit scripts on the data-driven host. NOTE: Zander's retail folder is Characters\MirrorMage (champion type MirrorMage,
// 1496688063 = the roster ledger's Zander id; TrickShotAbility 1987108759 -> CastObject TrickShotSpawn 891995199). Only the bespoke residue
// lives here: flights (Projectile incl. the TrickShot SidePositionCurve, PriorityCollision ally hits and the GrandConjuration pierce /
// ArcaneShenanigans bounce), throw landings (Strikes Throw), travel motion (Movement TravelBuff), knockback targets (KnockbackRules), buff
// timing / stat folds (Effects) and DestroyOnDamage (SheepTrickDebuff threshold 20) come from the family components. Every number is a
// retail constant read from Gameplay.go.bin by name; measured rules are switches in ZanderKit.Measured, settled by ZanderGate
// (outputs/Data host - Zander kit gate.json, replay 261124-053721).
//
// Install: ZanderKit.Install(catalog) once before the first object is created; registers every script in KitRegistry.
// Host inputs beyond KitApi (see the change requests in the gate report): the TrickShotSpawn object carries State "AimPoint" (cursor point
// = owner + AimDirection * AimLength) so clone volleys can aim at it; clones (MirrorImage / ThePrestige) must be visible through
// IKitContext.Characters / TryPosition (they are Living objects with Health).
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

namespace DataHost.Kits.Zander
{
    public enum CloneKind { Image, Prestige }

    /// <summary>A live MirrorImage / ThePrestige clone (ledger kept by the clone scripts).</summary>
    public sealed class CloneInfo
    {
        public EntityId Id, Owner; public CloneKind Kind; public Vector2 SpawnPosition; public Vector2? LastPosition; public int SpawnMillis; public RetailType Type;
    }

    /// <summary>Kit-wide type ids and rite constants, resolved by name inside Characters\MirrorMage.</summary>
    public sealed class ZanderData
    {
        public const string Folder = @"Characters\MirrorMage";
        public readonly RetailCatalog Cat;
        public readonly RetailType TrickShotSpawn, TrickShotLeft, GrandConjuration, MirrorImage, ThePrestige, ArcaneCatalyst, HeartsBuff, StackedDeckBuff,
            CardShieldBuff, SheepTrick, SheepTrickDebuff, PortalArea, PortalBuff, MirrorImageThrow, MirrorImageTextBuff, ThePrestigeTextBuff, RabbitFormBuff;
        public readonly int StackedDeckRite, ShowdownRite, PhantasmagoriaRite, LastingFormRite, BunnyHopRite, AceUpTheSleeveRite, AwestruckRite, PoofRite,
            LeadAstrayRite, LateToTheShowRite, TheBigStageRite, HeartRestorationRite, ThreeOfAKindRite, AroundTheWorldRite, ArcaneShenanigansRite, TransformationSicknessRite;
        public readonly RetailType StackedDeckUp, ShowdownUp, PhantasmagoriaUp, LastingFormUp, AceUp, AwestruckUp, PoofUp, LeadAstrayUp, LateUp, HeartUp, ThreeUp, SicknessUp;
        /// <summary>Live clones by entity id.</summary>
        public readonly Dictionary<EntityId, CloneInfo> Clones = new Dictionary<EntityId, CloneInfo>();

        public ZanderData(RetailCatalog cat)
        {
            Cat = cat;
            Func<string, RetailType> T = n => cat.FindAll(n).FirstOrDefault(t => t.Path != null && t.Path.StartsWith(Folder, StringComparison.Ordinal)) ?? cat.Find(n);
            TrickShotSpawn = T("TrickShotSpawn"); TrickShotLeft = T("TrickShotLeft"); GrandConjuration = T("GrandConjuration"); MirrorImage = T("MirrorImage"); ThePrestige = T("ThePrestige");
            ArcaneCatalyst = T("ArcaneCatalyst"); HeartsBuff = T("HeartsBuff"); StackedDeckBuff = T("StackedDeckBuff"); CardShieldBuff = T("CardShieldBuff");
            SheepTrick = T("SheepTrick"); SheepTrickDebuff = T("SheepTrickDebuff"); PortalArea = T("PortalArea"); PortalBuff = T("PortalBuff");
            MirrorImageThrow = T("MirrorImageThrow"); MirrorImageTextBuff = T("MirrorImageTextBuff"); ThePrestigeTextBuff = T("ThePrestigeTextBuff"); RabbitFormBuff = T("RabbitFormBuff");
            StackedDeckUp = T("StackedDeckUpgrade"); StackedDeckRite = StackedDeckUp.Id;
            ShowdownUp = T("ShowdownUpgrade"); ShowdownRite = ShowdownUp.Id;
            PhantasmagoriaUp = T("PhantasmagoriaUpgrade"); PhantasmagoriaRite = PhantasmagoriaUp.Id;
            LastingFormUp = T("LastingFormUpgrade"); LastingFormRite = LastingFormUp.Id;
            BunnyHopRite = T("BunnyHopUpgrade").Id;
            AceUp = T("AceUpTheSleeveUpgrade"); AceUpTheSleeveRite = AceUp.Id;
            AwestruckUp = T("AwestruckUpgrade"); AwestruckRite = AwestruckUp.Id;
            PoofUp = T("PoofUpgrade"); PoofRite = PoofUp.Id;
            LeadAstrayUp = T("LeadAstrayUpgrade"); LeadAstrayRite = LeadAstrayUp.Id;
            LateUp = T("LateToTheShowUpgrade"); LateToTheShowRite = LateUp.Id;
            TheBigStageRite = T("TheBigStageUpgrade").Id;
            HeartUp = T("HeartRestorationUpgrade"); HeartRestorationRite = HeartUp.Id;
            ThreeUp = T("ThreeOfAKindUpgrade"); ThreeOfAKindRite = ThreeUp.Id;
            AroundTheWorldRite = T("AroundTheWorldUpgrade").Id;
            ArcaneShenanigansRite = T("ArcaneShenanigansUpgrade").Id;
            SicknessUp = T("TransformationSicknessUpgrade"); TransformationSicknessRite = SicknessUp.Id;
        }

        public static bool Enemy(CharacterView c, int team) { return c.Team != team && !c.IsDead && !c.IsUnHitable; }
        /// <summary>Champions and ArenaDummy (not clones, not Living objects such as RiteOfBonesObject).</summary>
        public bool IsCharacter(CharacterView c) { RetailType t; return c.TypeId == 0 || (Cat.TryGet(c.TypeId, out t) && (t.Is("Character") || t.Name == "ArenaDummy" || t.Is("ArenaDummy"))); }
        /// <summary>A card constant: own value, else the ParentSpell's (TrickShotSingleProjectile -> TrickShotLeft) when the switch says so.</summary>
        public float CardConst(RetailType t, string name)
        {
            var parent = t.TypeRef("ParentSpell");
            if (t.HasConst(name) || parent == null || !ZanderKit.Measured.SingleUsesParentSpell) return t.Single(name);
            return parent.Single(name);
        }
        public bool IsClone(int typeId) { RetailType t; return Cat.TryGet(typeId, out t) && (t.Id == MirrorImage.Id || t.Id == ThePrestige.Id || t.Is("MirrorImage")); }
        public bool IsClone(CharacterView c) { return IsClone(c.TypeId) || Clones.ContainsKey(c.Id); }
        public bool HasLiveBuff(IKitContext ctx, EntityId target, int typeId) { return ctx.BuffsOn(target).Any(b => b.TypeId == typeId); }
        public KitBuffView? LiveBuff(IKitContext ctx, EntityId target, int typeId) { foreach (var b in ctx.BuffsOn(target)) if (b.TypeId == typeId) return b; return null; }

        /// <summary>The owner's live clone of a kind (newest), with its current pose.</summary>
        public CloneInfo CloneOf(IKitContext ctx, EntityId owner, CloneKind kind, out Vector2 pos)
        {
            CloneInfo best = null; pos = default(Vector2);
            foreach (var c in Clones.Values) if (c.Owner == owner && c.Kind == kind && (best == null || c.SpawnMillis > best.SpawnMillis)) best = c;
            if (best != null && !ctx.TryPosition(best.Id, out pos)) pos = best.SpawnPosition;
            return best;
        }

        /// <summary>Zander's damage on a target. ArcaneCatalyst (AmplifyFactor 0.15) is an Effects-level modifier; the measured switch says
        /// whether the recorded server multiplies the incoming damage of a Catalyst carrier.</summary>
        public float Dmg(IKitContext ctx, EntityId target, float amount)
        {
            if (amount > 0 && ZanderKit.Measured.CatalystAmplifies && HasLiveBuff(ctx, target, ArcaneCatalyst.Id)) amount *= 1 + ArcaneCatalyst.Single("AmplifyFactor");
            return amount;
        }
        public void Damage(IKitContext ctx, KitObject o, EntityId target, float amount, string note = null)
        {
            if (amount <= 0) return;
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target, Amount = Dmg(ctx, target, amount), Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Heal(IKitContext ctx, KitObject o, EntityId target, float amount, string note)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Heal, Source = o.Owner, Target = target, Amount = amount, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Energy(IKitContext ctx, KitObject o, float amount, string note = null, float scaleBy = 0)
        {
            if (amount > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = amount, Duration = scaleBy, Cause = o.Id, Note = note });
        }
        public void Buff(IKitContext ctx, KitObject o, EntityId target, int typeId, float duration, string note = null)
        {
            if (typeId != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target, TypeId = typeId, Duration = duration, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        public void Spawn(IKitContext ctx, KitObject o, int typeId, Vector2 pos, Vector2 dir, EntityId target = default(EntityId), string note = null, float amount = 0, float duration = 0, StateBag payload = null)
        {
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Spawn, Source = o.Owner, Target = target, TypeId = typeId, Position = pos, Direction = dir, Amount = amount, Duration = duration, Cause = o.Id, AbilityType = o.AbilityType, Note = note, Payload = payload });
        }
        /// <summary>Explicit projectile StartPosition (SpawnOffset already applied) and optional FiredFrom clone id for OwnerCollisionFilter cards.</summary>
        public static StateBag CardPayload(Vector2 start, EntityId firedFrom = default(EntityId))
        {
            var sb = new StateBag(); sb["StartPosition"] = start;
            if (!firedFrom.IsNone) sb["FiredFrom"] = firedFrom;
            return sb;
        }
        public void Knockback(IKitContext ctx, KitObject o, CharacterView target, KnockbackSpec s, Vector2 dir, string note = null)
        {
            if (s == null || s.Type == null) return;
            var d = V2.Norm(dir);
            ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = s.Type.Id, Duration = s.Duration,
                Position = target.Position + d * s.Range, Direction = d, Amount = s.Range, Cause = o.Id, AbilityType = o.AbilityType, Note = note });
        }
        /// <summary>Knockback from constants KnockbackType/KnockbackRange/KnockbackDuration of <paramref name="src"/> (types whose radius constant is
        /// misspelt KnocbackRadius are not covered by KnockbackRules.For).</summary>
        public void KnockbackFrom(IKitContext ctx, KitObject o, RetailType src, CharacterView target, Vector2 dir, string note = null)
        {
            var spec = KnockbackRules.For(src);
            if (spec == null || spec.Type == null) { int kt = src.TypeId("KnockbackType"); RetailType kty; if (kt == 0 || !Cat.TryGet(kt, out kty)) return; spec = new KnockbackSpec { Type = kty, Range = src.Single("KnockbackRange"), Duration = src.Single("KnockbackDuration") }; }
            Knockback(ctx, o, target, spec, dir, note);
        }
    }

    public static class ZanderKit
    {
        public static ZanderData Data { get; private set; }
        public static readonly List<KitScript> Scripts = new List<KitScript>();
        /// <summary>Host reset (HOST-CONTRACT: MatchSim calls every public static Reset() of a kit assembly on a new match and on ResetRound).
        /// Clears the per-target ledgers so state never leaks between matches/drills that reuse entity ids. Replay gates never call it.</summary>
        public static void Reset() { if (Data != null) Data.Clones.Clear(); }

        /// <summary>Measured switches (settled by ZanderGate; defaults are the measured winners).</summary>
        public static class Measured
        {
            /// <summary>Damage on an ArcaneCatalyst carrier is multiplied by 1 + AmplifyFactor (0.15).</summary>
            public static bool CatalystAmplifies = true;
            /// <summary>EnergyGain, HeartsBuff, ArcaneCatalyst and the polymorph only for hits on characters (champions, ArenaDummy); hits on clones and
            /// Living objects (RiteOfBonesObject) only deal damage / heal.</summary>
            public static bool EffectsOnlyOnCharacters = true;
            /// <summary>TrickShotSingleProjectile (MirrorImage copy) inherits Damage/Healing/SelfHealing from ParentSpell TrickShotLeft (own EnergyGain 0).</summary>
            public static bool SingleUsesParentSpell = true;
            /// <summary>The Single copy also heals the owner SelfHealing (ParentSpell value).</summary>
            public static bool SingleSelfHeal = false;
            /// <summary>ThePrestige spawn knocks back enemies within KnocbackRadius (constants present; v410: no knockback in 3/3 spawns with an enemy inside).</summary>
            public static bool PrestigeSpawnKnockback = false;
            /// <summary>Poof: a MirrorImage / ThePrestige that ends (any reason but round reset) explodes at its pose (IllusionAreaObject / UltimateAreaObject).</summary>
            public static bool PoofOnCloneEnd = true;
            /// <summary>GrandConjuration BonusDamage (4) is added on a Catalyst carrier (before the per-hit reduction).</summary>
            public static bool GrandBonusVsCatalyst = false;
            /// <summary>Trick Shot ally hits on clones (MirrorImage / ThePrestige) heal the clone (Support stat) like a champion.</summary>
            public static bool CardsHealClones = true;
            /// <summary>Trick Shot: HeartsBuff only on champions (not on healed clones).</summary>
            public static bool HeartsOnlyOnCharacters = true;
            /// <summary>SheepTrick EnergyGain is granted per polymorphed enemy (else once per landing with any target).</summary>
            public static bool SheepEnergyPerTarget = true;
            /// <summary>SheepTrick landing area uses post-move poses (OnRemoved) - throw landings are post-move in the Strikes gate.</summary>
            public static bool SheepPostMove = true;
            /// <summary>ThePrestige / MirrorImage spawn knockback uses the clone's spawn point and the targets' post-move poses.</summary>
            public static bool CloneKnockbackPostMove = true;
            /// <summary>MirrorImage spawn knocks back enemies within KnocbackRadius 2 (KnockbackRange 1.2 / 0.2).</summary>
            public static bool ImageSpawnKnockback = false;
            /// <summary>PortalArea teleports an ally from the tick after it opens (not on its spawn tick).</summary>
            public static bool PortalSkipsSpawnTick = true;
            /// <summary>PortalArea: allies are tested on post-move poses (OnMoved) instead of pre-move.</summary>
            public static bool PortalPostMove = false;
            /// <summary>Clone volleys aim at the owner's cursor point (AimPoint) instead of copying the owner's direction.</summary>
            public static bool CloneAimsAtCursor = true;
            /// <summary>LeadAstray: ArcaneCatalyst is applied when SheepTrickDebuff ends early (broken by damage) only.</summary>
            public static bool LeadAstrayOnBreakOnly = false;
        }

        public static void Install(RetailCatalog cat)
        {
            if (Data != null) return;
            Data = new ZanderData(cat);
            Scripts.AddRange(new KitScript[] {
                new TrickShotSpawnScript(Data), new TrickShotScript(Data), new GrandConjurationScript(Data), new SheepTrickScript(Data), new SheepTrickDebuffScript(Data),
                new MirrorImageMoveScript(Data), new MirrorImageThrowScript(Data), new MindgameThrowScript(Data), new CloneScript(Data), new ThePrestigeThrowScript(Data),
                new PortalThrowScript(Data), new PortalAreaScript(Data), new PortalBuffScript(Data), new RabbitFormScript(Data), new HeartsBuffScript(Data), new PoofScript(Data) });
            foreach (var s in Scripts) KitRegistry.RegisterByName(cat, s);
        }
    }

    // ---------------------------------------------------------------- Trick Shot volley (TrickShotSpawn: never on the wire)
    /// <summary>Spawner object of TrickShotAbility. Bespoke volley composition: ProjectileLeft + ProjectileRight from the owner (SpawnOffset 0.8
    /// along the aim); StackedDeck: the owner's StackedDeckBuff adds ExtraProjectile (StackedDeckProjectile) and is consumed; a live MirrorImage
    /// copies the cast: MirrorImageProjectile (TrickShotSingleProjectile), or the rite's DuplicateProjectileLeft/Right (StackedDeckLeft/Right)
    /// while the deck buff lives; a live ThePrestige fires DuplicateProjectileLeft/Right (DuplicateTrickShotLeft/Right). Clone volleys start at
    /// the clone and aim at the owner's cursor point. Flight is the Projectile component.</summary>
    public sealed class TrickShotSpawnScript : KitScript
    {
        readonly ZanderData d;
        public TrickShotSpawnScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TrickShotSpawn" }; } }
        public override string Mechanism { get { return "Volley: Left+Right from owner (SpawnOffset 0.8); StackedDeckBuff -> +StackedDeckProjectile (consumed); MirrorImage copy (Single or StackedDeck pair); ThePrestige DuplicateTrickShot pair; clones aim at the cursor"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var t = o.Type; float off = t.Single("SpawnOffset");
            Vector2 p; if (!ctx.TryPosition(o.Owner, out p)) p = o.State.Vec("Position");
            var dir = V2.Norm(o.State.Vec("Direction")); if (V2.Len(dir) < 0.5f) dir = ctx.AimOf(o.Owner) ?? new Vector2(1, 0);
            var aim = o.State.Has("AimPoint") ? o.State.Vec("AimPoint") : p + dir * d.TrickShotLeft.Single("Range");
            var start = p + dir * off;
            d.Spawn(ctx, o, t.TypeId("ProjectileLeft"), start, dir, note: "owner", payload: ZanderData.CardPayload(start));
            d.Spawn(ctx, o, t.TypeId("ProjectileRight"), start, dir, note: "owner", payload: ZanderData.CardPayload(start));
            bool deck = ctx.HasRite(o.Owner, d.StackedDeckRite) && d.HasLiveBuff(ctx, o.Owner, d.StackedDeckBuff.Id);
            if (deck)
            {
                d.Spawn(ctx, o, d.StackedDeckUp.TypeId("ExtraProjectile"), start, dir, note: "StackedDeck", payload: ZanderData.CardPayload(start));
                ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveBuff, Source = o.Owner, Target = o.Owner, TypeId = d.StackedDeckBuff.Id, Cause = o.Id, Note = "consumed" });
            }
            Vector2 ip; var img = d.CloneOf(ctx, o.Owner, CloneKind.Image, out ip);
            if (img != null)
            {
                var id = CloneDir(ip, aim, dir); var ist = ip + id * off;
                if (deck)
                {
                    d.Spawn(ctx, o, d.StackedDeckUp.TypeId("DuplicateProjectileLeft"), ist, id, note: "image", payload: ZanderData.CardPayload(ist, img.Id));
                    d.Spawn(ctx, o, d.StackedDeckUp.TypeId("DuplicateProjectileRight"), ist, id, note: "image", payload: ZanderData.CardPayload(ist, img.Id));
                }
                else d.Spawn(ctx, o, t.TypeId("MirrorImageProjectile"), ist, id, note: "image", payload: ZanderData.CardPayload(ist, img.Id));
            }
            Vector2 pp; var pre = d.CloneOf(ctx, o.Owner, CloneKind.Prestige, out pp);
            if (pre != null)
            {
                var pd = CloneDir(pp, aim, dir); var pst = pp + pd * off;
                d.Spawn(ctx, o, t.TypeId("DuplicateProjectileLeft"), pst, pd, note: "prestige", payload: ZanderData.CardPayload(pst, pre.Id));
                d.Spawn(ctx, o, t.TypeId("DuplicateProjectileRight"), pst, pd, note: "prestige", payload: ZanderData.CardPayload(pst, pre.Id));
                if (ctx.HasRite(o.Owner, d.ThreeOfAKindRite)) d.Spawn(ctx, o, d.ThreeUp.TypeId("ExtraProjectile"), pst, pd, note: "ThreeOfAKind (unverified)", payload: ZanderData.CardPayload(pst, pre.Id));
            }
            ctx.Emit(new KitEffect { Kind = KitEffectKind.RemoveSelf, Target = o.Id, Cause = o.Id, Note = "spawner" });
        }
        static Vector2 CloneDir(Vector2 from, Vector2 aim, Vector2 fallback)
        {
            if (!ZanderKit.Measured.CloneAimsAtCursor) return fallback;
            var v = aim - from; return V2.Len(v) > 1e-3f ? V2.Norm(v) : fallback;
        }
    }

    // ---------------------------------------------------------------- Trick Shot cards
    /// <summary>Projectile component flight (SidePositionCurve S-curve, PriorityCollision: allies are candidates). Bespoke hit: enemy (champion or
    /// clone) takes Damage 6; ally takes Healing 5 and gets BuffType HeartsBuff (Duration 4); the owner gains EnergyGain 3 on an enemy hit and
    /// floor(3 x healed / 5) on an ally hit, and heals SelfHealing 2 on any hit. Values are read per type: TrickShotSingleProjectile (the
    /// MirrorImage copy) has no Damage/SelfHealing and EnergyGain 0.</summary>
    public sealed class TrickShotScript : KitScript
    {
        readonly ZanderData d;
        public TrickShotScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "TrickShotLeft", "TrickShotRight", "DuplicateTrickShotLeft", "DuplicateTrickShotRight", "TrickShotSingleProjectile", "StackedDeckLeft", "StackedDeckRight", "StackedDeckProjectile", "ThreeOfAKindProjectile" }; } }
        public override string Mechanism { get { return "Projectile flight; enemy: Damage 6 + EnergyGain 3; ally: Healing 5 + HeartsBuff 4 s + floor(3*healed/5) energy; SelfHealing 2 on any hit (per-type constants)"; } }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            var t = o.Type; bool clone = d.IsClone(target), ch = !ZanderKit.Measured.EffectsOnlyOnCharacters || d.IsCharacter(target);
            float dmg = d.CardConst(t, "Damage"), heal = d.CardConst(t, "Healing"), self = d.CardConst(t, "SelfHealing"), en = t.Single("EnergyGain");
            if (t.HasConst("ParentSpell") && !ZanderKit.Measured.SingleSelfHeal) self = 0;
            if (target.Team != o.Team)
            {
                d.Damage(ctx, o, target.Id, dmg);
                if (ch) d.Energy(ctx, o, en);
            }
            else
            {
                if (!clone || ZanderKit.Measured.CardsHealClones) d.Heal(ctx, o, target.Id, heal, "card");
                if (ch && (!clone || !ZanderKit.Measured.HeartsOnlyOnCharacters)) d.Buff(ctx, o, target.Id, t.TypeId("BuffType"), 0, "hearts");
                if (en > 0 && ch) d.Energy(ctx, o, en, "ScaleByHealed", heal);
            }
            if (self > 0) d.Heal(ctx, o, o.Owner, self, "self");
        }
    }

    // ---------------------------------------------------------------- Grand Conjuration
    /// <summary>Projectile component flight with pierce (PiercingProjectile) and the ArcaneShenanigans bounce (BounceDirections 16, RangeFactor 0.15:
    /// Projectile library). Bespoke per pierced enemy (hit order n = 0, 1, ...): Damage 28 x (1 - DamageReductionPerHit 0.4)^n, EnergyGain
    /// round(10 x 0.6^n) for the original only (IsDuplicate False), ArcaneCatalyst (BuffType, 2.5 s), Knockback 0.6 / 0.15 along the flight
    /// direction; Awestruck: BuffType 2046833332 for BuffDuration 1.7. Spawn: a live ThePrestige fires GrandConjurationDuplicate (DuplicateProjectile)
    /// from its pose (SpawnOffset 0.5) toward the cursor.</summary>
    public sealed class GrandConjurationScript : KitScript
    {
        readonly ZanderData d;
        public GrandConjurationScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "GrandConjuration", "GrandConjurationDuplicate" }; } }
        public override string Mechanism { get { return "Projectile pierce/bounce; per enemy n: Damage 28*0.6^n, EnergyGain round(10*0.6^n) (original only), ArcaneCatalyst, knockback 0.6/0.15 along flight; Awestruck; Prestige duplicate"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            if (o.Type.Bool("IsDuplicate")) return;
            Vector2 pp; var pre = d.CloneOf(ctx, o.Owner, CloneKind.Prestige, out pp);
            if (pre == null) return;
            var dir = V2.Norm(o.State.Vec("Direction")); Vector2 op; if (!ctx.TryPosition(o.Owner, out op)) op = o.State.Vec("StartPosition");
            var aim = o.State.Has("AimPoint") ? o.State.Vec("AimPoint") : op + dir * o.Type.Single("Range");
            var v = aim - pp; var pd = ZanderKit.Measured.CloneAimsAtCursor && V2.Len(v) > 1e-3f ? V2.Norm(v) : dir;
            float off = o.Type.Vector2("SpawnOffset").Y > 0 ? (float)o.Type.Vector2("SpawnOffset").Y : 0.5f;
            var pst = pp + pd * off;
            d.Spawn(ctx, o, o.Type.TypeId("DuplicateProjectile"), pst, pd, note: "prestige", payload: ZanderData.CardPayload(pst, pre.Id));
        }
        public override void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at)
        {
            if (target.Team == o.Team) return;
            var seen = o.Get<HashSet<EntityId>>("hits", null); if (seen == null) o.Scratch["hits"] = seen = new HashSet<EntityId>();
            if (!seen.Add(target.Id)) return;
            int n = seen.Count - 1;
            double f = Math.Pow(1 - o.Type.Single("DamageReductionPerHit"), n);
            float dmg = o.Type.Single("Damage");
            if (ZanderKit.Measured.GrandBonusVsCatalyst && d.HasLiveBuff(ctx, target.Id, d.ArcaneCatalyst.Id)) dmg += o.Type.Single("BonusDamage");
            d.Damage(ctx, o, target.Id, (float)(dmg * f));
            bool chr = !ZanderKit.Measured.EffectsOnlyOnCharacters || d.IsCharacter(target);
            if (!o.Type.Bool("IsDuplicate") && chr) d.Energy(ctx, o, (float)Math.Round(o.Type.Single("EnergyGain") * f));
            if (target.IsDead) return;
            if (!chr) { d.Knockback(ctx, o, target, KnockbackRules.For(o.Type), o.State.Vec("Direction")); return; }
            d.Buff(ctx, o, target.Id, o.Type.TypeId("BuffType"), 0, "catalyst");
            if (ctx.HasRite(o.Owner, d.AwestruckRite)) d.Buff(ctx, o, target.Id, d.AwestruckUp.TypeId("BuffType"), d.AwestruckUp.Single("BuffDuration"), "Awestruck");
            var spec = KnockbackRules.For(o.Type);
            d.Knockback(ctx, o, target, spec, o.State.Vec("Direction"));
        }
    }

    // ---------------------------------------------------------------- Sheep Trick
    /// <summary>Throw landing (Strikes Throw: TimeUntilHit 0.9, removal = landing). Bespoke: enemies within Radius 1.75 (+body) of TargetPosition get
    /// PolymorphDebuff (SheepTrickDebuff) for Duration 2.2 (+LastingForm BonusDuration vs a Catalyst carrier, unverified) and the owner gains
    /// EnergyGain 6 per target; a live ThePrestige copies the landing around itself (DuplicateRadius 2.2, unverified). Breaking at 20 damage is
    /// the BuffSystem's DestroyOnDamage.</summary>
    public sealed class SheepTrickScript : KitScript
    {
        readonly ZanderData d;
        public SheepTrickScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SheepTrick", "SheepTrickTheBigStage" }; } }
        public override string Mechanism { get { return "Throw landing: enemies in Radius 1.75 -> SheepTrickDebuff Duration 2.2, EnergyGain 6 per target; LastingForm/Prestige copy unverified"; } }
        public override void OnTick(IKitContext ctx, KitObject o)
        {
            if (ZanderKit.Measured.SheepPostMove || o.Get("landed", false)) return;
            if (ctx.NowMillis - o.SpawnMillis < o.State.Float("Duration", o.Type.Single("TimeUntilHitMax")) * 1000 - 0.5f) return;
            o.Scratch["landed"] = true; Land(ctx, o);
        }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!ZanderKit.Measured.SheepPostMove || o.Get("landed", false)) return;
            Land(ctx, o);
        }
        /// <summary>Landing radius: the synced Radius when the host/replay set it, else the Radius constant 1.75. The Radius state's declared
        /// default is 1 (not the constant), so a host that never writes it (MatchSim) must not shrink the landing to 1 m.</summary>
        static float RadiusOf(KitObject o)
        {
            float k = o.Type.Single("Radius"); RetailState st;
            if (!o.State.Has("Radius")) return k;
            float v = o.State.Float("Radius", k);
            if (o.Type.TryState("Radius", out st)) { try { if (Math.Abs(v - (float)st.DefaultFloat) < 1e-4f) return k; } catch (Exception) { } }
            return v;
        }
        void Land(IKitContext ctx, KitObject o)
        {
            var c = o.State.Vec("TargetPosition"); float r = RadiusOf(o);
            int hits = 0;
            foreach (var ch in ctx.Characters)
            {
                if (!ZanderData.Enemy(ch, o.Team) || d.IsClone(ch) || (ZanderKit.Measured.EffectsOnlyOnCharacters && !d.IsCharacter(ch))) continue;
                Vector2 p = ch.Position; if (ZanderKit.Measured.SheepPostMove) ctx.TryPosition(ch.Id, out p);
                if (V2.Dist(p, c) > r + ch.SpellCollisionRadius) continue;
                float dur = o.Type.Single("Duration");
                if (ctx.HasRite(o.Owner, d.LastingFormRite) && d.HasLiveBuff(ctx, ch.Id, d.ArcaneCatalyst.Id)) dur += d.LastingFormUp.Single("BonusDuration");
                d.Buff(ctx, o, ch.Id, o.Type.TypeId("PolymorphDebuff"), dur, "polymorph");
                if (ZanderKit.Measured.SheepEnergyPerTarget || hits == 0) d.Energy(ctx, o, o.Type.Single("EnergyGain"));
                hits++;
            }
        }
    }

    /// <summary>SheepTrickDebuff (Duration 2.2, DestroyOnDamage at DamageTreshhold 20: BuffSystem). Bespoke rite residue: LeadAstray applies
    /// ArcaneCatalyst (BuffType, its own Duration 2.5) when the polymorph is broken early (measured switch).</summary>
    public sealed class SheepTrickDebuffScript : KitScript
    {
        readonly ZanderData d;
        public SheepTrickDebuffScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "SheepTrickDebuff" }; } }
        public override string Mechanism { get { return "Polymorph debuff (BuffSystem: Duration, DestroyOnDamage 20); LeadAstray: ArcaneCatalyst when broken"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (!ctx.HasRite(o.Owner, d.LeadAstrayRite) || o.Target.IsNone) return;
            if (ZanderKit.Measured.LeadAstrayOnBreakOnly && reason != "Broken") return;
            if (reason == "Replaced" || reason == "TargetGone") return;
            d.Buff(ctx, o, o.Target, d.LeadAstrayUp.TypeId("BuffType"), 0, "LeadAstray");
        }
    }

    // ---------------------------------------------------------------- Mirror Image
    /// <summary>MirrorImageMoveBuff = TravelBuff (Movement: PreWait 0.3, MinRange 4 / MaxRange 6.5, distance-fraction duration). Bespoke: on the
    /// landing (removal) tick the clone spawner MirrorImageThrow is created at the travel's StartPosition (where Zander stood).</summary>
    public sealed class MirrorImageMoveScript : KitScript
    {
        readonly ZanderData d;
        public MirrorImageMoveScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MirrorImageMoveBuff" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement); landing: MirrorImageThrow at the travel StartPosition"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted" || reason == "Replaced") return;
            var p = o.State.Vec("StartPosition");
            d.Spawn(ctx, o, o.Type.TypeId("MirrorImageThrow"), p, o.State.Vec("Direction"), note: "clone spawner");
        }
    }

    /// <summary>MirrorImageThrow (Strikes Throw, MaxRange 0, TimeUntilHit 0: removed spawn+1). Bespoke on removal: CreateObject MirrorImage at
    /// StartPosition (Target = owner, Health MaxHealth 30 + Phantasmagoria HealthIncrease 12, Duration 4 + DurationIncrease 2) with its TextBuff;
    /// StackedDeck: StackedDeckBuff (Duration 3) on the owner.</summary>
    public sealed class MirrorImageThrowScript : KitScript
    {
        readonly ZanderData d;
        public MirrorImageThrowScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MirrorImageThrow" }; } }
        public override string Mechanism { get { return "Throw removal: MirrorImage clone (Health 30, Duration 4; Phantasmagoria +12/+2) + MirrorImageTextBuff; StackedDeck rite: StackedDeckBuff 3 s on the owner"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var img = o.Type.TypeRef("CreateObject") ?? d.MirrorImage; var p = o.State.Vec("StartPosition");
            float hp = img.Single("MaxHealth"), dur = img.Single("Duration");
            if (ctx.HasRite(o.Owner, d.PhantasmagoriaRite)) { hp += d.PhantasmagoriaUp.Single("HealthIncrease"); dur += d.PhantasmagoriaUp.Single("DurationIncrease"); }
            d.Spawn(ctx, o, img.Id, p, ctx.AimOf(o.Owner) ?? new Vector2(1, 0), o.Owner, "clone", hp, dur);
            d.Spawn(ctx, o, img.TypeId("TextBuff"), p, default(Vector2), default(EntityId), "text", 0, dur);
            if (ctx.HasRite(o.Owner, d.StackedDeckRite)) d.Buff(ctx, o, o.Owner, d.StackedDeckUp.TypeId("BuffType"), 0, "StackedDeck");
        }
    }

    /// <summary>[data only, no v410/v409 Mindgame release] MindgameThrow (EX Mirror Image): Strikes Throw with MaxRange 0 / TimeUntilHit 0, so it
    /// lands on Zander the tick after the release like MirrorImageThrow; on removal its CreateObject MindgameIllusion2 (MirrorImage template:
    /// MaxHealth 30, Duration 4, Target = owner) is created at StartPosition. The TravelBuff / TravelBuffSelf moves are not scripted.</summary>
    public sealed class MindgameThrowScript : KitScript
    {
        readonly ZanderData d;
        public MindgameThrowScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MindgameThrow" }; } }
        public override string Mechanism { get { return "Throw removal: CreateObject MindgameIllusion2 clone at StartPosition (Health 30, Duration 4); travel moves not scripted"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var img = o.Type.TypeRef("CreateObject"); if (img == null) return;
            var p = o.State.Vec("StartPosition");
            d.Spawn(ctx, o, img.Id, p, ctx.AimOf(o.Owner) ?? new Vector2(1, 0), o.Owner, "clone", img.Single("MaxHealth"), img.Single("Duration"));
        }
    }

    /// <summary>Clones (MirrorImage, ThePrestige: Buff + Destructible + Living, Target = owner). Bespoke: ledger for the volley/duplicate scripts;
    /// spawn knockback on enemies within KnocbackRadius 2 (+body) of the spawn point (ThePrestige 2 m / 0.3 s; MirrorImage 1.2 / 0.2, measured
    /// switch) pushed away from the clone; Poof rite explosion on removal (PoofScript).</summary>
    public sealed class CloneScript : KitScript
    {
        readonly ZanderData d;
        public CloneScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "MirrorImage", "ThePrestige" }; } }
        public override string Mechanism { get { return "Clone ledger (owner, pose); spawn knockback within KnocbackRadius 2 away from the clone (Prestige 2/0.3, Image 1.2/0.2); copies casts via the volley/duplicate scripts"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o)
        {
            var owner = o.Target.IsNone ? o.Owner : o.Target;
            var sp = o.State.Has("SpawnPosition") ? o.State.Vec("SpawnPosition") : o.State.Vec("Position");
            d.Clones[o.Id] = new CloneInfo { Id = o.Id, Owner = owner, Kind = o.Type.Id == d.ThePrestige.Id ? CloneKind.Prestige : CloneKind.Image, SpawnPosition = sp, SpawnMillis = o.SpawnMillis, Type = o.Type };
            if (!ZanderKit.Measured.CloneKnockbackPostMove) Push(ctx, o, false);
        }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            CloneInfo ci; Vector2 p; if (d.Clones.TryGetValue(o.Id, out ci) && ctx.TryPosition(o.Id, out p)) ci.LastPosition = p;
            if (!ZanderKit.Measured.CloneKnockbackPostMove || o.Get("pushed", false)) return;
            o.Scratch["pushed"] = true; Push(ctx, o, true);
        }
        void Push(IKitContext ctx, KitObject o, bool post)
        {
            if (o.Type.Id == d.ThePrestige.Id ? !ZanderKit.Measured.PrestigeSpawnKnockback : !ZanderKit.Measured.ImageSpawnKnockback) return;
            var c = d.Clones[o.Id].SpawnPosition; float r = o.Type.Single("KnocbackRadius");
            foreach (var ch in ctx.Characters)
            {
                if (!ZanderData.Enemy(ch, o.Team) || d.IsClone(ch) || (ZanderKit.Measured.EffectsOnlyOnCharacters && !d.IsCharacter(ch))) continue;
                Vector2 p = ch.Position; if (post) ctx.TryPosition(ch.Id, out p);
                if (V2.Dist(p, c) > r + ch.SpellCollisionRadius) continue;
                var v = p - c; var dir = V2.Len(v) > 1e-3f ? v : o.State.Vec("AimDirection");
                var view = ch; view.Position = p;
                d.KnockbackFrom(ctx, o, o.Type, view, dir, "clone spawn");
            }
        }
        /// <summary>Poof rite: the ending clone explodes at its last pose (IllusionAreaObject PoofExplosion for MirrorImage, UltimateAreaObject
        /// PoofExplosionUltimate for ThePrestige; v410: the explosion object is not sent, its Stun is).</summary>
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            CloneInfo ci; d.Clones.TryGetValue(o.Id, out ci); d.Clones.Remove(o.Id);
            if (!ZanderKit.Measured.PoofOnCloneEnd || ci == null || !ctx.HasRite(ci.Owner, d.PoofRite)) return;
            var ex = d.PoofUp.TypeRef(ci.Kind == CloneKind.Prestige ? "UltimateAreaObject" : "IllusionAreaObject");
            if (ex != null) PoofScript.Explode(ctx, d, o, ex, ci.LastPosition.HasValue ? ci.LastPosition.Value : ci.SpawnPosition);
        }
    }

    /// <summary>ThePrestigeThrow (Strikes Throw, MinRange 2 / MaxRange 7, TimeUntilHit 0: removed spawn+1). Bespoke on removal: CreateObject
    /// ThePrestige at TargetPosition (Health 50, Duration 6, Target = owner) with ThePrestigeTextBuff.</summary>
    public sealed class ThePrestigeThrowScript : KitScript
    {
        readonly ZanderData d;
        public ThePrestigeThrowScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "ThePrestigeThrow" }; } }
        public override string Mechanism { get { return "Throw removal: ThePrestige clone at TargetPosition (Health 50, Duration 6) + ThePrestigeTextBuff"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            var img = o.Type.TypeRef("CreateObject") ?? d.ThePrestige; var p = o.State.Vec("TargetPosition");
            d.Spawn(ctx, o, img.Id, p, ctx.AimOf(o.Owner) ?? new Vector2(1, 0), o.Owner, "clone", img.Single("MaxHealth"), img.Single("Duration"));
            d.Spawn(ctx, o, img.TypeId("TextBuff"), p, default(Vector2), default(EntityId), "text", 0, img.Single("Duration"));
        }
    }

    // ---------------------------------------------------------------- Portal
    /// <summary>PortalThrow (Strikes Throw, MaxRange 9, TimeUntilHit 0.1). Bespoke on removal: PortalArea at TargetPosition.</summary>
    public sealed class PortalThrowScript : KitScript
    {
        readonly ZanderData d;
        public PortalThrowScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PortalThrow", "PortalAroundTheWorldThrow" }; } }
        public override string Mechanism { get { return "Throw removal: PortalArea at TargetPosition"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted") return;
            d.Spawn(ctx, o, o.Type.TypeId("PortalArea"), o.State.Vec("TargetPosition"), default(Vector2), note: "portal");
        }
    }

    /// <summary>PortalArea (BaseObject, Duration 4, Radius 1.6). Bespoke occupancy: from the tick after it opens, the nearest ally champion (owner
    /// included) within Radius (+body) that has not used it gets TeleportBuff (PortalBuff: PreWait 1 s, travel 0.4 s, Movement exception);
    /// the area is inactive for InactiveDuration 1.2 s afterwards.</summary>
    public sealed class PortalAreaScript : KitScript
    {
        readonly ZanderData d;
        public PortalAreaScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PortalArea" }; } }
        public override string Mechanism { get { return "Area occupancy: nearest unvisited ally within Radius 1.6 -> PortalBuff (TeleportBuff); inactive InactiveDuration 1.2 s after each entry"; } }
        public override void OnTick(IKitContext ctx, KitObject o) { if (!ZanderKit.Measured.PortalPostMove) Scan(ctx, o, false); }
        public override void OnMoved(IKitContext ctx, KitObject o) { if (ZanderKit.Measured.PortalPostMove) Scan(ctx, o, true); }
        void Scan(IKitContext ctx, KitObject o, bool post)
        {
            if (ZanderKit.Measured.PortalSkipsSpawnTick && ctx.NowMillis == o.SpawnMillis) return;
            if (ctx.NowMillis < o.Get("inactiveUntil", 0)) return;
            var visited = o.Get<HashSet<EntityId>>("visited", null); if (visited == null) o.Scratch["visited"] = visited = new HashSet<EntityId>();
            var c = o.State.Vec("Position"); float r = o.Type.Single("Radius");
            CharacterView? best = null; float bd = float.MaxValue;
            foreach (var ch in ctx.Characters)
            {
                if (ch.Team != o.Team || ch.IsDead || ch.IsUnHitable || d.IsClone(ch) || visited.Contains(ch.Id)) continue;
                Vector2 p = ch.Position; if (post) ctx.TryPosition(ch.Id, out p);
                float dist = V2.Dist(p, c); if (dist > r + ch.SpellCollisionRadius || dist >= bd) continue;
                bd = dist; best = ch;
            }
            if (!best.HasValue) return;
            visited.Add(best.Value.Id);
            o.Scratch["inactiveUntil"] = ctx.NowMillis + (int)Math.Round(o.Type.Single("InactiveDuration") * 1000);
            d.Buff(ctx, o, best.Value.Id, o.Type.TypeId("TeleportBuff"), 0, "teleport");
        }
    }

    /// <summary>PortalBuff (TravelBuff, Movement exception: 1 s PreWait, SimulateStartPosition False). Bespoke landing (removal, not interrupted):
    /// Showdown gives the traveller BuffTypeShield (CardShieldBuff, Duration 3) with ShieldValue 12; LateToTheShow haste (unverified).</summary>
    public sealed class PortalBuffScript : KitScript
    {
        readonly ZanderData d;
        public PortalBuffScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PortalBuff", "PortalBuffExtended" }; } }
        public override string Mechanism { get { return "TravelBuff (Movement exception); landing: Showdown CardShieldBuff 3 s + Shield 12; LateToTheShow haste (unverified)"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "Interrupted" || reason == "Replaced" || reason == "TargetGone") return;
            var tgt = o.Target.IsNone ? o.Owner : o.Target;
            if (ctx.HasRite(o.Owner, d.ShowdownRite))
            {
                var sb = d.ShowdownUp.TypeRef("BuffTypeShield") ?? d.CardShieldBuff;
                d.Buff(ctx, o, tgt, sb.Id, 0, "Showdown");
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Shield, Source = o.Owner, Target = tgt, Amount = d.ShowdownUp.Single("ShieldValue"), Duration = sb.Single("Duration"), Cause = o.Id, Note = "Showdown" });
            }
            if (ctx.HasRite(o.Owner, d.LateToTheShowRite)) d.Buff(ctx, o, tgt, d.LateUp.TypeId("BuffType"), d.LateUp.Single("BuffDuration"), "LateToTheShow (unverified)");
        }
    }

    // ---------------------------------------------------------------- Rabbit Form (EX Mirror Image / Mindgame slot)
    /// <summary>RabbitFormBuff on the owner (Duration 2, HasteFactor 0.8 = Effects fold). Bespoke spawn: enemies within KnockbackRadius 2.5 (+body)
    /// are knocked back 2 m / 0.2 s away from the owner.</summary>
    public sealed class RabbitFormScript : KitScript
    {
        readonly ZanderData d;
        public RabbitFormScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "RabbitFormBuff" }; } }
        public override string Mechanism { get { return "Self buff (haste 0.8 Effects fold) + BuffType HeartsBuff on the owner; spawn: knockback 2/0.2 on enemies within KnockbackRadius 2.5 away from the owner"; } }
        public override void OnMoved(IKitContext ctx, KitObject o)
        {
            if (o.Get("pushed", false)) return; o.Scratch["pushed"] = true;
            d.Buff(ctx, o, o.Owner, o.Type.TypeId("BuffType"), 0, "rabbit hearts");   // BuffType HeartsBuff on the owner (v410 1/1)
            Vector2 c; if (!ctx.TryPosition(o.Owner, out c)) return;
            float r = o.Type.Single("KnockbackRadius");
            foreach (var ch in ctx.Characters)
            {
                if (!ZanderData.Enemy(ch, o.Team) || d.IsClone(ch) || (ZanderKit.Measured.EffectsOnlyOnCharacters && !d.IsCharacter(ch))) continue;
                Vector2 p; if (!ctx.TryPosition(ch.Id, out p)) p = ch.Position;
                if (V2.Dist(p, c) > r + ch.SpellCollisionRadius) continue;
                var view = ch; view.Position = p;
                d.KnockbackFrom(ctx, o, o.Type, view, p - c, "rabbit");
            }
        }
    }

    /// <summary>HeartsBuff (Duration 4, TickCount 4, FortifyFactor 0.15 = Effects fold on incoming damage). Bespoke rite: HeartRestoration heals the
    /// carrier Healing 4 on the last tick (no v410 evidence).</summary>
    public sealed class HeartsBuffScript : KitScript
    {
        readonly ZanderData d;
        public HeartsBuffScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "HeartsBuff" }; } }
        public override string Mechanism { get { return "Fortify buff (Effects fold, Ticks LastTick); HeartRestoration: Healing 4 on LastTick (unverified)"; } }
        public override void OnRemoved(IKitContext ctx, KitObject o, string reason)
        {
            if (reason == "LastTick" && ctx.HasRite(o.Owner, d.HeartRestorationRite)) d.Heal(ctx, o, o.Target, d.HeartUp.Single("Healing"), "HeartRestoration (unverified)");
        }
    }

    /// <summary>Poof rite (no v410 evidence): a clone that ends spawns IllusionAreaObject (PoofExplosion: Damage 15 + Stun 0.75 within Radius 2.2) or,
    /// for ThePrestige, UltimateAreaObject (PoofExplosionUltimate 20 / 1 s / 2.5). The explosion object's hit is data (Damage, DebuffType).</summary>
    public sealed class PoofScript : KitScript
    {
        readonly ZanderData d;
        public PoofScript(ZanderData d) { this.d = d; }
        public override string[] Types { get { return new[] { "PoofExplosion", "PoofExplosionUltimate" }; } }
        public override string Mechanism { get { return "Explosion object: enemies within Radius take Damage and DebuffType (Stun) for DebuffDuration (unverified)"; } }
        public override void OnSpawn(IKitContext ctx, KitObject o) { Explode(ctx, d, o, o.Type, o.State.Vec("Position")); }
        /// <summary>Enemies (champions) within Radius (+body, post-move poses) of <paramref name="c"/>: Damage and DebuffType (Stun) for DebuffDuration.</summary>
        public static void Explode(IKitContext ctx, ZanderData d, KitObject o, RetailType ex, Vector2 c)
        {
            float r = ex.Single("Radius");
            foreach (var ch in ctx.Characters)
            {
                if (!ZanderData.Enemy(ch, o.Team) || d.IsClone(ch) || !d.IsCharacter(ch)) continue;
                Vector2 p; if (!ctx.TryPosition(ch.Id, out p)) p = ch.Position;
                if (V2.Dist(p, c) > r + ch.SpellCollisionRadius) continue;
                d.Damage(ctx, o, ch.Id, ex.Single("Damage"), "Poof");
                d.Buff(ctx, o, ch.Id, ex.TypeId("DebuffType"), ex.Single("DebuffDuration"), "Poof");
            }
        }
    }
}
