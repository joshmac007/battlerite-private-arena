// Data-driven Throw component (retail v410, specs/melee-throw-area.md section 2).
//   Spawn tick S: StartPosition = owner pos(S);
//   raw = Start + unit(AimDirection(S)) * clamp(AimLength(S), MinRange, MaxRange)   (AimDirection/AimLength, not *Offset)
//   TargetPosition = AimAssistance.GetValidPositionAlongLine(Start, raw, MapCollisionRadiusCheckSize, MaxRange)
//     with spawn barriers colliding only during the round countdown; no clamp against walls along the path.
//   Duration = TimeUntilHit (Min == Max in all observed data; otherwise lerp by distance, inferred).
//   Landing = removal on the first tick k &gt; S with age(k) &gt;= Duration (Duration 0: S+1). Effects in that snapshot:
//   circle at Target, Radius + c.SpellCollisionRadius, pre-move poses. Follow-up ObjectType/SpellToCreate/AreaSpell at Target.
using System;
using System.Collections.Generic;
using DataHost.Components;
using MathCore;

namespace DataHost.Strikes
{
    public sealed class ThrowDef
    {
        public const int ThrowId = 497338452;
        /// <summary>CastObject: BearTrapThrow / BearTrapThrowSecond -> BearTrap (v409 490/490 traps on the throw's removal tick),
        /// PlasmaPrisonThrow -> PlasmaPrison (3/3).</summary>
        public static readonly string[] FollowUpConstants = { "ObjectType", "SpellToCreate", "AreaSpell", "CastObject" };
        public readonly RetailType Type;
        public readonly float MinRange, MaxRange, TimeUntilHitMin, TimeUntilHitMax, Radius, CheckRadius, SideRange;
        public readonly bool SpawnPointReference;
        /// <summary>Object spawned at the target on landing (null when none) and the constant it came from.</summary>
        public readonly RetailType FollowUp; public readonly string FollowUpConstant;
        public readonly Relation Affects;
        public readonly StrikeRule Rule;
        ThrowDef(RetailType t)
        {
            Type = t; Rule = StrikeRules.Get(t.Id);
            MinRange = t.Single("MinRange"); MaxRange = t.Single("MaxRange");
            TimeUntilHitMin = t.Single("TimeUntilHitMin"); TimeUntilHitMax = t.Single("TimeUntilHitMax");
            Radius = t.Single("Radius"); CheckRadius = t.Single("MapCollisionRadiusCheckSize", 0.01f);
            SideRange = t.Single("Range");
            SpawnPointReference = t.Bool("SpawnPointReference", true);
            foreach (var n in FollowUpConstants) { var r = t.TypeRef(n); if (r != null) { FollowUp = r; FollowUpConstant = n; break; } }
            Affects = Rule != null && Rule.Affects.HasValue ? Rule.Affects.Value
                : t.Single("Healing") > 0 && t.Single("Damage") <= 0 ? Relation.AlliesAndSelf : Relation.Enemies;
        }
        static readonly Dictionary<int, ThrowDef> cache = new Dictionary<int, ThrowDef>();
        public static ThrowDef For(RetailType t) { ThrowDef d; if (!cache.TryGetValue(t.Id, out d)) cache[t.Id] = d = new ThrowDef(t); return d; }
        public static bool IsThrow(RetailType t) { return t.Is(ThrowId); }

        /// <summary>Synced Duration for a throw of this length (T5/T6).</summary>
        public float DurationFor(float distance)
        {
            if (TimeUntilHitMin == TimeUntilHitMax || MaxRange <= 0) return TimeUntilHitMax;
            float u = Math.Max(0, Math.Min(1, distance / MaxRange));   // inferred: no v410 observation (open item T6)
            return TimeUntilHitMin + (TimeUntilHitMax - TimeUntilHitMin) * u;
        }
    }

    public sealed class ThrowLanding
    {
        public int Millis;
        public Vector2 Target;
        public readonly List<StrikeHit> Affected = new List<StrikeHit>();
        /// <summary>Follow-up object to spawn on this tick with the throw's owner (null when the type names none).</summary>
        public RetailType FollowUp;
        /// <summary>Follow-up placement: Position (and StartPosition/Direction for line follow-ups).</summary>
        public Vector2 FollowUpPosition, FollowUpStart, FollowUpDirection;
    }

