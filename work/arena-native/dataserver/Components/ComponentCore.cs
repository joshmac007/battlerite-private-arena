// Minimal host-agnostic core for data-driven components: entity ids, a state bag seeded from retail state
// defaults, a world-query interface (characters + map), retail curve sampling (#vNb.#W7b) and retail map
// collision (CollisionLibrary .clg). The real object runtime (dataserver/Runtime) adapts to IWorldQuery/StateBag.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using CollisionLibrary;
using CollisionLibrary.SpatialMapCollision;
using MathCore;

namespace DataHost.Components
{
    /// <summary>Retail GameObjectId (index, generation).</summary>
    public struct EntityId : IEquatable<EntityId>
    {
        public int Index, Generation;
        public EntityId(int index, int generation) { Index = index; Generation = generation; }
        public bool IsNone { get { return Index == 0 && Generation == 0; } }
        public bool Equals(EntityId o) { return Index == o.Index && Generation == o.Generation; }
        public override bool Equals(object o) { return o is EntityId && Equals((EntityId)o); }
        public override int GetHashCode() { return Index * 397 ^ Generation; }
        public static bool operator ==(EntityId a, EntityId b) { return a.Equals(b); }
        public static bool operator !=(EntityId a, EntityId b) { return !a.Equals(b); }
        public override string ToString() { return Index + ":" + Generation; }
    }

