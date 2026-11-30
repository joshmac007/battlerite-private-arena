// KitApi: the minimal contract between per-object kit scripts (dataserver/Kits/<Champion>/) and a host (MatchSim, a replay gate).
//
// A kit script holds only the bespoke residue of one or more retail object types: the behaviour the shared components
// (Projectile, Strikes, Movement, Effects, Cast, Rites) do not produce from data. Scripts never mutate the world. They read
// the world through IKitContext and emit KitEffect records (damage, energy, shield, buff applications, knockbacks, spawns,
// removals, ability swaps). The host applies them with its own libraries (DamageResolver, BuffSystem, Displacement, ...),
// so a replay gate can compare the same records against a recording instead.
//
// Host contract (all hooks are optional per script):
//   OnSpawn(ctx, obj)            the tick the object enters the world (after the cast pipeline created it)
//   OnTick(ctx, obj)             every world tick while the object lives, spawn tick included, before characters move
//   OnHit(ctx, obj, target, at)  a component reported a character contact (projectile hit at its position `at`, dash contact found
//                                by the host with Displacement.FindContact)
//   OnMoved(ctx, obj)            after the tick's character motion (TryPosition returns post-move poses; Characters stay pre-move):
//                                travelling objects test their swept path here
//   OnRemoved(ctx, obj, why)     the tick the object leaves the world (landing, expiry, consumed, hit); post-move poses;
//                                `why` is one of the KitRemoveReason names
//   OnNegated(ctx, obj, a, hit)  (buff scripts) the holder's shield/counter/block buff `obj` negated a hit from `a`
//   OnHolderHit(ctx, obj, a, hit)(buff scripts) the holder of buff `obj` took a direct hit from `a` (after damage applied)
// Effects emitted from OnMoved are applied on the same tick (post-move poses: channel starts, pulls).
// Registration: KitRegistry.Register(typeId, script); a kit exposes one static Install(RetailCatalog) that registers its
// scripts and any family exception rules (ProjectileRules / StrikeRules / DisplacementRules) it needs.
//
// Build: this file alone is bin/DataHost.KitApi.dll (build_kitapi.ps1). Every kit DLL references it, never compiles it in, so all
// kits share one KitRegistry. Changes here must stay additive (new members/enum values appended at the end; no IKitContext members:
// gates implement it). Optional host capabilities go through IKitWorld + the KitContextExtensions methods (ctx.TryCharacter,
// ctx.ObjectsOn, ...), which fall back to "unknown" on hosts that do not implement them. Host obligations: Kits/HOST-CONTRACT.md.
using System;
using System.Collections.Generic;
using DataHost.Components;
using MathCore;

