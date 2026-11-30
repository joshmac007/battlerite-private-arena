// Data-driven AreaObject (with and without the Ticks component), PBAoE and Beam timing
// (retail v410, specs/melee-throw-area.md section 3).
//   AreaObject + Ticks: pulse i (1..N) on the first tick k with age(k+1) &gt;= T_i, T_i = Duration * TickCurve^-1(i/N)
//     (linear TickCurve: i*Duration/N); removed on pulse N (DestroyAfterTicks) with payload {-1711836732: 1}.
//   AreaObject without Ticks, DestroyAfterDuration: removed on the first tick with age(k) &gt;= Duration (no payload).
//   Pulse shape: circle Radius + c.SpellCollisionRadius at Position; line areas (AreaType 0) a capsule over the segment.
//   PBAoE: Position = owner pos(S), Direction = owner AimDirection(S); impact on the first k &gt; S with age(k) &gt;= ImpactDelay
//     (S+1 for 0); removal on the first k with age(k) &gt;= Lingering.
//   Beam (Channeling buff): Direction turns toward the owner's aim; removed on the first k with age(k) &gt;= Duration unless interrupted.
using System;
using System.Collections.Generic;
using DataHost.Components;
using MathCore;

namespace DataHost.Strikes
{
    public sealed class AreaDef
    {
        public const int AreaObjectId = 274893508;
        public const int TicksRemovalKey = -1711836732;
        public readonly RetailType Type;
        public readonly bool HasTicks, DestroyAfterTicks, DestroyAfterDuration, TickOnImpact, IsLine;
        public readonly int TickCount, AreaType;
        public readonly float Duration, Radius, LineLength;
        public readonly CurveSampler TickCurve;
        public readonly Relation Affects;
        public readonly StrikeRule Rule;
        AreaDef(RetailType t)
        {
            Type = t; Rule = StrikeRules.Get(t.Id);
            HasTicks = t.Is("Ticks");
            TickCount = t.Int("TickCount"); Duration = t.Single("Duration");
            DestroyAfterTicks = t.Bool("DestroyAfterTicks"); DestroyAfterDuration = t.Bool("DestroyAfterDuration");
            TickOnImpact = t.Bool("TickOnImpact");
            TickCurve = HasTicks ? CurveSampler.For(t, "TickCurve") : null;
            AreaType = t.Enum("AreaType").Value; IsLine = AreaType == 0;
            float st = DefUtil.StateDefault(t, "Radius", 0);
            Radius = t.HasConst("Radius") ? t.Single("Radius") : st;
            LineLength = t.Single("Length", t.Single("Range"));
            Affects = t.Single("Healing") > 0 && t.Single("Damage") <= 0 && t.Single("DamagePerTick") <= 0 ? Relation.AlliesAndSelf : Relation.Enemies;
        }
        static readonly Dictionary<int, AreaDef> cache = new Dictionary<int, AreaDef>();
        public static AreaDef For(RetailType t) { AreaDef d; if (!cache.TryGetValue(t.Id, out d)) cache[t.Id] = d = new AreaDef(t); return d; }
        public static bool IsArea(RetailType t) { return t.Is(AreaObjectId); }

        /// <summary>Pulses due at an age (seconds): floor(N * TickCurve(age/Duration)), capped at N.</summary>
        public int PulsesDue(double ageSeconds)
        {
            if (TickCount <= 0 || Duration <= 0) return 0;
            double u = Math.Min(1, Math.Max(0, ageSeconds / Duration));
            double f = TickCurve != null ? TickCurve.Sample((float)u) : u;
            return Math.Min(TickCount, (int)Math.Floor(f * TickCount + 1e-4));
        }
    }

    public sealed class AreaTick
    {
        public int Millis;
        /// <summary>Pulse index fired this tick (1..N), 0 when none.</summary>
        public int Pulse;
        public readonly List<StrikeHit> Affected = new List<StrikeHit>();
        public bool Removed;
        /// <summary>Removal payload key/value (Ticks areas: {-1711836732: 1}); null for none.</summary>
        public KeyValuePair<int, int>? RemovalPayload;
    }

