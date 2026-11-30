// ExactMovementGate.exe [gameRoot|-] [tracks.jsonl|-] [actorsDir|-] [out.json|-]
// Copy of the displacement replay of Movement/MovementGate.cs (baseline tunables) with an exact pass. Per object three checks,
// as the raw gate scores them: position (max per-tick error <= 0.1 m), removal tick, character flags. Each failing check is
// re-run with the wire-seeded displacement inputs drawn inside their quantization intervals: spawn TargetPosition, Duration,
// LerpFactor and every later wire update of TargetPosition / Duration / LerpFactor. The moved character's recorded transform
// positions (float32) and world-clock milliseconds are exact. Walking (locomotion) is not replay-seeded from quantized state and is
// not re-scored here. Writes the "Movement" section of outputs/Data host - exact gates.json.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Components;
using DataHost.Exact;
using DataHost.Movement;
using MathCore;

static class ExactMovementGate
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Tol = 0.05, TolLoose = 0.1;
    const string DefaultMap = "37bc7bd5353c26b4e93cb844b3c67c12";
    const int DummyType = 402645651;
    static TextWriter Out;

    static int Main(string[] args)
    {
        string gr = args.Length > 0 && args[0] != "-" ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(gr, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new System.Reflection.AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null; };
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        return Run(gr, args);
    }

    sealed class Pose
    {
        public int T, Ms; public double X, Y; public Dictionary<string, object> S;
        public Vector2 P { get { return V2.Make(X, Y); } }
        public bool? Flag(string k) { object o; return S.TryGetValue(k, out o) && o is bool ? (bool?)(bool)o : null; }
        public int? CollisionFlags { get { object o; return S.TryGetValue("CollisionFlags", out o) && o != null ? EnumVal(o) : null; } }
    }
    sealed class Obj
    {
        public string Rec, Name, MovedKey; public int TypeId, S; public int? E;
        public Dictionary<string, object> Spawn, Removal; public List<KeyValuePair<int, Dictionary<string, object>>> Updates = new List<KeyValuePair<int, Dictionary<string, object>>>();
        public SortedDictionary<int, Pose> Moved, Owner; public bool OwnerMoves; public DisplacementDef Def; public int[] TargetId, OwnerId;
        public int? NextSpawnOnTarget; public bool TargetIsDummy; public float MovedRadius = 0.6f; public List<Obj> Overlapping = new List<Obj>();
        public bool HitRemoval { get { return Removal != null && (Removal.ContainsKey(RemovalPayload.DashHit.ToString(Inv)) || Removal.ContainsKey(RemovalPayload.Blocked.ToString(Inv))); } }
        public bool OtherPayload { get { return Removal != null && Removal.Keys.Any(k => k != RemovalPayload.Expired.ToString(Inv) && k != RemovalPayload.DashHit.ToString(Inv) && k != RemovalPayload.Blocked.ToString(Inv)); } }
        public string Key { get { return Rec.Substring(0, Math.Min(13, Rec.Length)) + ":" + Name + "@" + S + ">" + MovedKey.Substring(MovedKey.LastIndexOf('/') + 1); } }
    }
    static double D(object o) { return Convert.ToDouble(o, Inv); }
    static int? EnumVal(object o)
    {
        if (o is int) return (int)o;
        var s = Convert.ToString(o, Inv); int i = s.LastIndexOf(':'); if (i < 0) return null;
        int v; return int.TryParse(s.Substring(i + 1).Trim(' ', '}'), NumberStyles.Integer, Inv, out v) ? (int?)v : null;
    }
    static Vector2? V(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) && o is object[] ? (Vector2?)V2.Make(D(((object[])o)[0]), D(((object[])o)[1])) : null; }
    static SortedDictionary<int, Pose> Track(object o)
    {
        var res = new SortedDictionary<int, Pose>();
        var arr = o as object[]; if (arr == null) return null;
        foreach (Dictionary<string, object> p in arr)
            if (p.ContainsKey("x") && p["x"] != null) res[Convert.ToInt32(p["t"])] = new Pose { T = Convert.ToInt32(p["t"]), Ms = Convert.ToInt32(p["ms"]), X = D(p["x"]), Y = D(p["y"]), S = p };
        return res;
    }

    static int Run(string root, string[] args)
    {
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        string outputs = Path.Combine(repo, "outputs");
        Func<int, string, string> arg = (i, def) => args.Length > i && args[i] != "-" ? args[i] : def;
        string tracksPath = arg(1, Path.Combine(outputs, "Data host - v410 movement tracks.jsonl"));
        string actorsDir = arg(2, Path.Combine(Path.GetTempPath(), @"movement-tracks\actors"));
        string outPath = arg(3, Path.Combine(outputs, "Data host - exact gates.json"));
        RetailRuntime.Install(root);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        var cat = RetailCatalog.Load(root);
        SchemaQuant.Install(root);

        var objs = new List<Obj>();
        foreach (var line in File.ReadLines(tracksPath))
        {
            var r = (Dictionary<string, object>)js.DeserializeObject(line);
            var o = new Obj { Rec = (string)r["recording"], Name = (string)r["objectName"], TypeId = Convert.ToInt32(r["objectTypeId"]), S = Convert.ToInt32(r["spawnTick"]),
                              E = r["removalTick"] == null ? (int?)null : Convert.ToInt32(r["removalTick"]), Spawn = (Dictionary<string, object>)r["spawnState"], Removal = r["removal"] as Dictionary<string, object> };
            o.TargetId = r["target"] == null ? null : ((object[])r["target"]).Select(Convert.ToInt32).ToArray();
            o.OwnerId = r["owner"] == null ? null : ((object[])r["owner"]).Select(Convert.ToInt32).ToArray();
            foreach (Dictionary<string, object> u in (object[])r["updates"]) o.Updates.Add(new KeyValuePair<int, Dictionary<string, object>>(Convert.ToInt32(u["tick"]), (Dictionary<string, object>)u["fields"]));
            object tch; o.TargetIsDummy = r.TryGetValue("targetChampion", out tch) && tch != null && Convert.ToInt32(tch) == DummyType;
            o.OwnerMoves = o.TargetId == null || (o.OwnerId != null && o.TargetId.SequenceEqual(o.OwnerId));
            object tt; r.TryGetValue("targetTrack", out tt); object ot; r.TryGetValue("ownerTrack", out ot);
            o.Owner = Track(ot);
            o.Moved = o.OwnerMoves ? o.Owner : Track(tt);
            var mid = o.TargetId ?? o.OwnerId;
            o.MovedKey = o.Rec + "/" + (mid == null ? "?" : mid[0] + ":" + mid[1]);
            RetailType t; if (cat.TryGet(o.TypeId, out t)) o.Def = DisplacementDef.For(t);
            object mc; r.TryGetValue(o.OwnerMoves ? "ownerChampion" : "targetChampion", out mc);
            RetailType ct; RetailState rs;
            if (mc != null && cat.TryGet(Convert.ToInt32(mc), out ct)) { if (ct.TryState("MapCollisionRadius", out rs)) o.MovedRadius = (float)rs.DefaultFloat; }
            objs.Add(o);
        }
        foreach (var g in objs.GroupBy(o => o.MovedKey))
            foreach (var o in g)
            {
                var later = g.Where(x => x != o && x.S > o.S).Select(x => x.S).DefaultIfEmpty(int.MaxValue).Min();
                if (later != int.MaxValue) o.NextSpawnOnTarget = later;
                o.Overlapping = g.Where(x => x != o && x.E.HasValue && o.E.HasValue && x.S <= o.E && x.E >= o.S).ToList();
            }
        Out.WriteLine("objects " + objs.Count);

        // maps exactly as the raw gate (spawn gates from object tracks + actor histories)
        var actorMap = new Dictionary<string, string>(); var actorPts = new Dictionary<string, List<Vector2>>();
        if (Directory.Exists(actorsDir))
            foreach (var f in Directory.GetFiles(actorsDir, "*.actors.json"))
            {
                var d = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(f));
                string map = (string)d["map"]; actorMap[Path.GetFileName(f).Replace(".actors.json", "")] = map;
                List<Vector2> pl; if (!actorPts.TryGetValue(map, out pl)) actorPts[map] = pl = new List<Vector2>();
                foreach (var kv in (Dictionary<string, object>)d["actors"])
                {
                    var st = new Dictionary<string, object>();
                    var rowsByTick = new SortedDictionary<int, Vector2?>();   // raw gate: one row per tick (last state wins), sorted
                    foreach (object[] h in (object[])((Dictionary<string, object>)kv.Value)["history"])
                    {
                        foreach (var fk in (Dictionary<string, object>)h[1]) st[fk.Key] = fk.Value;
                        object x, y, dead; bool isDead = st.TryGetValue("IsDead", out dead) && dead is bool && (bool)dead;
                        rowsByTick[Convert.ToInt32(h[0])] = st.TryGetValue("x", out x) && st.TryGetValue("y", out y) && x != null && !isDead ? V2.Make(D(x), D(y)) : (Vector2?)null;
                    }
                    foreach (var p in rowsByTick.Values) if (p.HasValue) pl.Add(p.Value);
                }
            }
        else Out.WriteLine("actors dir missing: " + actorsDir + " (spawn-gate detection uses object tracks only)");
        var maps = new Dictionary<string, MovementMap>();
        foreach (var g in objs.GroupBy(o => MapFor(actorMap, o.Rec)))
        {
            var pts = new List<Vector2>();
            foreach (var o in g) foreach (var tr in new[] { o.Moved, o.Owner }) if (tr != null) foreach (var p in tr.Values) if (p.Flag("IsDead") != true) pts.Add(p.P);
            List<Vector2> ap; if (actorPts.TryGetValue(g.Key, out ap)) pts.AddRange(ap);
            var mm = new MovementMap(root, g.Key); maps[g.Key] = mm;
            var probe = new MapGeometry(root, g.Key);
            foreach (int id in probe.PolygonsContaining(pts.Where((p, i) => i % 7 == 0), MapGeometry.SpawnBlock)) mm.DisableGeometry(id);
        }
        ResetTunables();

        var tally = new ExactTally("Movement", "Movement stream (Movement/Displacement.cs, specs/movement.md)");
        var unscored = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int done = 0;
        foreach (var o in objs)
        {
            var map = maps[MapFor(actorMap, o.Rec)];
            var r0 = ReplayOne(o, map, null);
            if (r0.Status != "scored") { int c; unscored.TryGetValue(r0.Status, out c); unscored[r0.Status] = c + 1; continue; }
            var checks = new List<KeyValuePair<string, Func<ObjResult, bool>>> {
                new KeyValuePair<string, Func<ObjResult, bool>>("position(max<=0.1)", x => x.MaxErr <= TolLoose),
                new KeyValuePair<string, Func<ObjResult, bool>>("removalTick", x => x.RemovalOk || x.RemovalClass == "noRecordedRemoval"),
                new KeyValuePair<string, Func<ObjResult, bool>>("flags", x => x.FlagsOk) };
            var failing = checks.Where(c => !c.Value(r0)).ToList();
            foreach (var c in checks.Where(c => c.Value(r0))) tally.Add(o.Key, o.Name, c.Key, Verdict.Pass);
            if (failing.Count == 0) continue;
            var space = Space(o);
            var verdict = failing.ToDictionary(c => c.Key, c => new EnsembleResult { Verdict = Verdict.Real, FreeDims = space.Free });
            int tried = 0; bool jointPass = false; Seed jointWitness = null;
            foreach (var s in space.Points(space.Free == 0 ? 0 : Ensemble.RandomSamples, space.Free == 0 ? 0 : Ensemble.MaxCorners, o.S ^ o.TypeId))
            {
                tried++;
                ObjResult rs;
                try { rs = ReplayOne(o, map, s); } catch (Exception) { continue; }
                foreach (var c in failing)
                {
                    var e = verdict[c.Key]; e.Tried = tried;
                    if (c.Key.StartsWith("position")) { e.OutcomeMin = Math.Min(e.OutcomeMin ?? double.MaxValue, Math.Round(rs.MaxErr, 4)); e.OutcomeMax = Math.Max(e.OutcomeMax ?? double.MinValue, Math.Round(rs.MaxErr, 4)); }
                    else if (c.Key == "removalTick" && rs.PredRemoval.HasValue && o.E.HasValue) { double dt = rs.PredRemoval.Value - o.E.Value; e.OutcomeMin = Math.Min(e.OutcomeMin ?? double.MaxValue, dt); e.OutcomeMax = Math.Max(e.OutcomeMax ?? double.MinValue, dt); }
                    if (e.Verdict != Verdict.Noise && c.Value(rs)) { e.Verdict = Verdict.Noise; e.Witness = s; }
                }
                if (!jointPass && failing.All(c => c.Value(rs))) { jointPass = true; jointWitness = s; }
                if (failing.All(c => verdict[c.Key].Verdict == Verdict.Noise) && jointPass) break;
                if (space.Free == 0) break;
            }
            foreach (var c in failing)
            {
                var e = verdict[c.Key]; if (e.Tried == 0) e.Tried = tried;
                string cls = c.Key == "removalTick" ? "removal:" + r0.RemovalClass + (r0.PredRemoval.HasValue && o.E.HasValue ? (r0.PredRemoval < o.E ? " early" : r0.PredRemoval > o.E ? " late" : "") : " none")
                    : c.Key == "flags" ? "flags:" + string.Join(",", r0.FlagMiss.Select(m => m.Split('@')[0]).Distinct())
                    : "position:" + (r0.DivergeTick.HasValue ? "diverge" : "loose") + (r0.WallHits > 0 ? "+walls" : "");
                tally.Add(o.Key, o.Name, c.Key, e.Verdict, o.Def.Kind + " " + cls, new Dictionary<string, object> {
                    { "kind", o.Def.Kind.ToString() }, { "maxErr", Math.Round(r0.MaxErr, 4) }, { "divergeTick", r0.DivergeTick }, { "predRemoval", r0.PredRemoval }, { "predReason", r0.PredReason },
                    { "recRemoval", o.E }, { "removalClass", r0.RemovalClass }, { "flagMiss", r0.FlagMiss }, { "wallHits", r0.WallHits }, { "jointNoise(all failing checks by one seed)", jointPass }, { "seedBox", space.ToJson() } }, e);
            }
            if (++done % 25 == 0) Out.WriteLine("  ensembles " + done);
        }
        tally.Extra["unscored"] = unscored;
        tally.Extra["fieldQuantization"] = FieldTable.Resolved.Where(kv => kv.Value != null).GroupBy(kv => kv.Value.ToString()).ToDictionary(g => g.Key, g => (object)g.Count());
        tally.Extra["fieldTableLog"] = FieldTable.Log.Take(30).ToList();
        tally.Extra["note"] = "Displacement replay of Movement/MovementGate.cs (baseline tunables: champion MapCollisionRadius, Slide walls, closed loop). Checks per object: position = max per-tick error <= 0.1 m (raw gate positionPass(max<=0.1)), removalTick (external/hit removals count as pass, as in the raw gate), flags (IsTravelling/IsMovementControlled/IsUnHitable/IsImmaterial/CollisionFlags). Walking (locomotion) is not re-scored.";
        ExactReport.Write(outPath, "Movement", tally.ToJson());
        var tot = tally.CheckTotals(); var ob = tally.ObjectTotals();
        Out.WriteLine("Movement checks " + tot[0] + ": pass " + tot[1] + ", noise-only fail " + tot[2] + ", real fail " + tot[3] + "; objects " + ob[0] + ": pass " + ob[1] + ", noise-only " + ob[2] + ", real " + ob[3]);
        Out.WriteLine("wrote " + outPath);
        return 0;
    }

    static void ResetTunables()
    {
        Displacement.DashWalls = Displacement.TravelWalls = Displacement.KnockbackWalls = WallResponse.Slide;
        Displacement.DashUsesObjectRadius = false; Displacement.StepOnStopTick = true; Displacement.ArrivalTickIsMoving = false;
        Displacement.DashStepsOnRemovalTick = false; Displacement.TravelStepsOnRemovalTick = true; Displacement.KnockbackStepsOnRemovalTick = true;
    }
    static string MapFor(Dictionary<string, string> mapOf, string rec) { string m; return mapOf.TryGetValue(rec, out m) ? m : DefaultMap; }

    static SeedSpace Space(Obj o)
    {
        var s = new SeedSpace(); int t = o.TypeId;
        var tp0 = V(o.Spawn, "TargetPosition");
        if (tp0.HasValue) s.AddVec("TargetPosition", FieldTable.Interval(t, "TargetPosition", tp0.Value.X, 0), FieldTable.Interval(t, "TargetPosition", tp0.Value.Y, 1));
        object x;
        if (o.Spawn.TryGetValue("Duration", out x) && x != null) s.Add("Duration", FieldTable.Interval(t, "Duration", D(x)));
        if (o.Spawn.TryGetValue("LerpFactor", out x) && x != null) s.Add("LerpFactor", FieldTable.Interval(t, "LerpFactor", D(x)));
        var seen = new HashSet<string>();
        foreach (var u in o.Updates)
        {
            if (u.Key <= o.S) continue;
            string pre = "u" + u.Key + ".";
            var tp = V(u.Value, "TargetPosition");
            if (tp.HasValue && seen.Add(pre + "TargetPosition")) s.AddVec(pre + "TargetPosition", FieldTable.Interval(t, "TargetPosition", tp.Value.X, 0), FieldTable.Interval(t, "TargetPosition", tp.Value.Y, 1));
            if (u.Value.TryGetValue("Duration", out x) && x != null && seen.Add(pre + "Duration")) s.Add(pre + "Duration", FieldTable.Interval(t, "Duration", D(x)));
            if (u.Value.TryGetValue("LerpFactor", out x) && x != null && seen.Add(pre + "LerpFactor")) s.Add(pre + "LerpFactor", FieldTable.Interval(t, "LerpFactor", D(x)));
        }
        // Prior knowledge (stricter noise test): a wire Duration whose interval admits the data Duration constant was the constant
        // (a distance-scaled duration landing in the same 0.01 bin is treated the same way; this can only turn noise into real).
        if (o.Def != null && o.Def.Duration > 0) foreach (var dim in s.Dims.Where(dd => dd.Name.EndsWith("Duration")).Select(dd => dd.Name).ToList()) s.Pin(dim, o.Def.Duration, "data Duration");
        return s;
    }

    static readonly string[] FlagNames = { "IsTravelling", "IsMovementControlled", "IsMovementImpaired", "IsUnHitable", "IsImmaterial", "IsRotationImpaired", "IsInterrupted", "CollisionFlags" };
    sealed class ObjResult
    {
        public string Status; public double MaxErr; public List<double> Errs = new List<double>(); public int? DivergeTick;
        public int? PredRemoval; public string PredReason; public bool RemovalOk; public string RemovalClass;
        public bool FlagsOk = true; public List<string> FlagMiss = new List<string>(); public int WallHits;
    }

    /// <summary>The raw gate's ReplayOne; seed == null uses the decoded values.</summary>
    static ObjResult ReplayOne(Obj o, MovementMap map, Seed seed)
    {
        var r = new ObjResult();
        if (o.Def == null) { r.Status = "noDef"; return r; }
        if (o.Moved == null || !o.Moved.ContainsKey(o.S)) { r.Status = "noTrack"; return r; }
        var tpSpawn = V(o.Spawn, "TargetPosition");
        var tp0 = tpSpawn ?? o.Updates.Select(u => V(u.Value, "TargetPosition")).FirstOrDefault(x => x.HasValue);
        object durO; o.Spawn.TryGetValue("Duration", out durO);
        if (!tp0.HasValue || durO == null) { r.Status = "noTarget"; return r; }
        Func<string, Vector2, Vector2> SV = (n, dv) => seed == null ? dv : seed.Vec(n, dv);
        Func<string, double, float> SF = (n, dv) => seed == null ? (float)dv : seed.F(n, dv);
        var rows = o.Moved; var p0 = rows[o.S];
        var d0 = Displacement.FromState(o.Def, p0.Ms, p0.P, tpSpawn.HasValue ? SV("TargetPosition", tp0.Value) : tp0.Value, SF("Duration", D(durO)));
        d0.Retargeted = true;
        d0.MoverRadius = o.MovedRadius;
        object lf; if (o.Spawn.TryGetValue("LerpFactor", out lf)) d0.LerpFactor = SF("LerpFactor", D(lf));
        Pose prev; if (rows.TryGetValue(o.S - 1, out prev) && prev.CollisionFlags.HasValue) d0.CharacterFlags = prev.CollisionFlags.Value == 2 ? 87 : prev.CollisionFlags.Value;
        var d = d0;
        var upd = o.Updates.GroupBy(u => u.Key).ToDictionary(g => g.Key, g => g.Select(x => x.Value).ToList());
        var pred = new Dictionary<int, Vector2>(); var predFlags = new Dictionary<int, MotionFlags>();
        var pos = p0.P; int last = rows.Keys.Max();
        bool extRemoval = o.HitRemoval || o.OtherPayload;
        for (int t = o.S; t <= last; t++)
        {
            Pose row; if (!rows.TryGetValue(t, out row)) continue;
            List<Dictionary<string, object>> us;
            if (t > o.S && upd.TryGetValue(t, out us))
                foreach (var u in us)
                {
                    string pre = "u" + t + ".";
                    var tp = V(u, "TargetPosition"); if (tp.HasValue) d.TargetPosition = SV(pre + "TargetPosition", tp.Value);
                    object x; if (u.TryGetValue("Duration", out x) && x != null) d.Duration = SF(pre + "Duration", D(x));
                    if (u.TryGetValue("LerpFactor", out x) && x != null) d.LerpFactor = SF(pre + "LerpFactor", D(x));
                    if (u.TryGetValue("ForcedStop", out x) && x is bool && (bool)x) d.Stop(row.Ms);
                }
            if (o.E.HasValue && t == o.E.Value && extRemoval) { r.PredRemoval = t; r.PredReason = o.HitRemoval ? "external:hit" : "external:other"; break; }
            if (o.NextSpawnOnTarget.HasValue && t == o.NextSpawnOnTarget.Value && t > o.S) { r.PredRemoval = t; r.PredReason = "replaced"; break; }
            var st = d.Step(row.Ms, pos, map);
            pos = st.Position; pred[t] = pos; predFlags[t] = st.Flags;
            if (st.WallHit) r.WallHits++;
            if (st.Remove) { r.PredRemoval = t; r.PredReason = st.Reason.ToString(); break; }
        }
        bool early = o.E.HasValue && (r.PredRemoval == null || r.PredRemoval > o.E) && (o.Removal == null || o.Removal.Count == 0) && r.PredReason != "replaced";
        int endScore = o.E ?? last;
        bool endExclusive = early || (r.PredReason != null && (r.PredReason.StartsWith("external") || r.PredReason == "replaced") && r.PredRemoval == o.E);
        if (endExclusive) endScore--;
        var hold = p0.P;
        for (int t = o.S + 1; t <= Math.Min(endScore, last); t++)
        {
            Pose row; if (!rows.TryGetValue(t, out row)) continue;
            Vector2 pp; if (pred.TryGetValue(t, out pp)) hold = pp;
            double e = V2.Dist(hold, row.P);
            r.Errs.Add(e);
            if (e > Tol && r.DivergeTick == null) r.DivergeTick = t - o.S;
        }
        r.MaxErr = r.Errs.Count > 0 ? r.Errs.Max() : 0;
        if (!o.E.HasValue) r.RemovalClass = "noRecordedRemoval";
        else if (r.PredReason != null && r.PredReason.StartsWith("external")) { r.RemovalClass = "external"; r.RemovalOk = true; }
        else if (early) { r.RemovalClass = "earlyNoPayload"; r.RemovalOk = false; }
        else { r.RemovalOk = r.PredRemoval == o.E; r.RemovalClass = r.PredReason == "replaced" ? "replaced" : "expired"; }
        for (int t = o.S; t <= Math.Min(o.E ?? last, last); t++)
        {
            if (o.Overlapping.Any(x => x.S <= t && x.E >= t)) continue;
            Pose row; if (!rows.TryGetValue(t, out row)) continue;
            MotionFlags f; bool have = predFlags.TryGetValue(t, out f);
            if (!have) f = new MotionFlags { CollisionFlags = d.CharacterFlags };
            foreach (var fn in FlagNames)
            {
                if (o.Def.Kind == DisplacementKind.Knockback && fn == "IsInterrupted") continue;
                if (o.TargetIsDummy && (fn == "IsUnHitable" || fn == "IsImmaterial")) continue;
                bool ok;
                if (fn == "CollisionFlags") { var rc = row.CollisionFlags; if (!rc.HasValue) continue; ok = rc.Value == f.CollisionFlags; }
                else { var rv = row.Flag(fn); if (!rv.HasValue) continue; ok = rv.Value == FlagValue(f, fn); }
                if (!ok && (fn == "IsTravelling" || fn == "IsMovementControlled" || fn == "IsUnHitable" || fn == "IsImmaterial" || fn == "CollisionFlags"))
                { r.FlagsOk = false; if (r.FlagMiss.Count < 4) r.FlagMiss.Add(fn + "@" + (t - o.S)); }
            }
        }
        r.Status = "scored";
        return r;
    }
    static bool FlagValue(MotionFlags f, string n)
    {
        switch (n)
        {
            case "IsTravelling": return f.IsTravelling; case "IsMovementControlled": return f.IsMovementControlled; case "IsMovementImpaired": return f.IsMovementImpaired;
            case "IsUnHitable": return f.IsUnHitable; case "IsImmaterial": return f.IsImmaterial; case "IsRotationImpaired": return f.IsRotationImpaired;
            case "IsInterrupted": return f.IsInterrupted;
        }
        return false;
    }
}
