// StrikesGate.exe [gameRoot] [tracks.jsonl|-] [clock.json|-] [out.json|-]
// Replays every v410 Melee / Throw / AreaObject / PBAoE / Beam object through DataHost.Strikes from its recorded spawn
// state (owner pose and aim at the spawn tick, per-tick character poses, world clock) and compares against the original:
//   Melee : TargetsHit (exact set), removal tick
//   Throw : StartPosition / TargetPosition / Duration (data-driven from the owner's pose and aim), landing (removal) tick,
//           follow-up spawn (type, tick, position), landing effects (character health/shield moves vs predicted circle)
//   Area  : removal tick (+ payload), Ticks pulse schedule vs inside-enemy damage, line-area spawn point
//   PBAoE : Position / Direction, removal tick, impact tick evidence
//   Beam  : natural end tick, Direction turn model
// Variant sweeps settle the open items: single-target selection, line melee, throw clamp barrier phase, Parry direction.
// Character poses: a component on tick k sees the poses of snapshot k-1 (pre-move), as in the projectile gate.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using CollisionLibrary;
using DataHost;
using DataHost.Components;
using DataHost.Strikes;
using MathCore;

static class StrikesGate
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const string DefaultMap = "37bc7bd5353c26b4e93cb844b3c67c12";
    const double PosTol = 0.03, FollowTol = 0.05;
    static TextWriter Out;

    static int Main(string[] args)
    {
        string gr = args.Length > 0 && args[0] != "-" ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(gr, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new System.Reflection.AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null; };
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        return Run(gr, args);
    }

    // ---------------------------------------------------------------- data
    sealed class Track { public EntityId Id; public int Type, Team; public float Radius; public Dictionary<int, object[]> Poses = new Dictionary<int, object[]>(); }

    sealed class Obj
    {
        public Dictionary<string, object> R; public string Rec, Name, Template; public int TypeId, S; public int? Removal;
        public EntityId Id, Owner; public int Team; public Dictionary<string, object> Spawn; public List<Track> Tracks; public Dictionary<int, int> Clock;
        public Track OwnerTrack { get { return Tracks.FirstOrDefault(t => t.Id == Owner); } }
        public object[] Pose(EntityId e, int tick) { var t = Tracks.FirstOrDefault(x => x.Id == e); object[] p; return t != null && t.Poses.TryGetValue(tick, out p) && p[1] != null ? p : null; }
    }

    sealed class GateWorld : IWorldQuery
    {
        public int Now; public List<CharacterView> Chars = new List<CharacterView>();
        public int NowMillis { get { return Now; } }
        public IReadOnlyList<CharacterView> Characters { get { return Chars; } }
        public bool SweepMap(Vector2 a, Vector2 b, float r, int f, out MapHit hit) { hit = default(MapHit); return false; }
    }

    static bool HasFlag(object[] p, string f) { return p.Length > 4 && p[4] != null && ((object[])p[4]).Cast<string>().Any(x => x == f); }

    /// <summary>World for tick k: clock of k, character poses of snapshot k + poseOffset (default -1: pre-move).</summary>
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

    // ---------------------------------------------------------------- scoring
    sealed class Tally
    {
        public readonly SortedDictionary<string, int[]> C = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        public void Add(string check, bool pass) { int[] c; if (!C.TryGetValue(check, out c)) C[check] = c = new int[2]; c[0]++; if (pass) c[1]++; }
        public object Json() { var d = new SortedDictionary<string, object>(StringComparer.Ordinal); foreach (var kv in C) d[kv.Key] = new Dictionary<string, object> { { "n", kv.Value[0] }, { "pass", kv.Value[1] }, { "rate", Rate(kv.Value[1], kv.Value[0]) } }; return d; }
    }
    static object Rate(int p, int n) { return n == 0 ? (object)null : Math.Round(100.0 * p / n, 2); }
    static readonly SortedDictionary<string, Tally> byType = new SortedDictionary<string, Tally>(StringComparer.Ordinal);
    static readonly SortedDictionary<string, Tally> byFamily = new SortedDictionary<string, Tally>(StringComparer.Ordinal);
    static readonly List<object> failures = new List<object>();
    static void Score(Obj o, string check, bool pass, Func<object> detail = null)
    {
        Tally t; if (!byType.TryGetValue(o.Name, out t)) byType[o.Name] = t = new Tally(); t.Add(check, pass);
        if (!byFamily.TryGetValue(o.Template, out t)) byFamily[o.Template] = t = new Tally(); t.Add(check, pass);
        if (!pass && failures.Count < 400) failures.Add(new Dictionary<string, object> { { "type", o.Name }, { "check", check }, { "rec", o.Rec }, { "S", o.S }, { "detail", detail == null ? null : detail() } });
    }
    static readonly SortedDictionary<string, SortedDictionary<string, int>> counters = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
    static void Count(string group, string key, int n = 1)
    {
        SortedDictionary<string, int> g; if (!counters.TryGetValue(group, out g)) counters[group] = g = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int v; g.TryGetValue(key, out v); g[key] = v + n;
    }

    /// <summary>Landing/pulse/impact effect evidence on tick k: characters of <paramref name="rel"/> alive and hittable at k whose
    /// Health/Shield moved in the effect's direction between k-1 and k, against the predicted inside set.</summary>
    static void Effects(Obj o, string group, int k, HashSet<EntityId> predicted, Relation rel, bool heal)
    {
        var ownerTeam = o.Team;
        foreach (var t in o.Tracks)
        {
            object[] a, b; if (!t.Poses.TryGetValue(k - 1, out a) || !t.Poses.TryGetValue(k, out b) || b[1] == null) continue;
            if (HasFlag(b, "IsDead") || HasFlag(b, "IsUnHitable")) continue;
            var r = t.Id == o.Owner ? Relation.Self : t.Team == ownerTeam ? Relation.Allies : Relation.Enemies;
            if ((r & rel) == 0) continue;
            double dh = D0(b[3]) - D0(a[3]), ds = D0(b[7]) - D0(a[7]);
            bool moved = heal ? (dh > 0.05 || ds > 0.05) : (dh < -0.05 || ds < -0.05);
            bool inside = predicted.Contains(t.Id);
            Count(group, (moved ? "changed" : "unchanged") + "/" + (inside ? "inside" : "outside"));
        }
    }

    // ---------------------------------------------------------------- run
    static int Run(string root, string[] args)
    {
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        string outputs = Path.Combine(repo, "outputs");
        Func<int, string, string> arg = (i, def) => args.Length > i && args[i] != "-" ? args[i] : def;
        string tracksPath = arg(1, Path.Combine(outputs, "Data host - v410 melee throw area tracks.jsonl"));
        string clockPath = arg(2, Path.Combine(outputs, "Data host - v410 world clock.json"));
        string outPath = arg(3, Path.Combine(outputs, "Data host - strikes gate.json"));
        RetailRuntime.Install(root);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        var cat = RetailCatalog.Load(root);
        StrikeRules.InstallDefaults(cat);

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
                if (!radius.TryGetValue(t.Type, out rad))
                {
                    RetailType ct; RetailState st;
                    rad = cat.TryGet(t.Type, out ct) && ct.TryState("SpellCollisionRadius", out st) ? (float)st.DefaultFloat : 0.5f;
                    radius[t.Type] = rad;
                }
                t.Radius = rad;
                foreach (object[] ps in (object[])ch["poses"]) t.Poses[I(ps[0])] = ps;
                o.Tracks.Add(t);
            }
            r.Remove("charactersAtRemoval"); r.Remove("characterTrack");
            objs.Add(o);
        }
        Out.WriteLine("objects " + objs.Count);
        var bySpawn = objs.ToLookup(o => o.Rec + "/" + o.S);

        // Maps and the barrier-phase proxy (the live host knows the round phase; replays need a proxy, see BarriersUp).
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

        var report = new Dictionary<string, object>();
        var settle = new Dictionary<string, object>();
        RunMelee(cat, objs, settle);
        RunThrow(cat, objs, bySpawn, maps, gateX, mapOf, settle);
        RunArea(cat, objs, bySpawn);
        RunPBAoE(cat, objs);
        RunBeam(cat, objs, settle);

        report["scope"] = "Data-driven Melee/Throw/AreaObject/PBAoE/Beam components (dataserver/Strikes) replayed against the v410 originals " +
            "(dataserver/specs/melee-throw-area.md). Every object is seeded from its recorded spawn state; components see pre-move poses (snapshot k-1) on tick k.";
        report["inputs"] = new Dictionary<string, object> { { "tracks", tracksPath }, { "clock", clockPath }, { "objects", objs.Count },
            { "families", objs.GroupBy(o => o.Template).ToDictionary(g => g.Key, g => (object)g.Count()) },
            { "barrierPhaseProxy", "both teams alive on opposite sides, all |x| >= " + RoomX.ToString(Inv) } };
        report["byFamily"] = byFamily.ToDictionary(k => k.Key, k => k.Value.Json());
        report["byType"] = byType.ToDictionary(k => k.Key, k => k.Value.Json());
        report["effectEvidence"] = counters.ToDictionary(k => k.Key, k => (object)k.Value.ToDictionary(x => x.Key, x => (object)x.Value));
        report["openItems"] = settle;
        report["exceptionRegistry"] = StrikeRules.All.Select(kv => (object)new Dictionary<string, object> { { "typeId", kv.Key }, { "name", kv.Value.Name }, { "modeled", kv.Value.Modeled },
            { "useAimDirection", kv.Value.UseAimDirection }, { "targetFromHost", kv.Value.TargetFromHost }, { "lineFollowUp", kv.Value.LineFollowUp },
            { "affects", kv.Value.Affects.HasValue ? kv.Value.Affects.Value.ToString() : null }, { "note", kv.Value.Note } }).ToList();
        report["failures"] = failures;
        File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in byFamily) foreach (var c in kv.Value.C) Out.WriteLine("{0,-11} {1,-28} {2,5}/{3,-5} {4}%", kv.Key, c.Key, c.Value[1], c.Value[0], Rate(c.Value[1], c.Value[0]));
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

    static void RunMelee(RetailCatalog cat, List<Obj> objs, Dictionary<string, object> settle)
    {
        var selection = Enum.GetValues(typeof(MeleeSelection)).Cast<MeleeSelection>().ToDictionary(s => s, s => new int[2]);
        var selCases = new List<object>();
        var line = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        var parry = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        var parryCases = new List<object>();
        foreach (var o in objs.Where(x => x.Template == "Melee"))
        {
            var def = MeleeDef.For(cat.Get(o.TypeId));
            // Removal
            if (o.Removal.HasValue)
            {
                var m0 = Melee.Spawn(def, o.Id, o.Owner, o.Team, new Vector2(0, 0), new Vector2(1, 0), new GateWorld { Now = o.Clock[o.S] });
                int k = o.S + 1, pred = -1;
                for (; o.Clock.ContainsKey(k) && k < o.S + 200; k++) if (m0.Tick(new GateWorld { Now = o.Clock[k] })) { pred = k; break; }
                Score(o, "removalTick", pred == o.Removal.Value, () => new { pred, actual = o.Removal });
            }
            // Hits
            var recorded = Ids(o.Spawn.ContainsKey("TargetsHit") ? o.Spawn["TargetsHit"] : null);
            bool changedLater = false;
            foreach (Dictionary<string, object> u in (object[])o.R["updates"])
            {
                var f = (Dictionary<string, object>)u["fields"];
                if (f.ContainsKey("TargetsHit") && !new HashSet<EntityId>(Ids(f["TargetsHit"])).SetEquals(recorded)) changedLater = true;
            }
            Score(o, "targetsHitFinalAtSpawn", !changedLater);
            var op = o.Pose(o.Owner, o.S);
            if (op == null || op[6] == null || !o.Clock.ContainsKey(o.S)) { Count("melee", "noOwnerPose"); continue; }
            var w = World(o, o.S);
            var ownerPos = V2.Make(D(op[1]), D(op[2]));
            var aimOff = Vec(op[6]);
            var dir = def.AimField == "AimDirection" && op[5] != null ? Vec(op[5]) : aimOff;
            Vector2 toward = dir;
            {
                // Parry sweep candidate: toward the nearest targetable enemy within Radius + its radius (attacker in melee range).
                var near = w.Chars.Where(c => c.Team != o.Team && !c.IsDead && !c.IsUnHitable && V2.Dist(c.Position, ownerPos) <= def.Radius + c.SpellCollisionRadius)
                    .OrderBy(c => V2.Dist(c.Position, ownerPos)).ToList();
                if (near.Count > 0) toward = new Vector2(near[0].Position.X - ownerPos.X, near[0].Position.Y - ownerPos.Y);
            }
            var m = Melee.Spawn(def, o.Id, o.Owner, o.Team, ownerPos, dir, w);
            var charIds = new HashSet<EntityId>(o.Tracks.Select(t => t.Id));
            bool nonChar = recorded.Any(h => !charIds.Contains(h));
            if (nonChar)
            {
                // Non-character targets (orbs, pets, dummies) are outside the tracks: consistency only (predicted characters are recorded).
                Score(o, "hitsNonCharConsistent", m.TargetsHit.All(h => recorded.Contains(h)), () => new { pred = m.TargetsHit.Select(x => x.ToString()), recorded = recorded.Select(x => x.ToString()) });
            }
            else
                Score(o, "hits", new HashSet<EntityId>(m.TargetsHit).SetEquals(recorded), () => new { pred = m.TargetsHit.Select(x => x.ToString()), recorded = recorded.Select(x => x.ToString()), candidates = m.Candidates.Select(x => x.ToString()) });

            // Selection sweep (non-AreaMelee, >= 2 candidates, one recorded character hit)
            if (!nonChar && !def.AreaMelee && m.Candidates.Count >= 2 && recorded.Count == 1)
            {
                var cand = w.Chars.Where(c => m.Candidates.Contains(c.Id)).ToList();
                var row = new Dictionary<string, object> { { "type", o.Name }, { "rec", o.Rec }, { "S", o.S }, { "recorded", recorded[0].ToString() } };
                foreach (var s in selection.Keys.ToList())
                {
                    var pick = m.Pick(cand, s).Id; selection[s][0]++; if (pick == recorded[0]) selection[s][1]++;
                    row[s.ToString()] = pick.ToString();
                }
                row["candidates"] = cand.Select(c => new { id = c.Id.ToString(), dist = Math.Round(V2.Dist(c.Position, ownerPos), 3), angle = Math.Round(RetailGeometry.AngleDeg(m.Direction, new Vector2(c.Position.X - ownerPos.X, c.Position.Y - ownerPos.Y)), 1),
                    inner = RetailGeometry.Cone(ownerPos, def.Radius, m.Direction, def.InnerAngleDeg, c.Position, c.SpellCollisionRadius) }).ToList();
                selCases.Add(row);
            }
            // Line melee sweep
            if (def.UseLineCollision && !nonChar)
            {
                var d = V2.Norm(dir);
                Func<string, Func<CharacterView, bool>, bool> variant = (name, inShape) =>
                {
                    var c = w.Chars.Where(x => m.Accepts(x) && inShape(x)).OrderBy(x => V2.Dist(x.Position, ownerPos)).Select(x => x.Id).Take(1).ToList();
                    bool ok = new HashSet<EntityId>(c).SetEquals(recorded);
                    int[] s; if (!line.TryGetValue(name, out s)) line[name] = s = new int[2]; s[0]++; if (ok) s[1]++;
                    return ok;
                };
                foreach (var flat in new[] { true, false })
                    foreach (var len in new[] { def.Range, def.Radius, 3f, 4f })
                        foreach (var th in new[] { def.Width, def.Radius, 0.75f })
                        {
                            var b = new Vector2(ownerPos.X + d.X * len, ownerPos.Y + d.Y * len);
                            variant(string.Format(Inv, "thickLine len={0} thick={1} flatA={2}", len, th, flat), x => RetailGeometry.ThickLine(x.Position, x.SpellCollisionRadius, ownerPos, b, th, flat));
                        }
                variant(string.Format(Inv, "cone R={0} angle={1}", def.Radius, def.AngleDeg), x => RetailGeometry.Cone(ownerPos, def.Radius, d, def.AngleDeg, x.Position, x.SpellCollisionRadius));
                variant(string.Format(Inv, "cone R={0} angle={1}", def.Range, def.AngleDeg), x => RetailGeometry.Cone(ownerPos, def.Range, d, def.AngleDeg, x.Position, x.SpellCollisionRadius));
            }
            // Parry direction sweep
            if (def.Rule != null && def.Rule.UseAimDirection && !nonChar)
            {
                var dirs = new Dictionary<string, Vector2?> { { "AimDirectionOffset", aimOff }, { "AimDirection", op[5] == null ? (Vector2?)null : Vec(op[5]) }, { "towardNearestEnemyInRange", toward } };
                var prow = new Dictionary<string, object> { { "rec", o.Rec }, { "S", o.S }, { "recorded", recorded.Select(x => x.ToString()).ToList() } };
                foreach (var kv in dirs)
                {
                    if (!kv.Value.HasValue) continue;
                    var mm = Melee.Spawn(def, o.Id, o.Owner, o.Team, ownerPos, kv.Value.Value, w);
                    bool ok = new HashSet<EntityId>(mm.TargetsHit).SetEquals(recorded);
                    int[] s; if (!parry.TryGetValue(kv.Key, out s)) parry[kv.Key] = s = new int[2]; s[0]++; if (ok) s[1]++;
                    prow[kv.Key] = mm.TargetsHit.Select(x => x.ToString()).ToList();
                }
                parryCases.Add(prow);
            }
        }
        settle["meleeSingleTargetSelection"] = new Dictionary<string, object> {
            { "score", selection.ToDictionary(k => k.Key.ToString(), k => (object)new { n = k.Value[0], pass = k.Value[1] }) }, { "cases", selCases } };
        settle["meleeLineCollision"] = line.OrderByDescending(k => k.Value[1]).ToDictionary(k => k.Key, k => (object)new { n = k.Value[0], pass = k.Value[1] });
        settle["parryCounterattackDirection"] = new Dictionary<string, object> { { "score", parry.ToDictionary(k => k.Key, k => (object)new { n = k.Value[0], pass = k.Value[1] }) }, { "cases", parryCases } };
    }

    // ---------------------------------------------------------------- throw
    /// <summary>Replay proxy for the round countdown (the live host passes its round phase instead): both teams have living,
    /// hittable characters, each team entirely on its own side of the arena (opposite x signs) and every one of them deep in
    /// its spawn room (|x| >= RoomX, v410 arena 37bc7...: spawn points at |x| = 19.25).</summary>
    const float RoomX = 15f;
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

    /// <summary>Wire aim is 0.01-quantized per component (up to ~0.6 deg); positions 0.01. Target matches when the length is within
    /// 0.03 m and the direction from the start within the quantization bound (position error &lt;= 0.03 + QuantDir * length).</summary>
    const double QuantDir = 0.012;
    static bool TargetOk(Vector2 ps, Vector2 pt, Vector2 ws, Vector2 wt)
    {
        double lp = V2.Dist(ps, pt), lw = V2.Dist(ws, wt);
        return Math.Abs(lp - lw) <= 0.03 && V2.Dist(pt, wt) <= 0.03 + QuantDir * lw + V2.Dist(ps, ws);
    }

    static void RunThrow(RetailCatalog cat, List<Obj> objs, ILookup<string, Obj> bySpawn, Dictionary<string, StrikeMap> maps, Dictionary<string, float> gateX,
        Dictionary<string, string> mapOf, Dictionary<string, object> settle)
    {
        var clampVariants = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        var clampCases = new List<object>();
        var durationOther = new SortedDictionary<string, int>(StringComparer.Ordinal);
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

            // Data-driven spawn (owner pose + aim at S)
            Throw data = null;
            if (op != null && op[5] != null && op[8] != null && !hostTarget)
            {
                bool up = BarriersUp(o, o.S, gx);
                map.SpawnBarriersUp = up;
                data = Throw.Spawn(def, o.Id, o.Owner, o.Team, V2.Make(D(op[1]), D(op[2])), Vec(op[5]), (float)D(op[8]), map, o.Clock[o.S]);
                if (wStart.HasValue) Score(o, "startPosition", V2.Dist(data.StartPosition, wStart.Value) <= PosTol, () => new { pred = P(data.StartPosition), wire = P(wStart.Value) });
                if (wTarget.HasValue)
                {
                    bool ok = TargetOk(data.StartPosition, data.TargetPosition, wStart ?? data.StartPosition, wTarget.Value);
                    Score(o, "targetPosition", ok, () => new { pred = P(data.TargetPosition), raw = P(data.RawTarget), wire = P(wTarget.Value), barriersUp = up,
                        lenErr = Math.Round(V2.Dist(data.StartPosition, data.TargetPosition) - V2.Dist(wStart ?? data.StartPosition, wTarget.Value), 3), err = Math.Round(V2.Dist(data.TargetPosition, wTarget.Value), 3) });
                    // Barrier-phase sweep
                    var sp = data.StartPosition; float len = Math.Min(Math.Max((float)D(op[8]), def.MinRange), def.MaxRange);
                    foreach (var variant in new[] { "noClamp", "barriersAlwaysUp", "barriersAlwaysDown", "barriersByRoundPhase", "barriersByRoundPhase+LowBlockOff" })
                    {
                        Vector2 t = data.RawTarget;
                        if (variant != "noClamp" && def.MaxRange > 0)
                        {
                            map.SpawnBarriersUp = variant == "barriersAlwaysUp" || (variant.StartsWith("barriersByRoundPhase") && up);
                            map.LowBlockCollides = !variant.EndsWith("LowBlockOff");
                            t = map.ValidPositionAlongLine(sp, data.RawTarget, def.CheckRadius, def.MaxRange);
                            map.LowBlockCollides = true;
                        }
                        bool vok = TargetOk(sp, t, wStart ?? sp, wTarget.Value);
                        int[] s; if (!clampVariants.TryGetValue(variant, out s)) clampVariants[variant] = s = new int[2]; s[0]++; if (vok) s[1]++;
                    }
                    if (!TargetOk(sp, data.RawTarget, wStart ?? sp, wTarget.Value) || V2.Dist(data.RawTarget, data.TargetPosition) > PosTol)
                        clampCases.Add(new { type = o.Name, rec = o.Rec, S = o.S, wire = P(wTarget.Value), raw = P(data.RawTarget), pred = P(data.TargetPosition), barriersUp = up });
                }
                float predDur = def.DurationFor(V2.Dist(data.StartPosition, data.TargetPosition));
                Score(o, "duration", Math.Abs(predDur - wDur) < 0.006, () => new { pred = predDur, wire = wDur });
                if (def.Rule != null && def.Rule.LineFollowUp && o.Spawn.ContainsKey("Position01"))
                    Score(o, "position01/02", V2.Dist(data.Position01, Vec(o.Spawn["Position01"])) <= 0.03 + QuantDir * def.SideRange + 0.02 && V2.Dist(data.Position02, Vec(o.Spawn["Position02"])) <= 0.03 + QuantDir * def.SideRange + 0.02,
                        () => new { p1 = P(data.Position01), p2 = P(data.Position02), w1 = o.Spawn["Position01"], w2 = o.Spawn["Position02"] });
            }
            else Count("throw", hostTarget ? "targetFromHost" : "noOwnerPose");
            if (!wTarget.HasValue) { Count("throw", "noWireTarget"); continue; }

            // Replay (wire seed) for landing tick, follow-up and effects
            var aim = data != null ? data.AimDirection : (op != null && op[5] != null ? Vec(op[5]) : new Vector2(1, 0));
            var start = wStart ?? (op != null ? V2.Make(D(op[1]), D(op[2])) : wTarget.Value);
            var th = Throw.FromSynced(def, o.Id, o.Owner, o.Team, start, wTarget.Value, wDur, aim, o.Clock[o.S]);
            if (def.Rule != null && def.Rule.LineFollowUp && data != null) th = Throw.FromSynced(def, o.Id, o.Owner, o.Team, start, wTarget.Value, wDur, data.AimDirection, o.Clock[o.S]);
            ThrowLanding land = null; int landTick = -1;
            for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 400; k++)
            {
                land = th.Tick(World(o, k));
                if (land != null) { landTick = k; break; }
            }
            if (o.Removal.HasValue) Score(o, "landingTick", landTick == o.Removal.Value, () => new { pred = landTick, actual = o.Removal });
            if (land == null || !o.Removal.HasValue) continue;
            // Effects (Damage -> enemies down; Healing -> self/allies up)
            bool heal = (def.Affects & Relation.Enemies) == 0;
            Effects(o, "throwLanding/" + o.Name, landTick, new HashSet<EntityId>(land.Affected.Select(a => a.Target)), def.Affects, heal);
            // Follow-up
            if (def.FollowUp != null)
            {
                var kids = bySpawn[o.Rec + "/" + o.Removal.Value].Where(c => c.Owner == o.Owner && c.TypeId == def.FollowUp.Id).ToList();
                bool inData = AreaDef.IsArea(def.FollowUp) || ThrowDef.IsThrow(def.FollowUp) || MeleeDef.IsMelee(def.FollowUp) || PBAoEDef.IsPBAoE(def.FollowUp);
                if (!inData) { Count("throw", "followUpOutsideFamily/" + def.FollowUp.Name); continue; }
                if (def.Rule != null && def.Rule.LineFollowUp)
                {
                    // Probe: does a blocked end point explain the missing line? (ignore = NonBlockingCollision 424, +SpawnBlock 64, +LowBlock 1)
                    var p1 = th.Position01; var p2 = th.Position02; bool spawned = kids.Count > 0;
                    foreach (var ign in new[] { 424, 488, 489 })
                        foreach (var rr in new[] { 0.01f, 0.4f })
                        {
                            bool blocked = map.InCollision(p1, rr, ign) || map.InCollision(p2, rr, ign);
                            Count("fireWallLineProbe", string.Format(Inv, "ignore{0}/r{1}/{2}/{3}", ign, rr, blocked ? "endBlocked" : "endsFree", spawned ? "lineSpawned" : "noLine"));
                        }
                    Count("fireWallLineProbe", string.Format(Inv, "minEndX<-24:{0}/{1}", Math.Min(p1.X, p2.X) < -24, spawned ? "lineSpawned" : "noLine"));
                }
                bool ok = kids.Any(c =>
                {
                    var pos = c.Spawn.ContainsKey("Position") ? Vec(c.Spawn["Position"]) : (Vector2?)null;
                    var st = c.Spawn.ContainsKey("StartPosition") ? Vec(c.Spawn["StartPosition"]) : (Vector2?)null;
                    return pos.HasValue && V2.Dist(pos.Value, land.FollowUpPosition) <= FollowTol && (!st.HasValue || V2.Dist(st.Value, land.FollowUpStart) <= FollowTol);
                });
                Score(o, "followUp:" + def.FollowUp.Name, ok, () => new { pred = P(land.FollowUpPosition), kids = kids.Select(c => c.Spawn.ContainsKey("Position") ? c.Spawn["Position"] : null).ToList() });
            }
        }
        settle["throwTargetClamp"] = new Dictionary<string, object> { { "variants", clampVariants.ToDictionary(k => k.Key, k => (object)new { n = k.Value[0], pass = k.Value[1] }) }, { "cases", clampCases } };
    }

    // ---------------------------------------------------------------- area
    static void RunArea(RetailCatalog cat, List<Obj> objs, ILookup<string, Obj> bySpawn)
    {
        foreach (var o in objs.Where(x => x.Template == "AreaObject"))
        {
            var def = AreaDef.For(cat.Get(o.TypeId));
            if (!o.Spawn.ContainsKey("Position")) { Count("area", "noPosition"); continue; }
            var pos = Vec(o.Spawn["Position"]);
            Vector2? st = o.Spawn.ContainsKey("StartPosition") ? Vec(o.Spawn["StartPosition"]) : (Vector2?)null;
            Vector2? dir = o.Spawn.ContainsKey("Direction") ? Vec(o.Spawn["Direction"]) : (Vector2?)null;
            float? rad = o.Spawn.ContainsKey("Radius") ? (float)D(o.Spawn["Radius"]) : (float?)null;
            // A2: areas cast directly (no parent throw on this tick) start at the owner's spawn-tick pose.
            bool fromThrow = bySpawn[o.Rec + "/" + o.S].Any(p => p.Template == "Throw") || objs.Any(p => p.Template == "Throw" && p.Rec == o.Rec && p.Removal == o.S && p.Owner == o.Owner);
            var op = o.Pose(o.Owner, o.S);
            if (def.Rule != null && !def.Rule.Modeled) { Count("area", "unmodeled/" + o.Name); }
            else if (!fromThrow && op != null) Score(o, "spawnAtOwner", V2.Dist(V2.Make(D(op[1]), D(op[2])), pos) <= PosTol, () => new { owner = new[] { D(op[1]), D(op[2]) }, wire = P(pos) });
            var a = new AreaObject(def, o.Id, o.Owner, o.Team, pos, st, dir, rad, o.Clock[o.S]);
            int removed = -1; var pulses = new List<int>(); var dmgOn = new HashSet<int>(); var dmgAll = new List<int>();
            for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 600; k++)
            {
                int next = o.Clock.ContainsKey(k + 1) ? o.Clock[k + 1] : o.Clock[k] + StrikeClock.DefaultTickMillis;
                var w = World(o, k);
                var r = a.Tick(w, next);
                if (r == null) break;
                if (r.Pulse > 0) pulses.Add(k);
                // inside-enemy damage events (health/shield drop on k) for the pulse schedule check
                if (def.HasTicks)
                    foreach (var c in w.Chars)
                    {
                        if (c.Team == o.Team || c.IsDead || !a.Inside(c.Position, c.SpellCollisionRadius)) continue;
                        var p0 = o.Pose(c.Id, k - 1); var p1 = o.Pose(c.Id, k);
                        if (p0 == null || p1 == null) continue;
                        if (D0(p1[3]) - D0(p0[3]) < -0.05 || D0(p1[7]) - D0(p0[7]) < -0.05) dmgAll.Add(k);
                    }
                if (r.Removed) { removed = k; break; }
            }
            if (o.Removal.HasValue) Score(o, "removalTick", removed == o.Removal.Value, () => new { pred = removed, actual = o.Removal, pulses = pulses.Select(x => x - o.S).ToList() });
            if (def.HasTicks)
            {
                var payload = o.R["removal"] as Dictionary<string, object>;
                Score(o, "removalPayload", payload != null && payload.ContainsKey(AreaDef.TicksRemovalKey.ToString(Inv)));
                var ps = new HashSet<int>(pulses);
                foreach (var k in dmgAll) Count("areaPulse/" + o.Name, ps.Contains(k) ? "insideEnemyDamage/onPulseTick" : (ps.Contains(k - 1) || ps.Contains(k + 1)) ? "insideEnemyDamage/oneTickOff" : "insideEnemyDamage/elsewhere");
                Count("areaPulse/" + o.Name, "pulses", pulses.Count);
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
                if (wpos.HasValue) Score(o, "position", V2.Dist(pos, wpos.Value) <= PosTol, () => new { pred = P(pos), wire = P(wpos.Value) });
                if (wdir.HasValue && op[5] != null) Score(o, "direction(<=2deg)", RetailGeometry.AngleDeg(Vec(op[5]), wdir.Value) <= 2, () => new { aim = op[5], wire = P(wdir.Value) });
            }
            var seed = wpos ?? (op != null ? V2.Make(D(op[1]), D(op[2])) : new Vector2(0, 0));
            var p = new PBAoE(def, o.Id, o.Owner, o.Team, seed, wdir ?? new Vector2(1, 0), o.Clock[o.S]);
            int removed = -1, impact = -1; List<StrikeHit> hits = null;
            for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 200; k++)
            {
                var r = p.Tick(World(o, k));
                if (r.Impact) { impact = k; hits = r.Affected; }
                if (r.Removed) { removed = k; break; }
            }
            if (o.Removal.HasValue) Score(o, "removalTick", removed == o.Removal.Value, () => new { pred = removed, actual = o.Removal });
            if (impact > 0)
            {
                var inside = new HashSet<EntityId>(hits.Select(h => h.Target));
                Effects(o, "pbaoeImpact/" + o.Name + "/predictedTick", impact, inside, Relation.Enemies, false);
                Effects(o, "pbaoeImpact/" + o.Name + "/spawnTick", o.S, inside, Relation.Enemies, false);
            }
        }
    }

    // ---------------------------------------------------------------- beam
    static void RunBeam(RetailCatalog cat, List<Obj> objs, Dictionary<string, object> settle)
    {
        var dirErr = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
        foreach (var o in objs.Where(x => x.Template == "Beam"))
        {
            var t = cat.Get(o.TypeId);
            float? dur = o.Spawn.ContainsKey("Duration") ? (float)D(o.Spawn["Duration"]) : (float?)null;
            Vector2 d0 = o.Spawn.ContainsKey("Direction") ? Vec(o.Spawn["Direction"]) : new Vector2(1, 0);
            var wireDir = new SortedDictionary<int, Vector2>();
            foreach (Dictionary<string, object> u in (object[])o.R["updates"])
            { var f = (Dictionary<string, object>)u["fields"]; if (f.ContainsKey("Direction")) wireDir[I(u["tick"])] = Vec(f["Direction"]); }
            foreach (var poseOff in new[] { -1, 0 })
            foreach (var scale in new[] { 1.0, Math.PI, 2 * Math.PI, 1e9 })
            {
                BeamTiming.StepScale = scale;
                var b = new BeamTiming(t, dur, d0, o.Clock[o.S]);
                int end = -1;
                var errs = new List<double>();
                for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 300; k++)
                {
                    var op = o.Pose(o.Owner, k + poseOff) ?? o.Pose(o.Owner, k);
                    var aim = op != null && op[5] != null ? Vec(op[5]) : b.Direction;
                    bool e = b.Tick(o.Clock[k], aim);
                    Vector2 wd; if (wireDir.TryGetValue(k, out wd) && (!o.Removal.HasValue || k < o.Removal.Value)) errs.Add(RetailGeometry.AngleDeg(b.Direction, wd));
                    if (e && end < 0) { end = k; if (scale != Math.PI) break; }
                    if (o.Removal.HasValue && k >= o.Removal.Value) break;
                }
                string key = (poseOff == 0 ? "aim(k) " : "aim(k-1) ") + (scale >= 1e9 ? "snapToAim" : string.Format(Inv, "maxStep=ChannelRotationSpeed*{0:0.###}rad/s", scale));
                List<double> l; if (!dirErr.TryGetValue(key, out l)) dirErr[key] = l = new List<double>(); l.AddRange(errs);
                if (scale == Math.PI && poseOff == -1 && o.Removal.HasValue)
                {
                    BeamTiming.StepScale = Math.PI;
                    var bb = new BeamTiming(t, dur, d0, o.Clock[o.S]); int natural = -1;
                    for (int k = o.S + 1; o.Clock.ContainsKey(k) && k < o.S + 300; k++) if (bb.Tick(o.Clock[k], d0)) { natural = k; break; }
                    if (o.Removal.Value >= natural) Score(o, "naturalEndTick", o.Removal.Value == natural, () => new { pred = natural, actual = o.Removal });
                    else Count("beam", "interruptedBeforeDuration");
                }
            }
        }
        BeamTiming.StepScale = Math.PI;
        settle["beamDirection"] = dirErr.ToDictionary(k => k.Key, k => (object)new { n = k.Value.Count, medianDeg = Pct(k.Value, 0.5), p90Deg = Pct(k.Value, 0.9) });
    }

    // ---------------------------------------------------------------- utils
    static object Pct(List<double> v, double p) { if (v.Count == 0) return null; var s = v.OrderBy(x => x).ToList(); return Math.Round(s[Math.Min(s.Count - 1, (int)(p * (s.Count - 1) + 0.5))], 3); }
    static double[] P(Vector2 v) { return new[] { Math.Round(v.X, 3), Math.Round(v.Y, 3) }; }
    static int I(object o) { return Convert.ToInt32(o, Inv); }
    static double D(object o) { return Convert.ToDouble(o, Inv); }
    static double D0(object o) { return o == null ? 0 : Convert.ToDouble(o, Inv); }
    static EntityId Id(object o) { var a = (object[])o; return new EntityId(I(a[0]), I(a[1])); }
    static Vector2 Vec(object o) { var a = (object[])o; return V2.Make(D(a[0]), D(a[1])); }

    static string Pretty(string json)
    {
        var sb = new StringBuilder(); int ind = 0; bool q = false;
        for (int i = 0; i < json.Length; i++)
        {
            char c = json[i];
            if (c == '"' && (i == 0 || json[i - 1] != '\\')) q = !q;
            if (q) { sb.Append(c); continue; }
            switch (c)
            {
                case '{': case '[': sb.Append(c); ind++; if (ind <= 4) sb.Append('\n').Append(' ', ind); break;
                case '}': case ']': ind--; if (ind < 4) sb.Append('\n').Append(' ', ind + 1); sb.Append(c); break;
                case ',': sb.Append(c); if (ind <= 4) sb.Append('\n').Append(' ', ind); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}