    /// <summary>
    /// One area. Host contract: create on its spawn tick (from a throw landing: Position = throw target, same tick), then call
    /// <see cref="Tick"/> on every later world tick before characters move, passing the next tick's clock when known.
    /// </summary>
    public sealed class AreaObject
    {
        public readonly AreaDef Def;
        public readonly EntityId Id, Owner;
        public readonly int Team, SpawnMillis;
        public readonly Vector2 Position, StartPosition, Direction;
        public readonly float Radius;
        public int Pulses { get; private set; }
        public bool Removed { get; private set; }

        public AreaObject(AreaDef def, EntityId id, EntityId owner, int team, Vector2 position, Vector2? start, Vector2? direction, float? syncedRadius, int nowMillis)
        {
            Def = def; Id = id; Owner = owner; Team = team; Position = position;
            StartPosition = start ?? position; Direction = V2.Norm(direction ?? new Vector2(1, 0));
            Radius = syncedRadius ?? def.Radius; SpawnMillis = nowMillis;
        }

        /// <summary>Segment for line areas: StartPosition is the centre when it differs from Position (FireWallLine); otherwise
        /// the line runs from Position along Direction for LineLength (inferred, open item).</summary>
        public void Segment(out Vector2 a, out Vector2 b)
        {
            if (V2.Dist(StartPosition, Position) > 1e-3) { a = Position; b = new Vector2(2 * StartPosition.X - Position.X, 2 * StartPosition.Y - Position.Y); }
            else { a = Position; b = new Vector2(Position.X + Direction.X * Def.LineLength, Position.Y + Direction.Y * Def.LineLength); }
        }

        public bool Inside(Vector2 c, float cr)
        {
            if (!Def.IsLine) return RetailGeometry.Circle(Position, Radius, c, cr);
            Vector2 a, b; Segment(out a, out b);
            return RetailGeometry.ThickLine(c, cr, a, b, Radius, false);
        }

        /// <param name="nextMillis">World clock of the following tick (Ticks areas test the age one tick ahead); -1 = now + 34 ms.</param>
        public AreaTick Tick(IWorldQuery w, int nextMillis = -1)
        {
            if (Removed) return null;
            int now = w.NowMillis;
            var r = new AreaTick { Millis = now };
            if (now <= SpawnMillis) return r;
            if (Def.HasTicks)
            {
                if (nextMillis < 0) nextMillis = now + StrikeClock.DefaultTickMillis;
                int due = Def.PulsesDue((nextMillis - SpawnMillis + 0.5) / 1000.0);
                if (due > Pulses)
                {
                    Pulses++; r.Pulse = Pulses;
                    Collect(w, r.Affected);
                    if (Def.DestroyAfterTicks && Pulses >= Def.TickCount) { r.Removed = Removed = true; r.RemovalPayload = new KeyValuePair<int, int>(AreaDef.TicksRemovalKey, 1); }
                }
            }
            else if (Def.DestroyAfterDuration && StrikeClock.Reached(now - SpawnMillis, Def.Duration)) r.Removed = Removed = true;
            return r;
        }

        public void Collect(IWorldQuery w, List<StrikeHit> into)
        {
            foreach (var c in w.Characters)
            {
                if (!DefUtil.Targetable(c)) continue;
                var rel = DefUtil.RelationOf(c, Team, Owner);
                if ((rel & Def.Affects) != 0 && Inside(c.Position, c.SpellCollisionRadius))
                    into.Add(new StrikeHit { Target = c.Id, Relation = rel, Distance = V2.Dist(c.Position, Position) });
            }
        }
    }

    public sealed class PBAoEDef
    {
        public readonly RetailType Type;
        public readonly float Radius, ImpactDelay, Lingering;
        PBAoEDef(RetailType t) { Type = t; Radius = t.Single("Radius"); ImpactDelay = t.Single("ImpactDelay"); Lingering = t.Single("Lingering"); }
        static readonly Dictionary<int, PBAoEDef> cache = new Dictionary<int, PBAoEDef>();
        public static PBAoEDef For(RetailType t) { PBAoEDef d; if (!cache.TryGetValue(t.Id, out d)) cache[t.Id] = d = new PBAoEDef(t); return d; }
        public static bool IsPBAoE(RetailType t) { return t.Is("PBAoE"); }
    }