namespace DataHost.Kits
{
    public enum KitEffectKind
    {
        /// <summary>Target loses Amount (shield first). Source = attacker champion (its Damage stat rises by the absorbed + lost amount).</summary>
        Damage,
        Heal,
        /// <summary>Target (an attacker) gains Amount energy.</summary>
        Energy,
        /// <summary>Target gains Amount shield for Duration (FireWard-style shield buffs).</summary>
        Shield,
        /// <summary>Apply buff TypeId on Target (Duration 0 = resolved from data); replacement rules are the BuffSystem's.</summary>
        ApplyBuff,
        /// <summary>Remove a live buff TypeId from Target (consumed empower, broken shield).</summary>
        RemoveBuff,
        /// <summary>Displacement TypeId on Target along Direction for Amount metres over Duration (Knockback 39 or a source KnockbackType).
        /// The host takes P0 = the target's pose on the spawn tick (post-move; movement spec 6.1); Position is the pre-move estimate.</summary>
        Knockback,
        /// <summary>Spawn object TypeId (Position/Direction/Target as the type needs: projectile start+dir, travel target, area start).</summary>
        Spawn,
        /// <summary>The script ends its own object (Note = reason, e.g. "DashHit", "LastTick").</summary>
        RemoveSelf,
        /// <summary>Champion Target's ability slot (Amount = slot index) becomes TypeId (0 = restore the slot's default).</summary>
        SwapAbility,
        /// <summary>Champion Target's cooldown of ability TypeId shrinks by Amount seconds.</summary>
        ReduceCooldown,
        // ---- additive (2026-11-29); hosts that do not know a kind ignore it (see HOST-CONTRACT.md)
        /// <summary>Extend a live buff: TypeId on Target (or the buff object Subject) gains Amount seconds of Duration; Duration &gt; 0 caps the
        /// buff's total Duration (StaticHammers: +BonusDuration up to MaxDuration). Amount 0 with Note "Refresh" resets the remaining time
        /// to the full Duration in place (SoulBind; no new entity).</summary>
        ExtendBuff,
        /// <summary>Change a synced state field of another live object Subject (a buff entity, area, clone): Note = state name; Amount = delta
        /// added to a float/int field, or Payload holds absolute values to set (FrostDebuff.FrostFactor += x). The host clamps and syncs.</summary>
        ModifyState,
        /// <summary>Champion Target gains Amount charge progress on ability TypeId (Solar Energy seconds, Rage points; AbilitySystem
        /// AddChargedProgress). Note may name a resource field ("Rage", "JusticeCharge") when the progress is a champion resource.</summary>
        ChargeProgress,
        /// <summary>Champion Target pays Amount energy (Amount &gt; 0; channel drains such as AstralBeam). Energy with a negative Amount means
        /// the same and stays allowed.</summary>
        EnergyCost,
    }

    /// <summary>
    /// OnRemoved reason vocabulary. Hosts pass one of these names (case-sensitive); scripts compare against the constants.
    /// Mapping from host-internal reasons is in HOST-CONTRACT.md.
    /// </summary>
    public static class KitRemoveReason
    {
        /// <summary>Lifetime / Duration ran out; retail removal payload Duration=True.</summary>
        public const string Duration = "Duration";
        /// <summary>Ended without a payload and without another listed cause (hosts that cannot tell Duration from other ends send this).</summary>
        public const string Expired = "Expired";
        /// <summary>Ticks component finished (DestroyAfterTicks) or a script ended itself on its last tick.</summary>
        public const string LastTick = "LastTick";
        /// <summary>The object hit a character and was consumed (projectile hit, dash contact).</summary>
        public const string Hit = "Hit";
        /// <summary>The object hit map geometry (projectile/travel into a wall).</summary>
        public const string Wall = "Wall";
        /// <summary>A projectile reached its range end / a throw or leap landed.</summary>
        public const string RangeEnd = "RangeEnd";
        public const string Landed = "Landed";
        /// <summary>A newer application of the same buff or a recast replaced it.</summary>
        public const string Replaced = "Replaced";
        /// <summary>The owner's cast/channel was interrupted (stun, silence, cancel, movement ability).</summary>
        public const string Interrupted = "Interrupted";
        /// <summary>The object's target or holder left the world or died.</summary>
        public const string TargetGone = "TargetGone";
        /// <summary>Early removal by damage without payload (DestroyOnDamage, shield absorbed to 0).</summary>
        public const string Broken = "Broken";
        /// <summary>A counter/block buff consumed by the hit it negated.</summary>
        public const string Blocked = "Blocked";
        /// <summary>A trap/conditional buff fired its effect and ended.</summary>
        public const string Triggered = "Triggered";
        /// <summary>Consumed by another ability (empower used, mark detonated).</summary>
        public const string Consumed = "Consumed";
        /// <summary>Cleansed / dispelled by an effect.</summary>
        public const string Dispelled = "Dispelled";
        /// <summary>The script emitted RemoveSelf (its Note, when set, is passed instead).</summary>
        public const string Script = "Script";
        /// <summary>Removed by the host for any other reason (round end, discard).</summary>
        public const string Removed = "removed";
        public static readonly string[] All = { Duration, Expired, LastTick, Hit, Wall, RangeEnd, Landed, Replaced, Interrupted, TargetGone, Broken, Blocked, Triggered, Consumed, Dispelled, Script, Removed };
    }

