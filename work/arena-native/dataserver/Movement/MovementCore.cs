// Shared movement plumbing: retail map collision with the slide solver (StaticCollisionSolver.SolveSlideCollision) and
// stop-at-wall response (MovingCircleInCollision + CollisionResponse.GetFreePosition), and per-object curve resolution
// through the retail curve struct #vNb.#W7b (child row overrides ancestor, specs/movement.md section 3).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CollisionLibrary;
using CollisionLibrary.SpatialMapCollision;
using DataHost.Components;
using MathCore;

namespace DataHost.Movement
{
    /// <summary>Character MapCollisionFlag bits (Battlerite/Enums MapCollisionFlag; bits 1-64 equal GeometryCollisionFlags).</summary>
    public static class CollisionBits
    {
        public const int LowBlock = 1, HighBlock = 2, InvisWalls = 4, Cliff = 16, SpawnBlock = 64, All = 0x1FF;
        /// <summary>Character default CollisionFlags (87 = LowBlock|HighBlock|InvisWalls|Cliff|SpawnBlock).</summary>
        public const int CharacterDefault = 87;
        /// <summary>CollisionFlags while a travel phase has IgnoreWalls (HighBlock only).</summary>
        public const int IgnoreWallsFlags = HighBlock;
    }

    public enum WallResponse { Slide, StopAtWall, None }

    /// <summary>What movement needs from the map. <c>collideFlags</c> = the mover's CollisionFlags (ignore mask = 511 &amp; ~flags).</summary>
    public interface IMovementMap
    {
        Vector2 Move(Vector2 from, Vector2 to, float radius, int collideFlags, WallResponse response, out bool hit);
        /// <summary>Retail #vNb.#b::#j3b wall clamp after body push: CheckThickLineCollision(from, to, mapRadius, ignore);
        /// when colliding, clamps to CollisionPoint + CollisionNormal * (mapRadius + 0.0005f), else returns to.</summary>
        Vector2 ClampPush(Vector2 from, Vector2 to, float radius, int collideFlags);
        /// <summary>Retail StaticCollisionSolver.PointInsideMap(from, to, ignore): true when <paramref name="to"/> is inside the playable map.</summary>
        bool PointInsideMap(Vector2 from, Vector2 to, int collideFlags);
        /// <summary>Landing-point validity for curve-travel buffs (CelestialSplit/CelestialRift): returns false (return trip) when
        /// <paramref name="target"/> is outside the playable map; when inside the map but touching an edge, pushes out with
        /// AimAssistance.MoveCircleFromCollision if the adjusted point stays inside the map.</summary>
        bool AdjustLanding(Vector2 from, float radius, int collideFlags, ref Vector2 target);
    }

    /// <summary>Retail arena collision (Maps/&lt;guid&gt;.clg) with both the slide solver and the stop-at-wall response.</summary>
    public sealed class MovementMap : IMovementMap
    {
        readonly LevelGeometry geo;
        readonly SpatialMapCollision map = new SpatialMapCollision();
        readonly StaticCollisionSolver<int> solver;
        readonly AimAssistance<int> aim;
        readonly HashSet<int> disabled = new HashSet<int>();
        public readonly string Guid;
        public int Queries, Hits;

        public MovementMap(string gameRoot, string guid)
        {
            Guid = guid;
            geo = StaticCollisionSolver<int>.LoadLevelGeometry(Path.Combine(gameRoot, "Battlerite", "Maps", guid + ".clg"), false);
            map.SetMapData(geo.SpatialMapData);
            solver = new StaticCollisionSolver<int>(new PhysicsEntityContainer<int>(8));
            solver.SetLevelGeometry(geo);
            aim = new AimAssistance<int>(new Random(1), solver);
        }

        public IEnumerable<int> DisabledGeometry { get { return disabled; } }

        /// <summary>Switch one polygon off (spawn gates open during rounds; same technique as Components.MapGeometry.DisableGeometry).</summary>
        public void DisableGeometry(int geometryId)
        {
            if (!disabled.Add(geometryId)) return;
            var edges = geo.SpatialMapData.RuntimeEdges;
            for (int i = 0; i < edges.Length; i++) if (edges[i].GeometryId == geometryId) edges[i].Flags = GeometryCollisionFlags.QuestZone;
        }

        static GeometryCollisionFlags Ignore(int collideFlags) { return (GeometryCollisionFlags)(CollisionBits.All & ~collideFlags); }

        public Vector2 Move(Vector2 a, Vector2 b, float r, int collideFlags, WallResponse response, out bool hit)
        {
            hit = false;
            if (response == WallResponse.None || (a.X == b.X && a.Y == b.Y)) return b;
            Queries++;
            var ign = Ignore(collideFlags);
            if (response == WallResponse.Slide)
            {
                var thick = solver.CheckThickLineCollision(a, b, r, ign);
                if (!thick.IsColliding) return b;
                hit = true; Hits++;
                return solver.SolveSlideCollision(a, b, r, thick);
            }
            var cd = map.MovingCircleInCollision(a, b, r, ign);
            if (!cd.IsColliding) return b;
            hit = true; Hits++;
            return CollisionResponse.GetFreePosition(r, cd.CollisionPoint, cd.CollisionNormal);
        }