    public sealed class PBAoETick { public int Millis; public bool Impact, Removed; public readonly List<StrikeHit> Affected = new List<StrikeHit>(); }

    /// <summary>Point-blank AoE. Spawn on the release tick; Tick every later tick. Impact affects every targetable character in
    /// Radius + SpellCollisionRadius (relation filtering is the effect's business; the hit lists both teams with relations).</summary>
    public sealed class PBAoE
    {
        public readonly PBAoEDef Def;
        public readonly EntityId Id, Owner;
        public readonly int Team, SpawnMillis;
        public readonly Vector2 Position, Direction;
        public bool Impacted { get; private set; }
        public bool Removed { get; private set; }
        public PBAoE(PBAoEDef def, EntityId id, EntityId owner, int team, Vector2 ownerPos, Vector2 aimDirection, int nowMillis)
        { Def = def; Id = id; Owner = owner; Team = team; Position = ownerPos; Direction = V2.Norm(aimDirection); SpawnMillis = nowMillis; }

        public PBAoETick Tick(IWorldQuery w)
        {
            if (Removed) return null;
            int now = w.NowMillis, age = now - SpawnMillis;
            var r = new PBAoETick { Millis = now };
            if (now <= SpawnMillis) return r;
            if (!Impacted && StrikeClock.Reached(age, Def.ImpactDelay))
            {
                Impacted = r.Impact = true;
                foreach (var c in w.Characters)
                    if (DefUtil.Targetable(c) && RetailGeometry.Circle(Position, Def.Radius, c.Position, c.SpellCollisionRadius))
                        r.Affected.Add(new StrikeHit { Target = c.Id, Relation = DefUtil.RelationOf(c, Team, Owner), Distance = V2.Dist(c.Position, Position) });
            }
            if (StrikeClock.Reached(age, Def.Lingering)) r.Removed = Removed = true;
            return r;
        }
    }

    /// <summary>Beam channel timing (AstralBeamBuff family): natural end tick and the per-tick Direction turn.</summary>
    public sealed class BeamTiming
    {
        public readonly RetailType Type;
        public readonly float Duration, RotationSpeed, Length, Radius;
        public readonly int SpawnMillis;
        public Vector2 Direction { get; private set; }
        public bool Ended { get; private set; }
        int lastMillis;
        public BeamTiming(RetailType t, float? syncedDuration, Vector2 aimDirection, int nowMillis)
        {
            Type = t; Duration = syncedDuration ?? t.Single("Duration"); RotationSpeed = t.Single("ChannelRotationSpeed");
            Length = t.Single("Length"); Radius = t.Single("Radius");
            Direction = V2.Norm(aimDirection); SpawnMillis = lastMillis = nowMillis;
        }
        /// <summary>Advance to <paramref name="nowMillis"/>: turn toward <paramref name="ownerAim"/> by at most RotationSpeed*dt (rad;
        /// 0 = snap). Returns true on the natural end tick (first age &gt;= Duration).</summary>
        public bool Tick(int nowMillis, Vector2 ownerAim)
        {
            float dt = (nowMillis - lastMillis) / 1000f; lastMillis = nowMillis;
            var target = V2.Norm(ownerAim);
            if (RotationSpeed <= 0) Direction = target;
            else
            {
                double a = Math.Atan2(Direction.Y, Direction.X), b = Math.Atan2(target.Y, target.X);
                double d = b - a; while (d > Math.PI) d -= 2 * Math.PI; while (d < -Math.PI) d += 2 * Math.PI;
                double step = RotationSpeed * StepScale * dt;   // StepScale settled by the gate
                a += Math.Abs(d) <= step ? d : Math.Sign(d) * step;
                Direction = new Vector2((float)Math.Cos(a), (float)Math.Sin(a));
            }
            if (!Ended && nowMillis > SpawnMillis && StrikeClock.Reached(nowMillis - SpawnMillis, Duration)) Ended = true;
            return Ended;
        }
        /// <summary>Diagnostic scale for the rotation step (rad per second per unit of ChannelRotationSpeed).</summary>
        public static double StepScale = Math.PI;
    }
}