    /// <summary>How an incoming hit reached the holder of a buff (OnNegated / OnHolderHit).</summary>
    public struct KitHitInfo
    {
        /// <summary>Attacking champion (or object owner) and the object that delivered the hit (projectile, melee, area); default when unknown.</summary>
        public EntityId Source, SourceObject;
        /// <summary>Retail type id of SourceObject and the ability that created it.</summary>
        public int SourceType, AbilityType;
        /// <summary>Damage the hit dealt (OnHolderHit, after shields) or would have dealt (OnNegated).</summary>
        public float Amount;
        public bool IsMelee, IsProjectile, IsArea;
        /// <summary>Contact point (projectile position, melee origin) when known.</summary>
        public Vector2 At;
    }

    /// <summary>Vitals and identity of a character, for scripts (ctx.TryCharacter). CharacterView already carries TypeId/Team/pose.</summary>
    public struct KitCharacterInfo
    {
        public EntityId Id;
        public int TypeId, Team;
        public float Health, MaxHealth, MaxRecoveryHealth, Shield, Energy;
        public bool IsDead;
    }

    /// <summary>
    /// Optional host capabilities beyond IKitContext. A host implements it on the same object it passes as IKitContext; scripts reach it through
    /// KitContextExtensions so they keep working (with "unknown" answers) on hosts that do not.
    /// </summary>
    public interface IKitWorld
    {
        /// <summary>Vitals of any character this tick (pre-move); false when unknown.</summary>
        bool TryCharacter(EntityId id, out KitCharacterInfo info);
        /// <summary>Live script-visible objects (kit objects, scripted buffs, and plain host objects wrapped as KitObject with their synced State)
        /// filtered by owner / buff holder (Target) / type; default(EntityId) or 0 = any.</summary>
        IEnumerable<KitObject> Objects(EntityId owner, EntityId target, int typeId);
        bool TryObject(EntityId id, out KitObject obj);
        /// <summary>True when <paramref name="target"/> holds a counter/block/negate buff that would negate a hit by <paramref name="attacker"/>
        /// delivered by an object of <paramref name="sourceType"/> (0 = any direct hit).</summary>
        bool IsCountering(EntityId target, EntityId attacker, int sourceType);
    }

    /// <summary>IKitContext helpers that use IKitWorld when the host implements it.</summary>
    public static class KitContextExtensions
    {
        public static bool TryCharacter(this IKitContext ctx, EntityId id, out KitCharacterInfo info)
        {
            var w = ctx as IKitWorld; if (w != null) return w.TryCharacter(id, out info);
            info = default(KitCharacterInfo); return false;
        }
        /// <summary>Current health, or null when the host does not expose vitals.</summary>
        public static float? HealthOf(this IKitContext ctx, EntityId id) { KitCharacterInfo i; return ctx.TryCharacter(id, out i) ? i.Health : (float?)null; }
        public static float? MaxRecoveryHealthOf(this IKitContext ctx, EntityId id) { KitCharacterInfo i; return ctx.TryCharacter(id, out i) ? i.MaxRecoveryHealth : (float?)null; }
        /// <summary>Character type id (CharacterView.TypeId), or 0 when unknown.</summary>
        public static int TypeIdOf(this IKitContext ctx, EntityId id) { foreach (var c in ctx.Characters) if (c.Id == id) return c.TypeId; return 0; }
        /// <summary>Live objects attached to <paramref name="target"/> (buffs whose holder is target) of <paramref name="typeId"/> (0 = any).</summary>
        public static IEnumerable<KitObject> ObjectsOn(this IKitContext ctx, EntityId target, int typeId = 0)
        {
            var w = ctx as IKitWorld; return w != null ? w.Objects(default(EntityId), target, typeId) : new KitObject[0];
        }
        /// <summary>Live objects owned by <paramref name="owner"/> of <paramref name="typeId"/> (0 = any).</summary>
        public static IEnumerable<KitObject> ObjectsOwnedBy(this IKitContext ctx, EntityId owner, int typeId = 0)
        {
            var w = ctx as IKitWorld; return w != null ? w.Objects(owner, default(EntityId), typeId) : new KitObject[0];
        }
        public static bool TryObject(this IKitContext ctx, EntityId id, out KitObject obj)
        {
            var w = ctx as IKitWorld; if (w != null) return w.TryObject(id, out obj);
            obj = null; return false;
        }
        /// <summary>Counter-buff filter for scripts that pick targets themselves; false when the host does not know.</summary>
        public static bool IsCountering(this IKitContext ctx, EntityId target, EntityId attacker, int sourceType = 0)
        {
            var w = ctx as IKitWorld; return w != null && w.IsCountering(target, attacker, sourceType);
        }
        /// <summary>Stack count of the first live buff <paramref name="typeId"/> on target (0 = none).</summary>
        public static int StacksOf(this IKitContext ctx, EntityId target, int typeId)
        {
            foreach (var b in ctx.BuffsOn(target)) if (b.TypeId == typeId) return b.Stacks; return 0;
        }
    }