        public Vector2 ClampPush(Vector2 a, Vector2 b, float r, int collideFlags)
        {
            if (a.X == b.X && a.Y == b.Y) return b;
            Queries++;
            var cd = solver.CheckThickLineCollision(a, b, r, Ignore(collideFlags));
            if (!cd.IsColliding) return b;
            Hits++;
            float d = r + 0.0005f;
            return new Vector2(cd.CollisionPoint.X + cd.CollisionNormal.X * d, cd.CollisionPoint.Y + cd.CollisionNormal.Y * d);
        }

        public bool PointInsideMap(Vector2 from, Vector2 to, int collideFlags)
        {
            return solver.PointInsideMap(from, to, Ignore(collideFlags));
        }

        public bool AdjustLanding(Vector2 from, float radius, int collideFlags, ref Vector2 target)
        {
            var ign = Ignore(collideFlags);
            if (!solver.PointInsideMap(from, target, ign)) return false;
            if (solver.CheckCircleCollision(target, radius, ign))
            {
                var p = target;
                if (aim.MoveCircleFromCollision(radius, ref p, from) && solver.PointInsideMap(from, p, ign))
                    target = p;
            }
            return true;
        }
    }

    /// <summary>
    /// Curve resolved for one object type: the Curves entry with the constant's GUID is taken from the nearest row in the
    /// type's own ancestry (child first), then sampled with the retail #vNb.#W7b.Sample. The same GUID can carry different
    /// keys in different rows (movement.md section 3), so the cache key is the row that actually holds the keys.
    /// </summary>
    public sealed class MotionCurve
    {
        static Type curveType; static MethodInfo sampleM, deserM; static bool retailOk = true;
        static readonly Dictionary<string, MotionCurve> cache = new Dictionary<string, MotionCurve>();
        readonly object box; readonly RetailCurve fallback; readonly object[] arg = new object[1];
        public readonly string Guid; public readonly string Row;
        public bool UsesRetail { get { return box != null; } }
        /// <summary>True when the child-first row differs from the row that declares the constant (catalog's own lookup).</summary>
        public readonly bool OverriddenByChild;

        MotionCurve(string guid, string row, object b, RetailCurve f, bool over) { Guid = guid; Row = row; box = b; fallback = f; OverriddenByChild = over; }

        public float Sample(float t)
        {
            if (box != null) { arg[0] = t; return (float)sampleM.Invoke(box, arg); }
            return fallback != null ? (float)fallback.Evaluate(t) : t;
        }

        /// <summary>Curve for constant <paramref name="name"/> of <paramref name="t"/>, or null when unset (callers use identity).</summary>
        public static MotionCurve For(RetailType t, string name)
        {
            RetailConst c; string guid; RetailType declaring;
            if (t.TryConst(name, out c) && c.ValueType == "CurveAsset") { guid = c.Value; declaring = c.Owner; }
            else
            {
                RetailState s; if (!t.TryState(name, out s) || s.ValueType != "CurveAsset") return null;
                guid = s.Value; declaring = s.Owner;
            }
            if (string.IsNullOrEmpty(guid) || guid.Trim('0').Length == 0) return null;
            Dictionary<string, object> raw = null; RetailType holder = null;
            foreach (var a in t.Ancestors) { raw = FindRaw(t.Catalog, a, guid); if (raw != null) { holder = a; break; } }
            if (raw == null) return null;
            string key = holder.Id + "/" + guid;
            MotionCurve mc;
            if (cache.TryGetValue(key, out mc)) return mc;
            object b = null;
            if (retailOk)
            {
                try
                {
                    if (curveType == null)
                    {
                        curveType = RetailRuntime.Unity.GetType("#vNb.#W7b", true);
                        sampleM = curveType.GetMethod("Sample"); deserM = curveType.GetMethod("Deserialize");
                    }
                    b = Activator.CreateInstance(curveType);
                    deserM.Invoke(b, new object[] { raw, true });
                }
                catch (Exception) { retailOk = false; b = null; }
            }
            bool over = FindRaw(t.Catalog, declaring, guid) != null && holder.Id != declaring.Id;
            mc = new MotionCurve(guid, holder.Name, b, t.Curve(name), over);
            cache[key] = mc;
            return mc;
        }

        static Dictionary<string, object> FindRaw(RetailCatalog cat, RetailType row, string guid)
        {
            Dictionary<string, object> r; object cs;
            if (!cat.RawRows.TryGetValue(row.Id, out r) || !r.TryGetValue("Curves", out cs)) return null;
            var list = cs as IEnumerable; if (list == null) return null;
            foreach (var o in list)
            {
                var d = o as Dictionary<string, object>; object g;
                if (d != null && d.TryGetValue("GUID", out g) && string.Equals(Convert.ToString(g), guid, StringComparison.OrdinalIgnoreCase)) return d;
            }
            return null;
        }
    }
}
