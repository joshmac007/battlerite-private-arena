// Shared pieces for the Melee / Throw / AreaObject / PBAoE / Beam components (dataserver/specs/melee-throw-area.md).
// Geometry is the retail MathCore.GeometryMath (CircleVsCone, CircleVsThickLine, CircleVsCircle) and the retail
// CollisionLibrary.AimAssistance on the arena .clg; nothing is re-implemented.
using System;
using System.Collections.Generic;
using System.IO;
using CollisionLibrary;
using CollisionLibrary.SpatialMapCollision;
using DataHost.Components;
using MathCore;

namespace DataHost.Strikes
{
    /// <summary>Who an effect applies to (relative to the object's team and owner).</summary>
    [Flags]
    public enum Relation { None = 0, Enemies = 1, Allies = 2, Self = 4, AlliesAndSelf = Allies | Self }

    /// <summary>A character the object affected on a tick (landing, pulse, impact).</summary>
    public struct StrikeHit
    {
        public EntityId Target;
        public Relation Relation;
        public float Distance;
        public override string ToString() { return Target + "(" + Relation + ")"; }
    }

    /// <summary>Retail age arithmetic: object age runs on the world snapshot clock (ms). A threshold of T seconds is met when
    /// age &gt;= T*1000 - 0.5 (ages are integer ms on the wire clock).</summary>
    public static class StrikeClock
    {
        /// <summary>Nominal snapshot spacing (ms) used when the host does not supply the next tick's clock.</summary>
        public const int DefaultTickMillis = 34;
        public static bool Reached(int ageMillis, double seconds) { return ageMillis >= seconds * 1000.0 - 0.5; }
    }