    /// <summary>
    /// Per-object state table keyed by retail state name, seeded from the type's (inherited) state defaults.
    /// Values: float, int, bool, Vector2, EntityId, or the raw string for types the core does not interpret.
    /// EnumValue states store the enum's integer value.
    /// </summary>
    public sealed class StateBag
    {
        readonly Dictionary<string, object> v = new Dictionary<string, object>(StringComparer.Ordinal);
        public static StateBag FromDefaults(RetailType t)
        {
            var b = new StateBag();
            foreach (var kv in t.States) b.v[kv.Key] = Parse(kv.Value.ValueType, kv.Value.Value);
            return b;
        }
        public static object Parse(string type, string s)
        {
            try
            {
                switch (type)
                {
                    case "Float": return (float)RetailValue.Float(s);
                    case "Int": return RetailValue.Int(s);
                    case "Bool": return RetailValue.Bool(s);
                    case "Vector2": { var p = RetailValue.Vector2(s); return new Vector2((float)p.X, (float)p.Y); }
                    case "EnumValue": return RetailValue.Enum(s).Value;
                    case "GameObjectId":
                        {
                            var p = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            return p.Length >= 2 ? new EntityId(int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture)) : default(EntityId);
                        }
                }
            }
            catch (FormatException) { }
            return s;
        }
        public bool Has(string name) { return v.ContainsKey(name); }
        public object this[string name] { get { object o; return v.TryGetValue(name, out o) ? o : null; } set { v[name] = value; } }
        public float Float(string name, float def = 0) { object o; return v.TryGetValue(name, out o) && o is float ? (float)o : def; }
        public int Int(string name, int def = 0) { object o; return v.TryGetValue(name, out o) && o is int ? (int)o : def; }
        public bool Bool(string name, bool def = false) { object o; return v.TryGetValue(name, out o) && o is bool ? (bool)o : def; }
        public Vector2 Vec(string name) { object o; return v.TryGetValue(name, out o) && o is Vector2 ? (Vector2)o : new Vector2(0, 0); }
        public EntityId Id(string name) { object o; return v.TryGetValue(name, out o) && o is EntityId ? (EntityId)o : default(EntityId); }
        public IEnumerable<KeyValuePair<string, object>> All { get { return v; } }
    }

    /// <summary>A character as a component sees it: the pose at the start of the current tick (before characters move).</summary>
    public struct CharacterView
    {
        public EntityId Id;
        public int TypeId, Team;
        public Vector2 Position;
        /// <summary>The character's SpellCollisionRadius state (projectile contact radius).</summary>
        public float SpellCollisionRadius;
        public bool IsDead, IsUnHitable, IsImmaterial;
    }

    public struct MapHit
    {
        public Vector2 Point, Normal;
        public int Flags, GeometryId;
    }

    /// <summary>What a component may ask of the host world during a tick.</summary>
    public interface IWorldQuery
    {
        /// <summary>World snapshot clock in milliseconds for the tick being simulated.</summary>
        int NowMillis { get; }
        /// <summary>Characters with their pre-move pose for this tick (the previous snapshot's positions).</summary>
        IReadOnlyList<CharacterView> Characters { get; }
        /// <summary>Sweep a circle a->b against map geometry whose flags intersect <paramref name="collideFlags"/>; false when no map.</summary>
        bool SweepMap(Vector2 a, Vector2 b, float radius, int collideFlags, out MapHit hit);
    }

    /// <summary>Retail assembly resolver for the game's Managed folder (idempotent).</summary>
    public static class RetailRuntime
    {
        static bool installed;
        public static string GameRoot = @"D:\Steam\steamapps\common\Battlerite";
        public static void Install(string gameRoot)
        {
            if (installed) return;
            installed = true;
            if (gameRoot != null) GameRoot = gameRoot;
            string managed = Path.Combine(GameRoot, @"Battlerite_Data\Managed");
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var f = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(f) ? Assembly.LoadFrom(f) : null;
            };
        }
        static Assembly unity;
        public static Assembly Unity
        {
            get
            {
                if (unity == null) unity = Assembly.LoadFrom(Path.Combine(GameRoot, @"Battlerite_Data\Managed\MergedUnity.dll"));
                return unity;
            }
        }
    }

    /// <summary>
    /// Curve evaluation through the retail curve struct <c>#vNb.#W7b</c> (the code behind GameDataInner.TrySampleCurve),
    /// built from the declaring row's raw "Curves" entry. Falls back to the Data stream's RetailCurve.Evaluate only if the
    /// retail type cannot be loaded. A null sampler (empty GUID) means "no curve": callers decide the identity.
    /// </summary>
    public sealed class CurveSampler
    {
        static Type curveType; static MethodInfo sampleM, deserM; static bool retailOk = true;
        readonly object box; readonly RetailCurve fallback; readonly object[] arg = new object[1];
        public readonly string Guid;
        public bool UsesRetail { get { return box != null; } }

        CurveSampler(string guid, object b, RetailCurve f) { Guid = guid; box = b; fallback = f; }

        public float Sample(float t)
        {
            if (box != null) { arg[0] = t; return (float)sampleM.Invoke(box, arg); }
            return (float)fallback.Evaluate(t);
        }

        static readonly Dictionary<string, CurveSampler> cache = new Dictionary<string, CurveSampler>();

        /// <summary>Sampler for a CurveAsset constant (or state default) of <paramref name="t"/>, or null when unset.</summary>
        public static CurveSampler For(RetailType t, string name)
        {
            RetailConst c; string guid; RetailType owner;
            if (t.TryConst(name, out c) && c.ValueType == "CurveAsset") { guid = c.Value; owner = c.Owner; }
            else
            {
                RetailState s; if (!t.TryState(name, out s) || s.ValueType != "CurveAsset") return null;
                guid = s.Value; owner = s.Owner;
            }
            if (string.IsNullOrEmpty(guid) || guid.Trim('0').Length == 0) return null;
            Dictionary<string, object> raw = FindRaw(t.Catalog, owner, guid);
            if (raw == null) foreach (var a in t.Ancestors) { raw = FindRaw(t.Catalog, a, guid); if (raw != null) { owner = a; break; } }
            string key = owner.Id + "/" + guid;
            CurveSampler cs;
            if (cache.TryGetValue(key, out cs)) return cs;
            object b = null;
            if (raw != null && retailOk)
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
            cs = new CurveSampler(guid, b, t.Curve(name));
            if (cs.box == null && cs.fallback == null) return null;
            cache[key] = cs;
            return cs;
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

    /// <summary>Arena map collision from the retail <c>Maps/&lt;guid&gt;.clg</c> through CollisionLibrary (no reimplementation).</summary>
    public sealed class MapGeometry
    {
        readonly SpatialMapCollision map = new SpatialMapCollision();
        public readonly string Guid;
        public const int AllFlags = 0x1FF, SpawnBlock = 64;
        /// <summary>Geometry flags currently switched off (retail StaticCollisionSolver.ToggleCollision); e.g. SpawnBlock once a round starts.</summary>
        public int DisabledFlags;
        public void SetCollision(int flags, bool enabled) { DisabledFlags = enabled ? DisabledFlags & ~flags : DisabledFlags | flags; }
        readonly SpatialMapData data;
        readonly HashSet<int> disabledGeometry = new HashSet<int>();
        public MapGeometry(string gameRoot, string guid)
        {
            Guid = guid;
            var geo = StaticCollisionSolver<int>.LoadLevelGeometry(Path.Combine(gameRoot, "Battlerite", "Maps", guid + ".clg"), false);
            data = geo.SpatialMapData;
            map.SetMapData(data);
        }
        public IEnumerable<int> DisabledGeometry { get { return disabledGeometry; } }

        /// <summary>
        /// Switch one polygon (GeometryId) off. Retail toggles collision by flag only, and the SpawnBlock flag is shared by
        /// the spawn gates (open during rounds) and solid spawn-room walls (still hit in v410 replays), so a per-polygon
        /// switch is needed. Implemented by re-flagging the polygon's edges to QuestZone, a layer no gameplay sweep collides with.
        /// </summary>
        public void DisableGeometry(int geometryId)
        {
            if (!disabledGeometry.Add(geometryId)) return;
            var edges = data.RuntimeEdges;
            for (int i = 0; i < edges.Length; i++) if (edges[i].GeometryId == geometryId) edges[i].Flags = GeometryCollisionFlags.QuestZone;
        }

        /// <summary>Polygons with any of <paramref name="flags"/> containing a point deeper than <paramref name="margin"/> from their boundary
        /// (even-odd test; the margin discards bodies pressed against a wall).</summary>
        public HashSet<int> PolygonsContaining(IEnumerable<Vector2> points, int flags, float margin = 0.6f)
        {
            var res = new HashSet<int>(); var edges = data.RuntimeEdges;
            var ids = new HashSet<int>();
            foreach (var e in edges) if (((int)e.Flags & flags) != 0) ids.Add(e.GeometryId);
            foreach (var p in points)
                foreach (int id in ids)
                {
                    if (res.Contains(id)) continue;
                    bool inside = false; float minD = float.MaxValue;
                    foreach (var e in edges)
                    {
                        if (e.GeometryId != id) continue;
                        var a = e.Pos1; var b = e.Pos2;
                        if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
                        minD = Math.Min(minD, V2.Dist(GeometryMath.GetClosestPointOnLineSegment(a, b, p), p));
                    }
                    if (inside && minD > margin) res.Add(id);
                }
            return res;
        }
        /// <summary>Retail MovingCircleInCollision; geometry whose flags are not in <paramref name="collideFlags"/> is ignored.</summary>
        public bool Sweep(Vector2 a, Vector2 b, float radius, int collideFlags, out MapHit hit)
        {
            var ignore = (GeometryCollisionFlags)(AllFlags & ~(collideFlags & ~DisabledFlags));
            var cd = map.MovingCircleInCollision(a, b, radius, ignore);
            hit = new MapHit { Point = cd.CollisionPoint, Normal = cd.CollisionNormal, Flags = (int)cd.CollisionFlags, GeometryId = (int)cd.GeometryId };
            return cd.IsColliding;
        }
    }

    public static class V2
    {
        public static Vector2 Make(double x, double y) { return new Vector2((float)x, (float)y); }
        public static float Len(Vector2 v) { return (float)Math.Sqrt(v.X * v.X + v.Y * v.Y); }
        public static Vector2 Norm(Vector2 v) { float l = Len(v); return l > 0 ? new Vector2(v.X / l, v.Y / l) : v; }
        /// <summary>Retail right-hand perpendicular (d.y, -d.x), as in #f.#4b::UpdatePosition and SpawnOffset.x.</summary>
        public static Vector2 Right(Vector2 d) { return new Vector2(d.Y, -d.X); }
        public static float Dot(Vector2 a, Vector2 b) { return a.X * b.X + a.Y * b.Y; }
        public static float Dist(Vector2 a, Vector2 b) { return Len(new Vector2(a.X - b.X, a.Y - b.Y)); }
    }
}
