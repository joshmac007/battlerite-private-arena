// Data-driven Melee component (retail v410, specs/melee-throw-area.md section 1).
//   Spawn tick S: Position = owner pos(S), Direction = owner AimDirectionOffset(S).
//   Hit test once on S against pre-move poses (S-1): enemies (CollideWithEnemies/Allies), not IsDead/IsUnHitable,
//   retail CircleVsCone(Position, Radius, Direction, Angle full, c, c.SpellCollisionRadius)
//   (UseLineCollision: CircleVsThickLine(c, r, Position, Position + Direction*Range, Width, flatA)).
//   AreaMelee hits every candidate; otherwise one target chosen by <see cref="Melee.Selection"/>.
//   TargetsHit is complete in the spawn snapshot. Removal on the first tick k &gt; S with age(k) &gt;= MeleeLifeTime.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using MathCore;

namespace DataHost.Strikes
{
    /// <summary>Single-target choice among cone candidates (non-AreaMelee).</summary>
    public enum MeleeSelection
    {
        /// <summary>Candidates inside the InnerAngle cone first, then nearest (spec M8).</summary>
        InnerConeThenDistance,
        /// <summary>Candidates inside the InnerAngle cone first, then smallest angle off the direction.</summary>
        InnerConeThenAngle,
        Nearest,
        SmallestAngle,
        SmallestPerpendicular,
    }

    public sealed class MeleeDef
    {
        public const int MeleeId = 71616007;
        public readonly RetailType Type;
        public readonly float Radius, AngleDeg, InnerAngleDeg, LifeTime, Range, Width;
        public readonly bool AreaMelee, CollideWithEnemies, CollideWithAllies, UseLineCollision, IsGrip;
        public readonly StrikeRule Rule;
        /// <summary>Owner aim field the host passes as the direction: AimDirectionOffset (generic) or AimDirection (exception).</summary>
        public string AimField { get { return Rule != null && Rule.UseAimDirection ? "AimDirection" : "AimDirectionOffset"; } }
        MeleeDef(RetailType t)
        {
            Type = t;
            Radius = t.Single("Radius"); AngleDeg = t.Single("Angle"); InnerAngleDeg = t.Single("InnerAngle", 10);
            LifeTime = t.Single("MeleeLifeTime");
            AreaMelee = t.Bool("AreaMelee");
            CollideWithEnemies = t.Bool("CollideWithEnemies", true); CollideWithAllies = t.Bool("CollideWithAllies");
            UseLineCollision = t.Bool("UseLineCollision");
            Range = t.Single("Range", Radius); Width = t.Single("Width", Radius);
            IsGrip = t.Bool("IsGrip");
            Rule = StrikeRules.Get(t.Id);
        }
        static readonly Dictionary<int, MeleeDef> cache = new Dictionary<int, MeleeDef>();
        public static MeleeDef For(RetailType t) { MeleeDef d; if (!cache.TryGetValue(t.Id, out d)) cache[t.Id] = d = new MeleeDef(t); return d; }
        public static bool IsMelee(RetailType t) { return t.Is(MeleeId); }
    }

    /// <summary>
    /// One melee instance. Host contract: <see cref="Spawn"/> on the release tick with the owner's post-move pose and the
    /// world's pre-move character poses (IWorldQuery.Characters); then <see cref="Tick"/> on every later tick until it returns true.
    /// </summary>
    public sealed class Melee
    {
        /// <summary>Single-target rule (spec M8; settled by StrikesGate).</summary>
        public static MeleeSelection Selection = MeleeSelection.InnerConeThenDistance;
        /// <summary>Diagnostic: flat start cap for the line test (UseLineCollision).</summary>
        public static bool LineFlatStart = true;