    /// <summary>
    /// Retail Ticks component timing (Effects B7), shared by kits: TickOnImpact fires at k*D/(n-1) (first at age 0), otherwise at (k+1)*D/n;
    /// a tick fires on the world tick where age + look-ahead &gt;= its time - epsilon (the component looks ahead one frame, ctx.FrameMillis).
    /// Progress is kept in o.Scratch["ticks"].
    /// </summary>
    public static class KitTicks
    {
        /// <summary>Time (s after spawn) of tick <paramref name="k"/> (0-based).</summary>
        public static float TimeOf(int k, float duration, int count, bool onImpact)
        {
            return onImpact ? (count <= 1 ? 0 : k * duration / (count - 1)) : (k + 1) * duration / count;
        }
        /// <summary>Number of ticks that fire this world tick (usually 0 or 1). <paramref name="lookAheadMillis"/> &lt; 0 = ctx.FrameMillis.</summary>
        public static int Due(KitObject o, IKitContext ctx, float duration, int count, bool onImpact, bool skipSpawnTick, int lookAheadMillis = -1, float epsilonMs = 0.5f)
        {
            if (count <= 0) return 0;
            if (skipSpawnTick && ctx.NowMillis <= o.SpawnMillis) return 0;
            int done = o.Get("ticks", 0), fired = 0;
            float look = (ctx.NowMillis - o.SpawnMillis + (lookAheadMillis < 0 ? ctx.FrameMillis : lookAheadMillis)) / 1000f;
            float eps = epsilonMs / 1000f;
            while (done < count)
            {
                if (look < TimeOf(done, duration, count, onImpact) - eps) break;
                done++; fired++;
            }
            o.Scratch["ticks"] = done;
            return fired;
        }
        /// <summary>Ticks already fired (o.Scratch["ticks"]).</summary>
        public static int Done(KitObject o) { return o.Get("ticks", 0); }
        /// <summary>The previous frame length as seen by this object (now - the world clock of its previous call; ctx.FrameMillis on the first).
        /// Records the clock in o.Scratch["tickPrevNow"]; call once per tick.</summary>
        public static int PreviousFrameMillis(KitObject o, IKitContext ctx)
        {
            int prev = o.Get("tickPrevNow", 0); o.Scratch["tickPrevNow"] = ctx.NowMillis;
            return prev > 0 && prev < ctx.NowMillis ? ctx.NowMillis - prev : ctx.FrameMillis;
        }
    }