    /// <summary>Thin wrappers over the retail shared geometry (MergedShared.dll MathCore.GeometryMath).</summary>
    public static class RetailGeometry
    {
        const float Deg = (float)(Math.PI / 180.0);
        /// <summary>Retail CircleVsCone; <paramref name="angleDeg"/> is the full opening angle (retail probe).</summary>
        public static bool Cone(Vector2 pos, float radius, Vector2 dir, float angleDeg, Vector2 c, float cr)
        { return GeometryMath.CircleVsCone(pos, radius, dir, angleDeg * Deg, c, cr); }
        /// <summary>Retail CircleVsThickLine; thickness is a half width (capsule radius); flatA flattens the start cap.</summary>
        public static bool ThickLine(Vector2 c, float cr, Vector2 a, Vector2 b, float thickness, bool flatA)
        { return GeometryMath.CircleVsThickLine(c, cr, a, b, thickness, flatA); }
        public static bool Circle(Vector2 a, float ar, Vector2 b, float br)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y, r = ar + br;
            return dx * dx + dy * dy <= r * r;
        }
        public static float AngleDeg(Vector2 a, Vector2 b)
        {
            a = V2.Norm(a); b = V2.Norm(b);
            return (float)(Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(a, b)))) * 180 / Math.PI);
        }
    }

    /// <summary>
    /// Static map for throw target validity: retail StaticCollisionSolver + AimAssistance on the arena .clg.
    /// Round-phase barrier state goes through the retail StaticCollisionSolver.ToggleCollision (by flag).
    /// </summary>
    public sealed class StrikeMap
    {
        readonly StaticCollisionSolver<int> solver;
        readonly AimAssistance<int> aim;
        public readonly string Guid;
        bool barriers = true; bool lowBlock = true;
        public StrikeMap(string gameRoot, string guid)
        {
            Guid = guid;
            var geo = StaticCollisionSolver<int>.LoadLevelGeometry(Path.Combine(gameRoot, "Battlerite", "Maps", guid + ".clg"), false);
            solver = new StaticCollisionSolver<int>(new PhysicsEntityContainer<int>(8));
            solver.SetLevelGeometry(geo);
            aim = new AimAssistance<int>(new Random(1), solver);
        }
        /// <summary>Spawn barriers (SpawnBlock) collide only while the round countdown holds teams in their rooms.</summary>
        public bool SpawnBarriersUp
        {
            get { return barriers; }
            set { if (value != barriers) { solver.ToggleCollision(GeometryCollisionFlags.SpawnBlock, value); barriers = value; } }
        }
        /// <summary>Diagnostic: LowBlock participation in the target validity check (retail default: on).</summary>
        public bool LowBlockCollides
        {
            get { return lowBlock; }
            set { if (value != lowBlock) { solver.ToggleCollision(GeometryCollisionFlags.LowBlock, value); lowBlock = value; } }
        }
        /// <summary>Retail StaticCollisionSolver.CheckCircleCollision with the given ignore flags (toggled flags also apply).</summary>
        public bool InCollision(Vector2 pos, float radius, int ignoreFlags) { return solver.CheckCircleCollision(pos, radius, (GeometryCollisionFlags)ignoreFlags); }
        /// <summary>Retail AimAssistance.GetValidPositionAlongLine.</summary>
        public Vector2 ValidPositionAlongLine(Vector2 start, Vector2 target, float radius, float maxRange, float err = 0.1f, float maxErr = 0.1f)
        { return aim.GetValidPositionAlongLine(start, target, radius, maxRange, err, maxErr); }
    }

    /// <summary>
    /// Per-object exception hook for the strike components (registry keyed by type id). Generic data-driven behaviour is the
    /// default; a rule overrides only what replay evidence says differs. <see cref="Modeled"/> false marks known gaps.
    /// </summary>
    public class StrikeRule
    {
        public string Name, Note;
        public bool Modeled = true;
        /// <summary>Melee: aim from the owner's AimDirection instead of AimDirectionOffset (ParryCounterattack, settled by the gate 11/11 vs 9/11).</summary>
        public bool UseAimDirection;
        /// <summary>Throw: start/target are given by the host (spawn point of a clone), not derived from the owner's aim.</summary>
        public bool TargetFromHost;
        /// <summary>Throw: affected relation override (default from Healing/Damage constants).</summary>
        public Relation? Affects;
        /// <summary>Throw: the follow-up object (AreaSpell) is placed as a line across the aim (Position01/Position02).</summary>
        public bool LineFollowUp;
    }

    public static class StrikeRules
    {
        static readonly Dictionary<int, StrikeRule> byId = new Dictionary<int, StrikeRule>();
        public static void Register(int typeId, StrikeRule r) { byId[typeId] = r; }
        public static StrikeRule Get(int typeId) { StrikeRule r; return byId.TryGetValue(typeId, out r) ? r : null; }
        public static IEnumerable<KeyValuePair<int, StrikeRule>> All { get { return byId; } }

        /// <summary>Documented v410 exceptions (spec section 4). Call once before the first *Def.For.</summary>
        public static void InstallDefaults(RetailCatalog cat)
        {
            Action<string, StrikeRule> reg = (name, r) => { foreach (var t in cat.FindAll(name)) { r.Name = name; Register(t.Id, r); } };
            reg("ParryCounterattack", new StrikeRule { UseAimDirection = true, Note = "Direction = owner AimDirection (not AimDirectionOffset): 11/11 vs 9/11; toward-nearest-enemy proxy 10/11." });
            reg("MirrorImageThrow", new StrikeRule { TargetFromHost = true, Note = "StartPosition = TargetPosition = clone spawn point (host); MaxRange 0, TimeUntilHit 0 -> no Duration sent, removed spawn+1; CreateObject MirrorImage." });
            reg("FireWall", new StrikeRule { LineFollowUp = true, Note = "StartPosition not synced; Position01/02 = Target -/+ Right(aim)*Range; FireWallLine: StartPosition = Target, Position = Position01, Direction = Right(aim). 3/29 near the west edge spawned no line (not modeled)." });
            reg("Sunlight", new StrikeRule { Affects = Relation.AlliesAndSelf, Note = "Healing throw." });
            reg("HolyLight", new StrikeRule { Affects = Relation.AlliesAndSelf, Note = "Healing throw." });
            reg("SheepTrick", new StrikeRule { Note = "StartPosition sync None, Radius/IsDuplicate synced; landing polymorph not scored." });
            reg("AegisOfValorInAirSpell", new StrikeRule { Note = "Owner is not a champion pose; removal follows the generic Duration rule." });
            reg("CripplingGoo", new StrikeRule { Note = "Damage comes from its debuff (~every 15 ticks), not area pulses; DestroyAfterDuration generic." });
            reg("AncestralSpirit", new StrikeRule { Modeled = false, Note = "CustomCollisionCheck; owner health drain every ~7.5 ticks not modeled." });
            reg("SlicingWinds", new StrikeRule { Note = "Melee that also casts a piercing projectile (Projectile component); the melee part is generic." });
            reg("RootClawThird", new StrikeRule { Note = "UseLineCollision (generic line test); IsGrip pull motion not modeled." });
        }
    }

    internal static class DefUtil
    {
        public static float StateDefault(RetailType t, string name, float def)
        {
            RetailState s;
            if (t.TryState(name, out s)) { try { return (float)s.DefaultFloat; } catch (FormatException) { } }
            return def;
        }
        public static Relation RelationOf(CharacterView c, int team, EntityId owner)
        {
            if (c.Id == owner) return Relation.Self;
            return c.Team == team ? Relation.Allies : Relation.Enemies;
        }
        public static bool Targetable(CharacterView c) { return !c.IsDead && !c.IsUnHitable; }
    }
}