    /// <summary>
    /// One throw. Host contract: create on the release tick (<see cref="Spawn"/> or <see cref="FromSynced"/>), then call
    /// <see cref="Tick"/> once per later world tick before characters move; a non-null result is the landing/removal tick.
    /// </summary>
    public sealed class Throw
    {
        public readonly ThrowDef Def;
        public readonly EntityId Id, Owner;
        public readonly int Team, SpawnMillis;
        public Vector2 StartPosition { get; private set; }
        public Vector2 TargetPosition { get; private set; }
        /// <summary>Target before the validity clamp (diagnostics).</summary>
        public Vector2 RawTarget { get; private set; }
        public float Duration { get; private set; }
        /// <summary>Direction used for side placements (Position01/02): unit(AimDirection) at spawn.</summary>
        public Vector2 AimDirection { get; private set; }
        public ThrowLanding Landing { get; private set; }
        public bool Removed { get { return Landing != null; } }

        Throw(ThrowDef def, EntityId id, EntityId owner, int team, int now) { Def = def; Id = id; Owner = owner; Team = team; SpawnMillis = now; }

        /// <summary>Data-driven spawn from the owner's pose and aim on the release tick. <paramref name="map"/> may be null (no validity clamp).</summary>
        public static Throw Spawn(ThrowDef def, EntityId id, EntityId owner, int team, Vector2 ownerPos, Vector2 aimDirection, float aimLength, StrikeMap map, int nowMillis)
        {
            var t = new Throw(def, id, owner, team, nowMillis);
            var d = V2.Norm(aimDirection);
            float len = Math.Min(Math.Max(aimLength, def.MinRange), def.MaxRange);
            t.AimDirection = d;
            t.StartPosition = ownerPos;
            t.RawTarget = new Vector2(ownerPos.X + d.X * len, ownerPos.Y + d.Y * len);
            t.TargetPosition = map != null && def.MaxRange > 0 ? map.ValidPositionAlongLine(ownerPos, t.RawTarget, def.CheckRadius, def.MaxRange) : t.RawTarget;
            t.Duration = def.DurationFor(V2.Dist(t.StartPosition, t.TargetPosition));
            return t;
        }

        /// <summary>Seed from synced spawn fields (or host-given points for TargetFromHost rules). Duration null = derive from the data.</summary>
        public static Throw FromSynced(ThrowDef def, EntityId id, EntityId owner, int team, Vector2 start, Vector2 target, float? duration, Vector2 aimDirection, int nowMillis)
        {
            var t = new Throw(def, id, owner, team, nowMillis);
            t.StartPosition = start; t.TargetPosition = target; t.RawTarget = target; t.AimDirection = V2.Norm(aimDirection);
            t.Duration = duration ?? def.DurationFor(V2.Dist(start, target));
            return t;
        }

        /// <summary>Side points sent by line throws (FireWall Position01/02): Target -/+ Right(aim) * Range.</summary>
        public Vector2 Position01 { get { var r = V2.Right(AimDirection); return new Vector2(TargetPosition.X - r.X * Def.SideRange, TargetPosition.Y - r.Y * Def.SideRange); } }
        public Vector2 Position02 { get { var r = V2.Right(AimDirection); return new Vector2(TargetPosition.X + r.X * Def.SideRange, TargetPosition.Y + r.Y * Def.SideRange); } }

        public ThrowLanding Tick(IWorldQuery w)
        {
            if (Landing != null) return null;
            int now = w.NowMillis;
            if (now <= SpawnMillis || !StrikeClock.Reached(now - SpawnMillis, Duration)) return null;
            var l = new ThrowLanding { Millis = now, Target = TargetPosition, FollowUp = Def.FollowUp };
            foreach (var c in w.Characters)
            {
                if (!DefUtil.Targetable(c)) continue;
                var rel = DefUtil.RelationOf(c, Team, Owner);
                if ((rel & Def.Affects) == 0) continue;
                if (RetailGeometry.Circle(TargetPosition, Def.Radius, c.Position, c.SpellCollisionRadius))
                    l.Affected.Add(new StrikeHit { Target = c.Id, Relation = rel, Distance = V2.Dist(c.Position, TargetPosition) });
            }
            if (l.FollowUp != null)
            {
                if (Def.Rule != null && Def.Rule.LineFollowUp) { l.FollowUpPosition = Position01; l.FollowUpStart = TargetPosition; l.FollowUpDirection = V2.Right(AimDirection); }
                else { l.FollowUpPosition = TargetPosition; l.FollowUpStart = TargetPosition; l.FollowUpDirection = AimDirection; }
            }
            Landing = l;
            return l;
        }
    }
}