    /// <summary>One predicted consequence. Unused fields stay default.</summary>
    public struct KitEffect
    {
        public KitEffectKind Kind;
        public EntityId Source, Target;
        public int TypeId, AbilityType;
        public float Amount, Duration;
        public Vector2 Position, Direction;
        /// <summary>Object that caused it (the script's object), for hosts that attribute damage per object.</summary>
        public EntityId Cause;
        public string Note;
        // ---- additive (2026-11-29)
        /// <summary>ApplyBuff: stack count to apply (0 = the host's default single application); for stacking buffs the host writes the synced
        /// Stacks state (clamped to MaxStacks).</summary>
        public int Stacks;
        /// <summary>The object an effect acts on when it is not a character: ModifyState / ExtendBuff target object (a buff entity, area, clone).</summary>
        public EntityId Subject;
        /// <summary>Extra synced fields for the created/changed object (Spawn: init state such as Health, LerpFactor, IsLesserBurrow;
        /// Knockback: LerpFactor; ApplyBuff: primary magnitude such as FrostFactor, ShieldAmount; ModifyState: absolute values). Null = none.</summary>
        public StateBag Payload;
        /// <summary>Set one Payload field (creates the bag): <c>ctx.Emit(new KitEffect { ... }.With("LerpFactor", 0.4f));</c></summary>
        public KitEffect With(string field, object value) { if (Payload == null) Payload = new StateBag(); Payload[field] = value; return this; }
        public override string ToString() { return Kind + " " + Target + (TypeId != 0 ? " type " + TypeId : "") + (Amount != 0 ? " " + Amount : "") + (Note != null ? " (" + Note + ")" : ""); }
    }

    /// <summary>A live buff as a script sees it.</summary>
    public struct KitBuffView
    {
        public EntityId Id, Owner, Target;
        public int TypeId, CreateMillis;
        public float Duration;
        /// <summary>Synced Stacks of a stacking buff (Static, RadiantShieldBuff); 1 for a live non-stacking buff, 0 when the host does not report it.</summary>
        public int Stacks;
    }

    /// <summary>One live object driven by a script. State is seeded from the type's defaults and the synced spawn fields.</summary>
    public sealed class KitObject
    {
        public RetailType Type;
        public EntityId Id, Owner, Target;
        public int Team, SpawnMillis, AbilityType;
        public StateBag State;
        /// <summary>The family component instance the host runs for this object (Projectile, Throw, Displacement, ...), if any.</summary>
        public object Component;
        /// <summary>Script scratch (hit lists, last application times, next tick index). Not synced.</summary>
        public readonly Dictionary<string, object> Scratch = new Dictionary<string, object>(StringComparer.Ordinal);
        public float AgeSeconds(int nowMillis) { return (nowMillis - SpawnMillis) / 1000f; }
        public T Get<T>(string k, T def) { object o; return Scratch.TryGetValue(k, out o) && o is T ? (T)o : def; }
    }

    /// <summary>What a script may ask of the host during a tick. Character poses are the pre-move poses of this tick.</summary>
    public interface IKitContext : IWorldQuery
    {
        RetailCatalog Catalog { get; }
        /// <summary>Battlerite (Upgrade type id) equipped by a champion.</summary>
        bool HasRite(EntityId champion, int riteTypeId);
        IEnumerable<KitBuffView> BuffsOn(EntityId target);
        /// <summary>Current (pre-move) pose of any character; false when unknown.</summary>
        bool TryPosition(EntityId id, out Vector2 pos);
        /// <summary>Champion aim direction as the server holds it this tick (null = unknown).</summary>
        Vector2? AimOf(EntityId champion);
        /// <summary>This tick's frame time in ms (next world clock - now; the Ticks component looks ahead by it).</summary>
        int FrameMillis { get; }
        void Emit(KitEffect e);
    }

