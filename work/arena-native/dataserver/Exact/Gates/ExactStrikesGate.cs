// ExactStrikesGate.exe [gameRoot|-] [tracks.jsonl|-] [clock.json|-] [out.json|-]
// Copy of Strikes/Harness/StrikesGate.cs (scored checks only; the variant sweeps stay in the stream gate) with an exact pass:
// each failing check is re-run with its quantized inputs drawn inside their wire intervals:
//   Melee hits        : owner AimDirection / AimDirectionOffset (character field)
//   Throw data checks : owner AimDirection + AimLength (character fields)        landing / follow-up : wire StartPosition, TargetPosition, Duration
//   Area removal      : wire Position, StartPosition, Direction, Radius          spawnAtOwner / PBAoE position : owner pose inside the wire Position box
//   PBAoE             : wire Position, Direction (removal), owner AimDirection (direction check)      Beam : wire Duration
// Character transform positions and the world clock are exact. Writes the "Strikes" section of outputs/Data host - exact gates.json.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using CollisionLibrary;
using DataHost;
using DataHost.Components;
using DataHost.Exact;
using DataHost.Strikes;
using MathCore;

static class ExactStrikesGate
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const string DefaultMap = "37bc7bd5353c26b4e93cb844b3c67c12";
    const double PosTol = 0.03, FollowTol = 0.05, QuantDir = 0.012;
    const float RoomX = 15f;
    static TextWriter Out;
    static ExactTally tally;

    static int Main(string[] args)
    {
        string gr = args.Length > 0 && args[0] != "-" ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(gr, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new System.Reflection.AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null; };
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        return Run(gr, args);
    }

    sealed class Track { public EntityId Id; public int Type, Team; public float Radius; public Dictionary<int, object[]> Poses = new Dictionary<int, object[]>(); }
    sealed class Obj
    {
        public Dictionary<string, object> R; public string Rec, Name, Template; public int TypeId, S; public int? Removal;
        public EntityId Id, Owner; public int Team; public Dictionary<string, object> Spawn; public List<Track> Tracks; public Dictionary<int, int> Clock;
        public Track OwnerTrack { get { return Tracks.FirstOrDefault(t => t.Id == Owner); } }
        public object[] Pose(EntityId e, int tick) { var t = Tracks.FirstOrDefault(x => x.Id == e); object[] p; return t != null && t.Poses.TryGetValue(tick, out p) && p[1] != null ? p : null; }
        public string Key { get { return Rec.Substring(0, Math.Min(13, Rec.Length)) + ":" + Id + "@" + S; } }
    }
    sealed class GateWorld : IWorldQuery
    {
        public int Now; public List<CharacterView> Chars = new List<CharacterView>();
        public int NowMillis { get { return Now; } }
        public IReadOnlyList<CharacterView> Characters { get { return Chars; } }
        public bool SweepMap(Vector2 a, Vector2 b, float r, int f, out MapHit hit) { hit = default(MapHit); return false; }
    }
    static bool HasFlag(object[] p, string f) { return p.Length > 4 && p[4] != null && ((object[])p[4]).Cast<string>().Any(x => x == f); }
    static GateWorld World(Obj o, int k, int poseOffset = -1)
    {
        var w = new GateWorld { Now = o.Clock[k] };
        foreach (var t in o.Tracks)
        {
            object[] p; if (!t.Poses.TryGetValue(k + poseOffset, out p) || p[1] == null) continue;
            w.Chars.Add(new CharacterView { Id = t.Id, TypeId = t.Type, Team = t.Team, Position = V2.Make(D(p[1]), D(p[2])), SpellCollisionRadius = t.Radius,
                IsDead = HasFlag(p, "IsDead"), IsUnHitable = HasFlag(p, "IsUnHitable"), IsImmaterial = HasFlag(p, "IsImmaterial") });
        }
        return w;
    }

    /// <summary>Score one check: raw pass with the decoded seed; on failure the ensemble over <paramref name="space"/>.</summary>
    static void Check(Obj o, string check, Func<Seed, bool> pass, SeedSpace space, Func<object> detail = null, Func<Seed, string> label = null)
    {
        bool raw;
        try { raw = pass(null); } catch (Exception ex) { raw = false; Out.WriteLine("  " + check + " " + o.Key + ": " + ex.GetBaseException().Message); }
        if (raw) { tally.Add(o.Key, o.Name, check, Verdict.Pass); return; }
        space = space ?? new SeedSpace();
        var e = Ensemble.Search(space, s => { bool ok = pass(s); return Ensemble.O(ok, label == null ? (ok ? "pass" : "fail") : label(s)); }, o.Id.GetHashCode() ^ o.S);
        var d = new Dictionary<string, object> { { "rec", o.Rec }, { "S", o.S }, { "detail", detail == null ? null : detail() }, { "seedBox", space.ToJson() } };
        tally.Add(o.Key, o.Name, check, e.Verdict, o.Template + ":" + check, d, e);
    }

    // seed helpers -------------------------------------------------------------------------------------------------------------
    static void AddVec(SeedSpace s, string dim, int typeId, string field, Vector2 v) { s.AddVec(dim, FieldTable.Interval(typeId, field, v.X, 0), FieldTable.Interval(typeId, field, v.Y, 1)); }
    static void AddDir(SeedSpace s, string dim, int typeId, string field, Vector2 v) { s.AddDir(dim, FieldTable.Interval(typeId, field, v.X, 0), FieldTable.Interval(typeId, field, v.Y, 1)); }
    static void AddSca(SeedSpace s, string dim, int typeId, string field, double v) { s.Add(dim, FieldTable.Interval(typeId, field, v)); }
    static Vector2 SV(Seed s, string n, Vector2 d) { return s == null ? d : s.Vec(n, d); }
    static float SF(Seed s, string n, double d) { return s == null ? (float)d : s.F(n, d); }
    /// <summary>Exact point vs wire value: does the wire quantization of p reproduce the decoded vector?</summary>
    static bool InWireBox(int typeId, string field, Vector2 p, Vector2 wire)
    {
        var x = FieldTable.Interval(typeId, field, wire.X, 0); var y = FieldTable.Interval(typeId, field, wire.Y, 1);
        return x.Contains(p.X) && y.Contains(p.Y);
    }

    static int Run(string root, string[] args)
    {
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        string outputs = Path.Combine(repo, "outputs");
        Func<int, string, string> arg = (i, def) => args.Length > i && args[i] != "-" ? args[i] : def;
        string tracksPath = arg(1, Path.Combine(outputs, "Data host - v410 melee throw area tracks.jsonl"));
        string clockPath = arg(2, Path.Combine(outputs, "Data host - v410 world clock.json"));
        string outPath = arg(3, Path.Combine(outputs, "Data host - exact gates.json"));
        RetailRuntime.Install(root);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        var cat = RetailCatalog.Load(root);
        StrikeRules.InstallDefaults(cat);
        SchemaQuant.Install(root);
        tally = new ExactTally("Strikes", "Strikes stream (Strikes/*.cs, specs/melee-throw-area.md)");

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
        var radius = new Dictionary<int, float>();
        var objs = new List<Obj>();
        foreach (var line in File.ReadLines(tracksPath))
        {
            var r = (Dictionary<string, object>)js.DeserializeObject(line);
            var o = new Obj { R = r, Rec = (string)r["recording"], Name = (string)r["objectName"], Template = (string)r["template"], TypeId = I(r["objectTypeId"]),
                S = I(r["spawnTick"]), Removal = r["removalTick"] == null ? (int?)null : I(r["removalTick"]), Id = Id(r["entity"]),
                Owner = r["owner"] == null ? default(EntityId) : Id(r["owner"]), Spawn = (Dictionary<string, object>)r["spawnState"], Tracks = new List<Track>() };
            o.Clock = clocks[o.Rec];
            o.Team = o.Spawn.ContainsKey("Team") ? I(o.Spawn["Team"]) : 0;
            foreach (Dictionary<string, object> ch in (object[])r["characterTrack"])
            {
                var t = new Track { Id = Id(ch["entity"]), Type = I(ch["type"]), Team = ch["Team"] == null ? -1 : I(ch["Team"]) };
                float rad;
                if (!radius.TryGetValue(t.Type, out rad)) { RetailType ct; RetailState st; rad = cat.TryGet(t.Type, out ct) && ct.TryState("SpellCollisionRadius", out st) ? (float)st.DefaultFloat : 0.5f; radius[t.Type] = rad; }
                t.Radius = rad;
                foreach (object[] ps in (object[])ch["poses"]) t.Poses[I(ps[0])] = ps;
                o.Tracks.Add(t);
            }
            r.Remove("charactersAtRemoval"); r.Remove("characterTrack");
            objs.Add(o);
        }
        Out.WriteLine("objects " + objs.Count);
        var bySpawn = objs.ToLookup(o => o.Rec + "/" + o.S);
        var maps = new Dictionary<string, StrikeMap>(); var gateX = new Dictionary<string, float>();
        foreach (var g in objs.Select(o => MapOf(mapOf, o.Rec)).Distinct())
        {
            maps[g] = new StrikeMap(root, g);
            var geo = StaticCollisionSolver<int>.LoadLevelGeometry(Path.Combine(root, "Battlerite", "Maps", g + ".clg"), false);
            float gx = float.MaxValue;
            foreach (var e in geo.SpatialMapData.RuntimeEdges)
                if ((e.Flags & GeometryCollisionFlags.SpawnBlock) != 0) gx = Math.Min(gx, Math.Min(Math.Abs(e.Pos1.X), Math.Abs(e.Pos2.X)));
            gateX[g] = gx == float.MaxValue ? 17f : gx;
        }

        RunMelee(cat, objs);
        RunThrow(cat, objs, bySpawn, maps, gateX, mapOf);
        RunArea(cat, objs, bySpawn);
        RunPBAoE(cat, objs);
        RunBeam(cat, objs);

        tally.Extra["fieldQuantization"] = FieldTable.Resolved.Where(kv => kv.Value != null).GroupBy(kv => kv.Value.ToString()).ToDictionary(g => g.Key, g => (object)g.Count());
        tally.Extra["fieldTableLog"] = FieldTable.Log.Take(30).ToList();
        tally.Extra["note"] = "Scored checks of Strikes/Harness/StrikesGate.cs with the same pass rules and tolerances; position checks against a wire Position (spawnAtOwner, PBAoE position) are re-judged exactly: noise when the exact owner pose lies inside the wire value's quantization box.";
        ExactReport.Write(outPath, "Strikes", tally.ToJson());
        var tot = tally.CheckTotals();
        Out.WriteLine("Strikes checks " + tot[0] + ": pass " + tot[1] + ", noise-only fail " + tot[2] + ", real fail " + tot[3]);
        Out.WriteLine("wrote " + outPath);
        return 0;
    }
    static string MapOf(Dictionary<string, string> m, string rec) { string g; return m.TryGetValue(rec, out g) ? g : DefaultMap; }

    // ---------------------------------------------------------------- melee
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s+Gen:\s*(\d+)");
    static List<EntityId> Ids(object v)
    {
        var l = new List<EntityId>();
        if (v == null) return l;
        var s = v as string;
        if (s != null) { foreach (Match m in IdRx.Matches(s)) l.Add(new EntityId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))); return l; }
        var a = v as object[];
        if (a != null && a.Length == 2 && !(a[0] is object[])) { l.Add(new EntityId(I(a[0]), I(a[1]))); return l; }
        if (a != null) foreach (var x in a) l.AddRange(Ids(x));
        return l;
    }

    static void RunMelee(RetailCatalog cat, List<Obj> objs)
    {
        foreach (var o in objs.Where(x => x.Template == "Melee"))
        {
            var def = MeleeDef.For(cat.Get(o.TypeId));
            if (o.Removal.HasValue)
                Check(o, "removalTick", s =>
                {
                    var m0 = Melee.Spawn(def, o.Id, o.Owner, o.Team, new Vector2(0, 0), new Vector2(1, 0), new GateWorld { Now = o.Clock[o.S] });
                    int pred = -1;
                    for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 200; k++) if (m0.Tick(new GateWorld { Now = o.Clock[k] })) { pred = k; break; }
                    return pred == o.Removal.Value;
                }, null);
            var recorded = Ids(o.Spawn.ContainsKey("TargetsHit") ? o.Spawn["TargetsHit"] : null);
            bool changedLater = false;
            foreach (Dictionary<string, object> u in (object[])o.R["updates"])
            {
                var f = (Dictionary<string, object>)u["fields"];
                if (f.ContainsKey("TargetsHit") && !new HashSet<EntityId>(Ids(f["TargetsHit"])).SetEquals(recorded)) changedLater = true;
            }
            Check(o, "targetsHitFinalAtSpawn", s => !changedLater, null);
            var op = o.Pose(o.Owner, o.S);
            if (op == null || op[6] == null || !o.Clock.ContainsKey(o.S)) continue;
            var w = World(o, o.S);
            var ownerPos = V2.Make(D(op[1]), D(op[2]));
            int ct = o.OwnerTrack.Type;
            bool useAim = def.AimField == "AimDirection" && op[5] != null;
            string field = useAim ? "AimDirection" : "AimDirectionOffset";
            var dir0 = useAim ? Vec(op[5]) : Vec(op[6]);
            var space = new SeedSpace(); AddDir(space, field, ct, field, dir0);
            var charIds = new HashSet<EntityId>(o.Tracks.Select(t => t.Id));
            bool nonChar = recorded.Any(h => !charIds.Contains(h));
            Func<Seed, List<EntityId>> hits = s => Melee.Spawn(def, o.Id, o.Owner, o.Team, ownerPos, SV(s, field, dir0), w).TargetsHit.ToList();
            Func<Seed, string> lab = s => string.Join(",", hits(s).Select(x => x.ToString()).OrderBy(x => x));
            if (nonChar)
                Check(o, "hitsNonCharConsistent", s => hits(s).All(h => recorded.Contains(h)), space, () => new { pred = hits(null).Select(x => x.ToString()), recorded = recorded.Select(x => x.ToString()) }, lab);
            else
                Check(o, "hits", s => new HashSet<EntityId>(hits(s)).SetEquals(recorded), space, () => new { pred = hits(null).Select(x => x.ToString()), recorded = recorded.Select(x => x.ToString()), aimField = field }, lab);
        }
    }

    // ---------------------------------------------------------------- throw
    static bool BarriersUp(Obj o, int tick, float gx)
    {
        var side = new Dictionary<int, int>();
        foreach (var t in o.Tracks)
        {
            object[] p; if (!t.Poses.TryGetValue(tick, out p) || p[1] == null || HasFlag(p, "IsDead") || HasFlag(p, "IsUnHitable")) continue;
            double x = D(p[1]); if (Math.Abs(x) < RoomX) return false;
            int sg = Math.Sign(x), cur;
            if (side.TryGetValue(t.Team, out cur) && cur != sg) return false;
            side[t.Team] = sg;
        }
        return side.Count >= 2 && side.Values.Distinct().Count() == side.Count;
    }
    static bool TargetOk(Vector2 ps, Vector2 pt, Vector2 ws, Vector2 wt)
    {
        double lp = V2.Dist(ps, pt), lw = V2.Dist(ws, wt);
        return Math.Abs(lp - lw) <= 0.03 && V2.Dist(pt, wt) <= 0.03 + QuantDir * lw + V2.Dist(ps, ws);
    }

    static void RunThrow(RetailCatalog cat, List<Obj> objs, ILookup<string, Obj> bySpawn, Dictionary<string, StrikeMap> maps, Dictionary<string, float> gateX, Dictionary<string, string> mapOf)
    {
        foreach (var o in objs.Where(x => x.Template == "Throw"))
        {
            var def = ThrowDef.For(cat.Get(o.TypeId));
            var map = maps[MapOf(mapOf, o.Rec)];
            float gx = gateX[MapOf(mapOf, o.Rec)];
            var op = o.Pose(o.Owner, o.S);
            Vector2? wStart = o.Spawn.ContainsKey("StartPosition") ? Vec(o.Spawn["StartPosition"]) : (Vector2?)null;
            Vector2? wTarget = o.Spawn.ContainsKey("TargetPosition") ? Vec(o.Spawn["TargetPosition"]) : (Vector2?)null;
            float wDur = o.Spawn.ContainsKey("Duration") ? (float)D(o.Spawn["Duration"]) : 0f;
            bool hostTarget = def.Rule != null && def.Rule.TargetFromHost;
            Throw data = null;
            if (op != null && op[5] != null && op[8] != null && !hostTarget)
            {
                bool up = BarriersUp(o, o.S, gx);
                int ct = o.OwnerTrack.Type;
                var aim0 = Vec(op[5]); double len0 = D(op[8]);
                var space = new SeedSpace(); AddDir(space, "AimDirection", ct, "AimDirection", aim0); AddSca(space, "AimLength", ct, "AimLength", len0);
                var ownerPos = V2.Make(D(op[1]), D(op[2]));
                Func<Seed, Throw> spawn = s => { map.SpawnBarriersUp = up; return Throw.Spawn(def, o.Id, o.Owner, o.Team, ownerPos, SV(s, "AimDirection", aim0), SF(s, "AimLength", len0), map, o.Clock[o.S]); };
                data = spawn(null);
                if (wStart.HasValue) Check(o, "startPosition", s => V2.Dist(spawn(s).StartPosition, wStart.Value) <= PosTol, space, () => new { pred = P(spawn(null).StartPosition), wire = P(wStart.Value) });
                if (wTarget.HasValue)
                    Check(o, "targetPosition", s => { var d = spawn(s); return TargetOk(d.StartPosition, d.TargetPosition, wStart ?? d.StartPosition, wTarget.Value); }, space,
                        () => { var d = spawn(null); return new { pred = P(d.TargetPosition), raw = P(d.RawTarget), wire = P(wTarget.Value), barriersUp = up }; });
                Check(o, "duration", s => { var d = spawn(s); return Math.Abs(def.DurationFor(V2.Dist(d.StartPosition, d.TargetPosition)) - wDur) < 0.006; }, space,
                    () => { var d = spawn(null); return new { pred = def.DurationFor(V2.Dist(d.StartPosition, d.TargetPosition)), wire = wDur }; });
                if (def.Rule != null && def.Rule.LineFollowUp && o.Spawn.ContainsKey("Position01"))
                    Check(o, "position01/02", s => { var d = spawn(s); return V2.Dist(d.Position01, Vec(o.Spawn["Position01"])) <= 0.03 + QuantDir * def.SideRange + 0.02 && V2.Dist(d.Position02, Vec(o.Spawn["Position02"])) <= 0.03 + QuantDir * def.SideRange + 0.02; }, space,
                        () => { var d = spawn(null); return new { p1 = P(d.Position01), p2 = P(d.Position02), w1 = o.Spawn["Position01"], w2 = o.Spawn["Position02"] }; });
            }
            if (!wTarget.HasValue) continue;

            // Replay (wire seed) for landing tick and follow-up
            var aim = data != null ? data.AimDirection : (op != null && op[5] != null ? Vec(op[5]) : new Vector2(1, 0));
            var start0 = wStart ?? (op != null ? V2.Make(D(op[1]), D(op[2])) : wTarget.Value);
            var rs = new SeedSpace();
            if (wStart.HasValue) AddVec(rs, "StartPosition", o.TypeId, "StartPosition", wStart.Value);
            AddVec(rs, "TargetPosition", o.TypeId, "TargetPosition", wTarget.Value);
            if (o.Spawn.ContainsKey("Duration")) AddSca(rs, "Duration", o.TypeId, "Duration", wDur);
            Func<Seed, Tuple<int, ThrowLanding>> land = s =>
            {
                var th = Throw.FromSynced(def, o.Id, o.Owner, o.Team, wStart.HasValue ? SV(s, "StartPosition", start0) : start0, SV(s, "TargetPosition", wTarget.Value), SF(s, "Duration", wDur), aim, o.Clock[o.S]);
                for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 400; k++) { var l = th.Tick(World(o, k)); if (l != null) return Tuple.Create(k, l); }
                return Tuple.Create(-1, (ThrowLanding)null);
            };
            if (o.Removal.HasValue) Check(o, "landingTick", s => land(s).Item1 == o.Removal.Value, rs, () => new { pred = land(null).Item1, actual = o.Removal }, s => "dt=" + (land(s).Item1 - o.Removal.Value));
            if (!o.Removal.HasValue || def.FollowUp == null) continue;
            if (land(null).Item2 == null) continue;
            var kids = bySpawn[o.Rec + "/" + o.Removal.Value].Where(c => c.Owner == o.Owner && c.TypeId == def.FollowUp.Id).ToList();
            bool inData = AreaDef.IsArea(def.FollowUp) || ThrowDef.IsThrow(def.FollowUp) || MeleeDef.IsMelee(def.FollowUp) || PBAoEDef.IsPBAoE(def.FollowUp);
            if (!inData) continue;
            Check(o, "followUp:" + def.FollowUp.Name, s =>
            {
                var l = land(s).Item2; if (l == null) return false;
                return kids.Any(c =>
                {
                    var pos = c.Spawn.ContainsKey("Position") ? Vec(c.Spawn["Position"]) : (Vector2?)null;
                    var st = c.Spawn.ContainsKey("StartPosition") ? Vec(c.Spawn["StartPosition"]) : (Vector2?)null;
                    return pos.HasValue && V2.Dist(pos.Value, l.FollowUpPosition) <= FollowTol && (!st.HasValue || V2.Dist(st.Value, l.FollowUpStart) <= FollowTol);
                });
            }, rs, () => new { pred = P(land(null).Item2.FollowUpPosition), kids = kids.Select(c => c.Spawn.ContainsKey("Position") ? c.Spawn["Position"] : null).ToList() });
        }
    }

    // ---------------------------------------------------------------- area
    static void RunArea(RetailCatalog cat, List<Obj> objs, ILookup<string, Obj> bySpawn)
    {
        foreach (var o in objs.Where(x => x.Template == "AreaObject"))
        {
            var def = AreaDef.For(cat.Get(o.TypeId));
            if (!o.Spawn.ContainsKey("Position")) continue;
            var pos = Vec(o.Spawn["Position"]);
            Vector2? st = o.Spawn.ContainsKey("StartPosition") ? Vec(o.Spawn["StartPosition"]) : (Vector2?)null;
            Vector2? dir = o.Spawn.ContainsKey("Direction") ? Vec(o.Spawn["Direction"]) : (Vector2?)null;
            float? rad = o.Spawn.ContainsKey("Radius") ? (float)D(o.Spawn["Radius"]) : (float?)null;
            bool fromThrow = bySpawn[o.Rec + "/" + o.S].Any(p => p.Template == "Throw") || objs.Any(p => p.Template == "Throw" && p.Rec == o.Rec && p.Removal == o.S && p.Owner == o.Owner);
            var op = o.Pose(o.Owner, o.S);
            if (!(def.Rule != null && !def.Rule.Modeled) && !fromThrow && op != null)
            {
                var opos = V2.Make(D(op[1]), D(op[2]));
                Check(o, "spawnAtOwner", s => s == null ? V2.Dist(opos, pos) <= PosTol : InWireBox(o.TypeId, "Position", opos, pos), new SeedSpace().AddRaw("ownerPoseVsWireBox", DimKind.Scalar, 0, 1, 0), () => new { owner = P(opos), wire = P(pos) });
            }
            var sp = new SeedSpace();
            AddVec(sp, "Position", o.TypeId, "Position", pos);
            if (st.HasValue) AddVec(sp, "StartPosition", o.TypeId, "StartPosition", st.Value);
            if (dir.HasValue) AddDir(sp, "Direction", o.TypeId, "Direction", dir.Value);
            if (rad.HasValue) AddSca(sp, "Radius", o.TypeId, "Radius", rad.Value);
            Func<Seed, int> removed = s =>
            {
                var a = new AreaObject(def, o.Id, o.Owner, o.Team, SV(s, "Position", pos), st.HasValue ? SV(s, "StartPosition", st.Value) : (Vector2?)null, dir.HasValue ? SV(s, "Direction", dir.Value) : (Vector2?)null,
                    rad.HasValue ? SF(s, "Radius", rad.Value) : (float?)null, o.Clock[o.S]);
                for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 600; k++)
                {
                    int next = o.Clock.ContainsKey(k + 1) ? o.Clock[k + 1] : o.Clock[k] + StrikeClock.DefaultTickMillis;
                    var r = a.Tick(World(o, k), next);
                    if (r == null) break;
                    if (r.Removed) return k;
                }
                return -1;
            };
            if (o.Removal.HasValue) Check(o, "removalTick", s => removed(s) == o.Removal.Value, sp, () => new { pred = removed(null), actual = o.Removal }, s => "dt=" + (removed(s) - o.Removal.Value));
            if (def.HasTicks)
            {
                var payload = o.R["removal"] as Dictionary<string, object>;
                bool ok = payload != null && payload.ContainsKey(AreaDef.TicksRemovalKey.ToString(Inv));
                Check(o, "removalPayload", s => ok, null);
            }
        }
    }

    // ---------------------------------------------------------------- PBAoE
    static void RunPBAoE(RetailCatalog cat, List<Obj> objs)
    {
        foreach (var o in objs.Where(x => x.Template == "PBAoE"))
        {
            var def = PBAoEDef.For(cat.Get(o.TypeId));
            var op = o.Pose(o.Owner, o.S);
            Vector2? wpos = o.Spawn.ContainsKey("Position") ? Vec(o.Spawn["Position"]) : (Vector2?)null;
            Vector2? wdir = o.Spawn.ContainsKey("Direction") ? Vec(o.Spawn["Direction"]) : (Vector2?)null;
            if (op != null)
            {
                var pos = V2.Make(D(op[1]), D(op[2]));
                if (wpos.HasValue) Check(o, "position", s => s == null ? V2.Dist(pos, wpos.Value) <= PosTol : InWireBox(o.TypeId, "Position", pos, wpos.Value), new SeedSpace().AddRaw("ownerPoseVsWireBox", DimKind.Scalar, 0, 1, 0), () => new { pred = P(pos), wire = P(wpos.Value) });
                if (wdir.HasValue && op[5] != null)
                {
                    var ds = new SeedSpace(); AddDir(ds, "AimDirection", o.OwnerTrack.Type, "AimDirection", Vec(op[5]));
                    Check(o, "direction(<=2deg)", s => RetailGeometry.AngleDeg(SV(s, "AimDirection", Vec(op[5])), wdir.Value) <= 2, ds, () => new { aim = op[5], wire = P(wdir.Value) });
                }
            }
            var seed = wpos ?? (op != null ? V2.Make(D(op[1]), D(op[2])) : new Vector2(0, 0));
            var sp = new SeedSpace();
            if (wpos.HasValue) AddVec(sp, "Position", o.TypeId, "Position", wpos.Value);
            if (wdir.HasValue) AddDir(sp, "Direction", o.TypeId, "Direction", wdir.Value);
            Func<Seed, int> removed = s =>
            {
                var p = new PBAoE(def, o.Id, o.Owner, o.Team, wpos.HasValue ? SV(s, "Position", seed) : seed, wdir.HasValue ? SV(s, "Direction", wdir.Value) : new Vector2(1, 0), o.Clock[o.S]);
                for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 200; k++) { var r = p.Tick(World(o, k)); if (r.Removed) return k; }
                return -1;
            };
            if (o.Removal.HasValue) Check(o, "removalTick", s => removed(s) == o.Removal.Value, sp, () => new { pred = removed(null), actual = o.Removal });
        }
    }

    // ---------------------------------------------------------------- beam
    static void RunBeam(RetailCatalog cat, List<Obj> objs)
    {
        BeamTiming.StepScale = Math.PI;
        foreach (var o in objs.Where(x => x.Template == "Beam"))
        {
            var t = cat.Get(o.TypeId);
            float? dur = o.Spawn.ContainsKey("Duration") ? (float)D(o.Spawn["Duration"]) : (float?)null;
            Vector2 d0 = o.Spawn.ContainsKey("Direction") ? Vec(o.Spawn["Direction"]) : new Vector2(1, 0);
            if (!o.Removal.HasValue) continue;
            var sp = new SeedSpace(); if (dur.HasValue) AddSca(sp, "Duration", o.TypeId, "Duration", dur.Value);
            Func<Seed, int> natural = s =>
            {
                var bb = new BeamTiming(t, dur.HasValue ? SF(s, "Duration", dur.Value) : (float?)null, d0, o.Clock[o.S]);
                for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 300; k++) if (bb.Tick(o.Clock[k], d0)) return k;
                return -1;
            };
            int nat = natural(null);
            if (o.Removal.Value >= nat) Check(o, "naturalEndTick", s => o.Removal.Value == natural(s), sp, () => new { pred = nat, actual = o.Removal });
        }
    }

    static double[] P(Vector2 v) { return new[] { Math.Round(v.X, 3), Math.Round(v.Y, 3) }; }
    static int I(object o) { return Convert.ToInt32(o, Inv); }
    static double D(object o) { return Convert.ToDouble(o, Inv); }
    static EntityId Id(object o) { var a = (object[])o; return new EntityId(I(a[0]), I(a[1])); }
    static Vector2 Vec(object o) { var a = (object[])o; return V2.Make(D(a[0]), D(a[1])); }
}