        public readonly MeleeDef Def;
        public readonly EntityId Id, Owner;
        public readonly int Team, SpawnMillis;
        public readonly Vector2 Position, Direction;
        /// <summary>Hit list in selection order; sent as TargetsHit in the spawn snapshot and never changed.</summary>
        public readonly List<EntityId> TargetsHit = new List<EntityId>();
        /// <summary>Every candidate that passed the shape and filter test (before single-target selection).</summary>
        public readonly List<EntityId> Candidates = new List<EntityId>();
        public bool Removed { get; private set; }
        public int RemovalMillis { get; private set; }

        Melee(MeleeDef def, EntityId id, EntityId owner, int team, Vector2 pos, Vector2 dir, int now)
        { Def = def; Id = id; Owner = owner; Team = team; Position = pos; Direction = V2.Norm(dir); SpawnMillis = now; }

        /// <param name="ownerPos">Owner position at the spawn tick (after movement).</param>
        /// <param name="direction">Owner aim at the spawn tick from the field named by <see cref="MeleeDef.AimField"/>.</param>
        public static Melee Spawn(MeleeDef def, EntityId id, EntityId owner, int team, Vector2 ownerPos, Vector2 direction, IWorldQuery w)
        {
            var m = new Melee(def, id, owner, team, ownerPos, direction, w.NowMillis);
            m.Resolve(w);
            return m;
        }

        public bool InShape(Vector2 c, float cr)
        {
            if (Def.UseLineCollision)
                return RetailGeometry.ThickLine(c, cr, Position, new Vector2(Position.X + Direction.X * Def.Range, Position.Y + Direction.Y * Def.Range), Def.Width, LineFlatStart);
            return RetailGeometry.Cone(Position, Def.Radius, Direction, Def.AngleDeg, c, cr);
        }

        public bool Accepts(CharacterView c)
        {
            if (c.Id == Owner || !DefUtil.Targetable(c)) return false;
            bool enemy = c.Team != Team;
            return enemy ? Def.CollideWithEnemies : Def.CollideWithAllies;
        }

        void Resolve(IWorldQuery w)
        {
            var cand = new List<CharacterView>();
            foreach (var c in w.Characters) if (Accepts(c) && InShape(c.Position, c.SpellCollisionRadius)) cand.Add(c);
            foreach (var c in cand) Candidates.Add(c.Id);
            if (cand.Count == 0) return;
            if (Def.AreaMelee) { foreach (var c in cand.OrderBy(c => V2.Dist(c.Position, Position))) TargetsHit.Add(c.Id); return; }
            TargetsHit.Add(Pick(cand, Selection).Id);
        }

        public CharacterView Pick(List<CharacterView> cand, MeleeSelection rule)
        {
            Func<CharacterView, float> dist = c => V2.Dist(c.Position, Position);
            Func<CharacterView, float> ang = c => RetailGeometry.AngleDeg(Direction, new Vector2(c.Position.X - Position.X, c.Position.Y - Position.Y));
            Func<CharacterView, float> perp = c => Math.Abs((c.Position.X - Position.X) * Direction.Y - (c.Position.Y - Position.Y) * Direction.X);
            Func<CharacterView, int> inner = c => RetailGeometry.Cone(Position, Def.Radius, Direction, Def.InnerAngleDeg, c.Position, c.SpellCollisionRadius) ? 0 : 1;
            switch (rule)
            {
                case MeleeSelection.InnerConeThenAngle: return cand.OrderBy(inner).ThenBy(ang).First();
                case MeleeSelection.Nearest: return cand.OrderBy(dist).First();
                case MeleeSelection.SmallestAngle: return cand.OrderBy(ang).First();
                case MeleeSelection.SmallestPerpendicular: return cand.OrderBy(perp).First();
                default: return cand.OrderBy(inner).ThenBy(dist).First();
            }
        }

        /// <summary>Advance one world tick after the spawn tick. Returns true on the removal tick (no payload).</summary>
        public bool Tick(IWorldQuery w)
        {
            if (Removed) return true;
            int now = w.NowMillis;
            if (now > SpawnMillis && StrikeClock.Reached(now - SpawnMillis, Def.LifeTime)) { Removed = true; RemovalMillis = now; }
            return Removed;
        }
    }
}