    public abstract class KitScript
    {
        /// <summary>Retail type names this script drives.</summary>
        public abstract string[] Types { get; }
        /// <summary>One line: what is bespoke and which component does the rest.</summary>
        public abstract string Mechanism { get; }
        public virtual void OnSpawn(IKitContext ctx, KitObject o) { }
        public virtual void OnTick(IKitContext ctx, KitObject o) { }
        public virtual void OnHit(IKitContext ctx, KitObject o, CharacterView target, Vector2 at) { }
        public virtual void OnMoved(IKitContext ctx, KitObject o) { }
        public virtual void OnRemoved(IKitContext ctx, KitObject o, string reason) { }
        /// <summary>Buff scripts: this shield / counter / block buff negated a hit on its holder (ElectricShield, Parry, DivineShield).
        /// Hosts call it instead of applying the hit; the script emits the counter's consequences (and RemoveSelf when consumed).</summary>
        public virtual void OnNegated(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit) { }
        /// <summary>Buff scripts: the holder of this buff took a direct hit (after damage applied): Barbed Husk retaliation, Soul Bind share.</summary>
        public virtual void OnHolderHit(IKitContext ctx, KitObject o, CharacterView attacker, KitHitInfo hit) { }
    }

    public static class KitRegistry
    {
        static readonly Dictionary<int, KitScript> byId = new Dictionary<int, KitScript>();
        public static void Register(int typeId, KitScript s) { byId[typeId] = s; }
        public static KitScript Get(int typeId) { KitScript s; return byId.TryGetValue(typeId, out s) ? s : null; }
        public static IEnumerable<KeyValuePair<int, KitScript>> All { get { return byId; } }
        /// <summary>Register <paramref name="s"/> for every catalog type named in s.Types.</summary>
        public static void RegisterByName(RetailCatalog cat, KitScript s)
        {
            foreach (var n in s.Types) foreach (var t in cat.FindAll(n)) Register(t.Id, s);
        }
    }

    /// <summary>
    /// Shared on-hit vocabulary read from the hitting object's constants (Damage, Healing, EnergyGain, BuffType, Knockback*, Slow*,
    /// StunDuration). This is data, not per-object code; scripts call it and add their bespoke part.
    /// </summary>
    public sealed class HitVocabulary
    {
        public float Damage, Healing, EnergyGain, KnockbackRange, KnockbackDuration, SlowFactor, SlowDuration, StunDuration;
        public int BuffType, KnockbackType, SlowType;
        public static HitVocabulary From(RetailType t)
        {
            return new HitVocabulary
            {
                Damage = t.Single("Damage"), Healing = t.Single("Healing"), EnergyGain = t.Single("EnergyGain"),
                BuffType = t.TypeId("BuffType"), KnockbackType = t.TypeId("KnockbackType"), KnockbackRange = t.Single("KnockbackRange"),
                KnockbackDuration = t.Single("KnockbackDuration"), SlowType = t.TypeId("SlowType"), SlowFactor = t.Single("SlowFactor"),
                SlowDuration = t.Single("SlowDuration"), StunDuration = t.Single("StunDuration"),
            };
        }
        /// <summary>Emit damage + energy (+ buff, slow, knockback along <paramref name="push"/>) for one enemy hit.</summary>
        public void Emit(IKitContext ctx, KitObject o, CharacterView target, Vector2 push, bool buff = true, float extraDamage = 0)
        {
            if (Damage + extraDamage > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Damage, Source = o.Owner, Target = target.Id, Amount = Damage + extraDamage, Cause = o.Id, AbilityType = o.AbilityType });
            if (EnergyGain > 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.Energy, Source = o.Owner, Target = o.Owner, Amount = EnergyGain, Cause = o.Id });
            if (buff && BuffType != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target.Id, TypeId = BuffType, Duration = StunDuration, Cause = o.Id, AbilityType = o.AbilityType });
            if (SlowType != 0) ctx.Emit(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = o.Owner, Target = target.Id, TypeId = SlowType, Duration = SlowDuration, Amount = SlowFactor, Cause = o.Id, AbilityType = o.AbilityType, Note = "Slow" });
            if (KnockbackType != 0 && KnockbackRange > 0)
            {
                var d = V2.Norm(push);
                ctx.Emit(new KitEffect { Kind = KitEffectKind.Knockback, Source = o.Owner, Target = target.Id, TypeId = KnockbackType, Duration = KnockbackDuration,
                    Position = target.Position + d * KnockbackRange, Direction = d, Amount = KnockbackRange, Cause = o.Id, AbilityType = o.AbilityType });
            }
        }
    }
}
