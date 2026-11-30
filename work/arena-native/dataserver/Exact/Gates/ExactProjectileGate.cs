// ExactProjectileGate.exe [gameRoot|-] [tracks.jsonl|-] [clock.json|-] [out.json|-]
// Copy of Harness/ProjectileGate.cs (replay mode: seeded from the recorded spawn table) with an exact pass: every failing flight
// is re-run with StartPosition / Direction / Range / LifeTime / TargetPosition / redirect StartPosition, Direction, ReflectTime
// drawn inside their wire quantization intervals (DataHost.Exact). Character poses (float32 transform) and the world clock are
// exact and stay as recorded. Writes the "Projectile" section of outputs/Data host - exact gates.json.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Components;
using DataHost.Exact;
using MathCore;

static class ExactProjectileGate
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double WallTolerance = 0.15;
    const string DefaultMap = "37bc7bd5353c26b4e93cb844b3c67c12";
    static TextWriter Out;

    static int Main(string[] args)
    {
        string gr = args.Length > 0 && args[0] != "-" ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(gr, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new System.Reflection.AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null; };
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        return Run(gr, args);
    }

    sealed class GateWorld : IWorldQuery
    {
        public int Now; public List<CharacterView> Chars = new List<CharacterView>(); public MapGeometry Map;
        public int NowMillis { get { return Now; } }
        public IReadOnlyList<CharacterView> Characters { get { return Chars; } }
        public bool SweepMap(Vector2 a, Vector2 b, float r, int flags, out MapHit hit)
        {
            if (Map == null) { hit = default(MapHit); return false; }
            return Map.Sweep(a, b, r, flags & 0x1FF, out hit);
        }
    }
    sealed class Track { public EntityId Id; public int Type, Team; public float Radius; public Dictionary<int, object[]> Poses = new Dictionary<int, object[]>(); }

    sealed class Flight
    {
        public string Rec, Name, Template, MapGuid; public int TypeId, SpawnTick; public int? RemovalTick; public RetailType Type; public ProjectileDef Def;
        public Dictionary<string, object> Spawn, Removal; public string ActualCls; public EntityId Owner, Id; public int Team;
        public List<Track> Tracks = new List<Track>(); public Dictionary<int, int> Clk;
        public SortedDictionary<int, Dictionary<string, object>> Redirects = new SortedDictionary<int, Dictionary<string, object>>();
        public bool HeldBounce; public Dictionary<string, object> BounceRelease; public Vector2? CurStart, CurDir;
    }

    static int Run(string root, string[] args)
    {
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        string outputs = Path.Combine(repo, "outputs");
        Func<int, string, string> arg = (i, def) => args.Length > i && args[i] != "-" ? args[i] : def;
        string tracksPath = arg(1, Path.Combine(outputs, "Data host - v410 projectile tracks.jsonl"));
        string clockPath = arg(2, Path.Combine(outputs, "Data host - v410 world clock.json"));
        string outPath = arg(3, Path.Combine(outputs, "Data host - exact gates.json"));
        RetailRuntime.Install(root);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat);
        SchemaQuant.Install(root);

        var clocks = new Dictionary<string, Dictionary<int, int>>();
        foreach (var kv in (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(clockPath)))
            clocks[kv.Key] = ((Dictionary<string, object>)kv.Value).ToDictionary(x => int.Parse(x.Key, Inv), x => Convert.ToInt32(x.Value, Inv));
        var mapOf = new Dictionary<string, string>();
        string headers = Path.Combine(repo, @"work\arena-native\bootstrap\roster-parity-headers.ndjson");
        if (File.Exists(headers))
            foreach (var line in File.ReadLines(headers))
            {
                var h = (Dictionary<string, object>)js.DeserializeObject(line); object f, m;
                if (h.TryGetValue("file", out f) && h.TryGetValue("map", out m) && m != null) mapOf[Path.GetFileName((string)f)] = (string)m;
            }
        var raw = File.ReadLines(tracksPath).Select(l => (Dictionary<string, object>)js.DeserializeObject(l)).ToList();

        // maps + spawn gates exactly as the raw gate
        var maps = new Dictionary<string, MapGeometry>();
        foreach (var g in raw.GroupBy(r => { string mg; return mapOf.TryGetValue((string)r["recording"], out mg) ? mg : DefaultMap; }))
        {
            var map = new MapGeometry(root, g.Key); maps[g.Key] = map;
            var pts = new List<Vector2>();
            foreach (var r in g)
                foreach (Dictionary<string, object> ch in (object[])r["characterTrack"])
                    foreach (object[] ps in (object[])ch["poses"])
                        if (ps[1] != null && !(ps.Length > 4 && ps[4] != null && ((object[])ps[4]).Cast<string>().Any(x => x == "IsDead" || x == "IsUnHitable")))
                            pts.Add(V2.Make(D(ps[1]), D(ps[2])));
            foreach (int id in map.PolygonsContaining(pts, MapGeometry.SpawnBlock)) map.DisableGeometry(id);
        }

        var radiusCache = new Dictionary<int, float>();
        var flights = new List<Flight>();
        foreach (var r in raw)
        {
            int typeId = I(r["objectTypeId"]); RetailType type; if (!cat.TryGet(typeId, out type)) continue;
            var f = new Flight { Rec = (string)r["recording"], TypeId = typeId, Type = type, Def = ProjectileDef.For(type), Name = (string)r["objectName"], Template = (string)r["template"],
                SpawnTick = I(r["spawnTick"]), RemovalTick = r["removalTick"] == null ? (int?)null : I(r["removalTick"]), Spawn = (Dictionary<string, object>)r["spawnState"],
                Removal = r["removal"] as Dictionary<string, object>, ActualCls = (string)r["removalClass"], Owner = r["owner"] == null ? default(EntityId) : Id(r["owner"]), Id = Id(r["entity"]) };
            f.Clk = clocks[f.Rec];
            string mg; f.MapGuid = mapOf.TryGetValue(f.Rec, out mg) ? mg : DefaultMap;
            f.Team = f.Spawn.ContainsKey("Team") ? I(f.Spawn["Team"]) : 0;
            foreach (Dictionary<string, object> ch in (object[])r["characterTrack"])
            {
                var t = new Track { Id = Id(ch["entity"]), Type = I(ch["type"]), Team = ch["Team"] == null ? -1 : I(ch["Team"]) };
                float rad;
                if (!radiusCache.TryGetValue(t.Type, out rad)) { RetailType ct; RetailState st; rad = cat.TryGet(t.Type, out ct) && ct.TryState("SpellCollisionRadius", out st) ? (float)st.DefaultFloat : 0.5f; radiusCache[t.Type] = rad; }
                t.Radius = rad;
                foreach (object[] ps in (object[])ch["poses"]) t.Poses[I(ps[0])] = ps;
                f.Tracks.Add(t);
            }
            var updates = ((object[])r["updates"]).Cast<Dictionary<string, object>>().ToList();
            f.HeldBounce = f.Spawn.ContainsKey("IsDelayingBounce") && B(f.Spawn["IsDelayingBounce"]);
            f.CurStart = f.Spawn.ContainsKey("StartPosition") ? Vec(f.Spawn["StartPosition"]) : (Vector2?)null;
            f.CurDir = f.Spawn.ContainsKey("Direction") ? Vec(f.Spawn["Direction"]) : (Vector2?)null;
            var curStart = f.CurStart; var curDir = f.CurDir;
            foreach (var u in updates)
            {
                var fl = (Dictionary<string, object>)u["fields"]; int tick = I(u["tick"]);
                if (f.HeldBounce && f.BounceRelease == null && fl.ContainsKey("IsDelayingBounce") && !B(fl["IsDelayingBounce"]))
                {
                    f.BounceRelease = fl;
                    if (fl.ContainsKey("StartPosition")) curStart = Vec(fl["StartPosition"]);
                    if (fl.ContainsKey("Direction")) curDir = Vec(fl["Direction"]);
                    f.CurStart = curStart; f.CurDir = curDir;
                    continue;
                }
                bool changed = fl.ContainsKey("ReflectTime")
                    || (fl.ContainsKey("StartPosition") && curStart.HasValue && !Same(Vec(fl["StartPosition"]), curStart.Value))
                    || (fl.ContainsKey("Direction") && curDir.HasValue && !Same(Vec(fl["Direction"]), curDir.Value));
                if (changed && (!f.HeldBounce || f.BounceRelease != null)) f.Redirects[tick] = fl;
                if (fl.ContainsKey("StartPosition")) curStart = Vec(fl["StartPosition"]);
                if (fl.ContainsKey("Direction")) curDir = Vec(fl["Direction"]);
            }
            flights.Add(f);
        }
        Out.WriteLine("flights " + flights.Count);

        var tally = new ExactTally("Projectile", "Components stream (Components/Projectile.cs, specs/projectile.md)");
        var world = new GateWorld();
        var rawClasses = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        int done = 0;
        foreach (var f in flights)
        {
            world.Map = maps[f.MapGuid];
            var nominal = Simulate(f, null, world);
            if (nominal == null) continue;   // no spawn table (gate skips these too)
            string cls; string detail;
            bool pass = Score(f, nominal.Item1, nominal.Item2, out cls, out detail);
            if (f.Redirects.Count > 0) cls += "/redirected";
            int[] rc; if (!rawClasses.TryGetValue(cls, out rc)) rawClasses[cls] = rc = new int[2]; rc[0]++; if (pass) rc[1]++;
            string key = f.Rec.Substring(0, Math.Min(13, f.Rec.Length)) + ":" + f.Id + "@" + f.SpawnTick;
            if (pass) { tally.Add(key, f.Name, cls, Verdict.Pass); continue; }
            var space = Space(f);
            var e = Ensemble.Search(space, s =>
            {
                var o = Simulate(f, s, world);
                string c2, d2; bool ok = Score(f, o.Item1, o.Item2, out c2, out d2);
                return Ensemble.O(ok, (o.Item2 == null ? "none" : o.Item2.Kind.ToString()) + (o.Item1.HasValue && f.RemovalTick.HasValue ? " dt=" + (o.Item1.Value - f.RemovalTick.Value) : ""), o.Item1.HasValue ? o.Item1.Value : double.NaN);
            }, f.Id.GetHashCode() ^ f.SpawnTick);
            string predKind = nominal.Item2 == null ? "none" : nominal.Item2.Kind.ToString();
            string mk = cls + " -> " + predKind + (nominal.Item1.HasValue && f.RemovalTick.HasValue ? (nominal.Item1 < f.RemovalTick ? " early" : nominal.Item1 > f.RemovalTick ? " late" : " sameTick") : "");
            tally.Add(key, f.Name, cls, e.Verdict, mk, new Dictionary<string, object> {
                { "spawnTick", f.SpawnTick }, { "actual", new Dictionary<string, object> { { "tick", f.RemovalTick }, { "class", f.ActualCls } } },
                { "predicted", new Dictionary<string, object> { { "tick", nominal.Item1 }, { "kind", predKind }, { "target", nominal.Item2 != null && (nominal.Item2.Kind == RemovalKind.Hit || nominal.Item2.Kind == RemovalKind.Pierce) ? nominal.Item2.Target.ToString() : null } } },
                { "detail", detail }, { "seedBox", space.ToJson() } }, e);
            if (++done % 10 == 0) Out.WriteLine("  ensembles " + done);
        }
        tally.Extra["rawClasses(n,pass)"] = rawClasses.ToDictionary(k => k.Key, k => (object)new[] { k.Value[0], k.Value[1] });
        // Empirical check of the truncation semantics: the data range (server value when unmodified) against the wire Range.
        {
            int n = 0, inTrunc = 0, inRound = 0, exactEq = 0; var misses = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var f in flights.Where(x => x.Spawn.ContainsKey("Range") && x.Def.Template != ProjectileTemplate.AOE))
            {
                double w = D(f.Spawn["Range"]); double dr = f.Def.Rule != null && f.Def.Rule.SyncedRange.HasValue ? f.Def.Rule.SyncedRange.Value : f.Def.SyncedRange;
                var fq = FieldTable.Get(f.TypeId, "Range"); if (fq == null || !fq.Ranged) continue;
                n++;
                if (WireQuant.Of(fq, w).Contains(dr)) inTrunc++; else { int c; misses.TryGetValue(f.Name, out c); misses[f.Name] = c + 1; }
                double qq = Math.Pow(10, -fq.Precision); if (Math.Abs(dr - w) <= qq / 2 + 1e-6) inRound++;
                if (Math.Abs(WireQuant.EncodeAs(fq, dr) - w) < 1e-6) exactEq++;
            }
            tally.Extra["truncationSemanticsCheck(Range)"] = new Dictionary<string, object> { { "flightsWithWireRange", n }, { "dataRangeInsideTruncationInterval", inTrunc }, { "dataRangeWithinHalfQuantum(rounding model)", inRound },
                { "encode(dataRange)==wire", exactEq }, { "outsideByType(modified ranges, e.g. battlerites)", misses } };
        }
        tally.Extra["fieldQuantization"] = FieldTable.Resolved.Where(kv => kv.Value != null).GroupBy(kv => kv.Value.ToString()).ToDictionary(g => g.Key, g => (object)g.Count());
        tally.Extra["fieldTableLog"] = FieldTable.Log.Take(30).ToList();
        tally.Extra["note"] = "Replay mode of Harness/ProjectileGate.cs (same pass rules: hit/rangeEnd/pierce/wall tick + kind (+target, wall point <= 0.15 m), AOE end 0..2 ticks late, consistency classes = no earlier predicted end).";
        var sec = tally.ToJson();
        ExactReport.Write(outPath, "Projectile", sec);
        var tot = tally.CheckTotals();
        Out.WriteLine("Projectile flights " + tot[0] + ": pass " + tot[1] + ", noise-only fail " + tot[2] + ", real fail " + tot[3]);
        Out.WriteLine("wrote " + outPath);
        return 0;
    }

    /// <summary>Quantized seed inputs of a flight.</summary>
    static SeedSpace Space(Flight f)
    {
        var s = new SeedSpace();
        int t = f.TypeId;
        Action<string, string, Vector2> vec = (dim, field, v) => s.AddVec(dim, FieldTable.Interval(t, field, v.X, 0), FieldTable.Interval(t, field, v.Y, 1));
        Action<string, string, Vector2> dir = (dim, field, v) => s.AddDir(dim, FieldTable.Interval(t, field, v.X, 0), FieldTable.Interval(t, field, v.Y, 1));
        Action<string, string, double> sca = (dim, field, v) => s.Add(dim, FieldTable.Interval(t, field, v));
        if (f.Def.Template == ProjectileTemplate.AOE)
        {
            if (f.Spawn.ContainsKey("StartPosition")) vec("StartPosition", "StartPosition", Vec(f.Spawn["StartPosition"]));
            if (f.Spawn.ContainsKey("TargetPosition")) vec("TargetPosition", "TargetPosition", Vec(f.Spawn["TargetPosition"]));
        }
        else if (f.Def.Template == ProjectileTemplate.Curve || f.Def.Template == ProjectileTemplate.Curve2)
        {
            if (f.Spawn.ContainsKey("StartPosition")) vec("StartPosition", "StartPosition", Vec(f.Spawn["StartPosition"]));
            if (f.Spawn.ContainsKey("Direction")) dir("Direction", "Direction", Vec(f.Spawn["Direction"]));
            if (f.Spawn.ContainsKey("LifeTime")) sca("LifeTime", "LifeTime", D(f.Spawn["LifeTime"]));
        }
        else
        {
            if (f.CurStart.HasValue) vec("StartPosition", "StartPosition", f.CurStart.Value);
            if (f.CurDir.HasValue) dir("Direction", "Direction", f.CurDir.Value);
            if (f.Spawn.ContainsKey("Range")) sca("Range", "Range", D(f.Spawn["Range"]));
            // The server syncs the data range unless a modifier changed it: pin to it when the wire interval admits it.
            s.Pin("Range", f.Def.Rule != null && f.Def.Rule.SyncedRange.HasValue ? f.Def.Rule.SyncedRange.Value : f.Def.SyncedRange, "data SyncedRange");
        }
        if (f.Def.Template == ProjectileTemplate.Curve || f.Def.Template == ProjectileTemplate.Curve2) s.Pin("LifeTime", f.Def.MaxLifeTime, "data MaxLifeTime");
        int i = 0;
        foreach (var kv in f.Redirects)
        {
            var rd = kv.Value;
            if (rd.ContainsKey("StartPosition")) vec("r" + i + ".StartPosition", "StartPosition", Vec(rd["StartPosition"]));
            if (rd.ContainsKey("Direction")) dir("r" + i + ".Direction", "Direction", Vec(rd["Direction"]));
            if (rd.ContainsKey("ReflectTime")) sca("r" + i + ".ReflectTime", "ReflectTime", D(rd["ReflectTime"]));
            i++;
        }
        return s;
    }

    /// <summary>The raw gate's replay-mode simulation; seed == null uses the decoded values.</summary>
    static Tuple<int?, ProjectileRemoval> Simulate(Flight f, Seed seed, GateWorld world)
    {
        Func<string, Vector2, Vector2> V = (n, d) => seed == null ? d : seed.Vec(n, d);
        Func<string, double, float> S = (n, d) => seed == null ? (float)d : seed.F(n, d);
        var def = f.Def; var spawn = f.Spawn;
        int spawnMs = f.Clk[f.SpawnTick];
        Projectile p;
        if (def.Template == ProjectileTemplate.AOE)
            p = Projectile.SpawnAOE(def, f.Id, f.Owner, f.Team, V("StartPosition", Vec(spawn["StartPosition"])), V("TargetPosition", Vec(spawn["TargetPosition"])), spawnMs);
        else if (def.Template == ProjectileTemplate.Curve || def.Template == ProjectileTemplate.Curve2)
        {
            p = Projectile.FromSynced(def, f.Id, f.Owner, f.Team, spawn.ContainsKey("StartPosition") ? V("StartPosition", Vec(spawn["StartPosition"])) : new Vector2(0, 0),
                spawn.ContainsKey("Direction") ? V("Direction", Vec(spawn["Direction"])) : new Vector2(1, 0), 0, spawnMs);
            if (spawn.ContainsKey("LifeTime")) p.State["LifeTime"] = S("LifeTime", D(spawn["LifeTime"]));
        }
        else if (f.HeldBounce)
        {
            float range = spawn.ContainsKey("Range") ? S("Range", D(spawn["Range"])) : def.SyncedRange;
            Vector2? cs = f.CurStart.HasValue ? V("StartPosition", f.CurStart.Value) : (Vector2?)null;
            Vector2? cd = f.CurDir.HasValue ? V("Direction", f.CurDir.Value) : (Vector2?)null;
            p = Projectile.FromSynced(def, f.Id, f.Owner, f.Team, cs ?? new Vector2(0, 0), cd ?? new Vector2(1, 0), range, spawnMs);
            p.BeginBounceHold(cs, cd);
            if (spawn.ContainsKey("FiredFrom")) p.State["FiredFrom"] = Id(spawn["FiredFrom"]);
        }
        else
        {
            if (!spawn.ContainsKey("StartPosition") || !spawn.ContainsKey("Direction")) return null;
            p = Projectile.FromSynced(def, f.Id, f.Owner, f.Team, V("StartPosition", Vec(spawn["StartPosition"])), V("Direction", Vec(spawn["Direction"])), S("Range", D(spawn["Range"])), spawnMs);
        }
        var redirectIdx = new Dictionary<int, int>(); { int i = 0; foreach (var k in f.Redirects.Keys) redirectIdx[k] = i++; }
        for (int k = f.SpawnTick; k <= f.SpawnTick + 900; k++)
        {
            int ms; if (!f.Clk.TryGetValue(k, out ms)) break;
            world.Now = ms; world.Chars.Clear();
            foreach (var t in f.Tracks)
            {
                object[] pose;
                if (!t.Poses.TryGetValue(k - 1, out pose) || pose[1] == null) continue;
                var flags = pose.Length > 4 && pose[4] != null ? ((object[])pose[4]).Cast<string>().ToList() : new List<string>();
                world.Chars.Add(new CharacterView { Id = t.Id, TypeId = t.Type, Team = t.Team, Position = V2.Make(D(pose[1]), D(pose[2])), SpellCollisionRadius = t.Radius,
                    IsDead = flags.Contains("IsDead"), IsUnHitable = flags.Contains("IsUnHitable"), IsImmaterial = flags.Contains("IsImmaterial") });
            }
            Dictionary<string, object> rd;
            if (f.Redirects.TryGetValue(k, out rd))
            {
                string pre = "r" + redirectIdx[k] + ".";
                float? rt = rd.ContainsKey("ReflectTime") ? (float?)S(pre + "ReflectTime", D(rd["ReflectTime"])) : null;
                if (rt.HasValue)
                {
                    float best = rt.Value, bestErr = float.MaxValue;
                    for (int j = f.SpawnTick; j <= k; j++) { int mj; if (!f.Clk.TryGetValue(j, out mj)) continue; float aj = (mj - p.EpochMillis) / 1000f; if (Math.Abs(aj - rt.Value) < bestErr) { bestErr = Math.Abs(aj - rt.Value); best = aj; } }
                    rt = best;
                }
                p.Redirect(rd.ContainsKey("StartPosition") ? V(pre + "StartPosition", Vec(rd["StartPosition"])) : p.Position, rd.ContainsKey("Direction") ? V(pre + "Direction", Vec(rd["Direction"])) : p.Direction, rt,
                    rd.ContainsKey("Owner") ? Id(rd["Owner"]) : (EntityId?)null, rd.ContainsKey("Team") ? I(rd["Team"]) : (int?)null);
            }
            var rm = p.Tick(world);
            if (rm != null) return Tuple.Create((int?)k, rm);
        }
        return Tuple.Create((int?)null, (ProjectileRemoval)null);
    }

    /// <summary>The raw gate's scoring rules.</summary>
    static bool Score(Flight f, int? predTick, ProjectileRemoval pred, out string cls, out string detail)
    {
        detail = null;
        var removal = f.Removal; var removalTick = f.RemovalTick; string actualCls = f.ActualCls;
        EntityId? target = removal != null && removal.ContainsKey("Target") ? Id(removal["Target"]) : (EntityId?)null;
        bool targetIsChar = target.HasValue && f.Tracks.Any(t => t.Id == target.Value);
        bool pass;
        if (removalTick == null) { cls = "unremoved"; pass = predTick == null; }
        else if (actualCls == "hit" && targetIsChar) { cls = "hit"; pass = predTick == removalTick && pred.Kind == RemovalKind.Hit && pred.Target == target.Value; }
        else if (actualCls == "rangeEnd") { cls = "rangeEnd"; pass = predTick == removalTick && pred.Kind == RemovalKind.RangeEnd; }
        else if (actualCls == "pierceHit") { cls = "pierce"; pass = predTick == removalTick && (pred.Kind == RemovalKind.Pierce || pred.Kind == RemovalKind.RangeEnd); }
        else if (actualCls == "wall")
        {
            cls = "wall"; pass = predTick == removalTick && pred.Kind == RemovalKind.Wall;
            if (pred != null && pred.Kind == RemovalKind.Wall && removal.ContainsKey("wallPoint"))
            {
                double e = V2.Dist(Vec(removal["wallPoint"]), pred.WallPoint);
                if (e > WallTolerance) { pass = false; detail = "wallPoint err " + e.ToString("0.###", Inv); }
            }
        }
        else if (actualCls == "noPayload" && f.Def.Template == ProjectileTemplate.AOE)
        {
            cls = "aoeEnd"; int dt = predTick.HasValue ? removalTick.Value - predTick.Value : 99; pass = dt >= 0 && dt <= 2;
        }
        else { cls = "consistency:" + (actualCls == "hit" ? "hitNonCharacter" : actualCls); pass = predTick == null || predTick >= removalTick; }
        return pass;
    }

    static int I(object o) { return Convert.ToInt32(o, Inv); }
    static double D(object o) { return Convert.ToDouble(o, Inv); }
    static bool B(object o) { if (o is bool) return (bool)o; return o != null && Convert.ToInt32(o, Inv) != 0; }
    static EntityId Id(object o) { var a = (object[])o; return new EntityId(I(a[0]), I(a[1])); }
    static Vector2 Vec(object o) { var a = (object[])o; return V2.Make(D(a[0]), D(a[1])); }
    static bool Same(Vector2 a, Vector2 b) { return Math.Abs(a.X - b.X) < 1e-4 && Math.Abs(a.Y - b.Y) < 1e-4; }
}
