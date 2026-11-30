// ProjectileGate.exe [gameRoot] [tracks.jsonl|-] [clock.json|-] [out.json|-] [--analytic] [--samples N] [--mapmask M]  ("-" = default path)
// Replays every v410 projectile-family flight through DataHost.Components.Projectile and compares removal tick,
// removal kind, hit target and wall point against the original server. Modes:
//   replay   : seeded from the recorded spawn table (StartPosition, Direction, Range) -> component fidelity
//   data     : StartPosition = owner pose + SpawnOffset, Range from constants, recorded Direction as the aim
//   dataAim  : as data, but the owner's synced AimDirection as the aim (end-to-end, cast-aim source included)
// All modes step with the recorded world clock and the recorded character poses (pose of tick k-1 at tick k).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Components;
using MathCore;

static class ProjectileGate
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>Diagnostics: AND-mask applied to the projectile CollisionFlags before the map sweep.</summary>
    static int MapMask = 0x1FF;
    static bool KeepSpawnBlock;
    /// <summary>Wall point tolerance (m). Direction is quantized to 0.01 on the wire, which moves a wall point up to ~0.1 m
    /// over a 10 m flight; wallPointError reports the distribution and the share within 0.05.</summary>
    const double WallTolerance = 0.15;

    static int Main(string[] args)
    {
        string gr = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(gr, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new System.Reflection.AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null; };
        return Main2(args);
    }

    static int Main2(string[] args)
    {
        var valued = new HashSet<string> { "--samples", "--mapmask", "--wall-occlusion", "--wall-slack" };
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && valued.Contains(args[i - 1]))).ToList();
        string root = pos.Count > 0 ? pos[0] : @"D:\Steam\steamapps\common\Battlerite";
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        string outputs = Path.Combine(repo, "outputs");
        string tracks = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(outputs, "Data host - v410 projectile tracks.jsonl");
        string clockPath = pos.Count > 2 && pos[2] != "-" ? pos[2] : Path.Combine(outputs, "Data host - v410 world clock.json");
        string outPath = pos.Count > 3 && pos[3] != "-" ? pos[3] : Path.Combine(outputs, "Data host - projectile gate.json");
        int samples = 40;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--samples") samples = int.Parse(args[i + 1]);
        Projectile.AnalyticSweep = args.Contains("--analytic");
        KeepSpawnBlock = args.Contains("--spawnblock");
        if (args.Contains("--wall-along-segment")) Projectile.MapPassAfterUpdate = false;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--wall-occlusion") Projectile.WallOccludesContacts = int.Parse(args[i + 1]);
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--wall-slack") Projectile.WallContactSlack = float.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--mapmask") MapMask = int.Parse(args[i + 1]);
        RetailRuntime.Install(root);
        return Run(root, repo, tracks, clockPath, outPath, samples);
    }

    static int Run(string root, string repo, string tracksPath, string clockPath, string outPath, int samples)
    {
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat);

        var clocks = new Dictionary<string, Dictionary<int, int>>();
        foreach (var kv in (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(clockPath)))
            clocks[kv.Key] = ((Dictionary<string, object>)kv.Value).ToDictionary(x => int.Parse(x.Key, Inv), x => Convert.ToInt32(x.Value, Inv));

        // Map per recording from the replay header index (fallback: the v410 arena used by all five recordings).
        var maps = new Dictionary<string, MapGeometry>();
        var mapOf = new Dictionary<string, string>();
        string headers = Path.Combine(repo, @"work\arena-native\bootstrap\roster-parity-headers.ndjson");
        if (File.Exists(headers))
            foreach (var line in File.ReadLines(headers))
            {
                var h = (Dictionary<string, object>)js.DeserializeObject(line);
                object f, m;
                if (h.TryGetValue("file", out f) && h.TryGetValue("map", out m) && m != null) mapOf[Path.GetFileName((string)f)] = (string)m;
            }

        var flights = File.ReadLines(tracksPath).Select(l => (Dictionary<string, object>)js.DeserializeObject(l)).ToList();

        // Spawn gates: SpawnBlock polygons that a live character stands inside during a flight are open during rounds
        // (solid SpawnBlock walls, e.g. spawn-room backs, stay on). Retail toggles by flag; see MapGeometry.DisableGeometry.
        var mapReport = new Dictionary<string, object>();
        foreach (var g in flights.GroupBy(r => { string mg; return mapOf.TryGetValue((string)r["recording"], out mg) ? mg : "37bc7bd5353c26b4e93cb844b3c67c12"; }))
        {
            var map = new MapGeometry(root, g.Key); maps[g.Key] = map;
            var pts = new List<Vector2>();
            foreach (var r in g)
                foreach (Dictionary<string, object> ch in (object[])r["characterTrack"])
                    foreach (object[] ps in (object[])ch["poses"])
                        if (ps[1] != null && !(ps.Length > 4 && ps[4] != null && ((object[])ps[4]).Cast<string>().Any(x => x == "IsDead" || x == "IsUnHitable")))
                            pts.Add(V2.Make(D(ps[1]), D(ps[2])));
            var gates = KeepSpawnBlock ? new HashSet<int>() : map.PolygonsContaining(pts, MapGeometry.SpawnBlock);
            foreach (int id in gates) map.DisableGeometry(id);
            mapReport[g.Key] = new Dictionary<string, object> { { "livePoses", pts.Count }, { "disabledSpawnGates", gates.OrderBy(x => x).Cast<object>().ToList() } };
        }
        var report = new Dictionary<string, object>();
        report["scope"] = "Data-driven Projectile component vs v410 original removals (dataserver/specs/projectile.md). " +
            "Character-hit/range/wall/pierce/AOE flights are scored exactly; removals the tracks cannot simulate " +
            "(non-character targets, blocked, guide contact, other) are scored for consistency (no earlier predicted end).";
        report["inputs"] = new Dictionary<string, object> { { "tracks", tracksPath }, { "clock", clockPath }, { "flights", flights.Count }, { "analyticSweep", Projectile.AnalyticSweep }, { "mapPassAfterUpdate", Projectile.MapPassAfterUpdate }, { "wallOccludesContacts", Projectile.WallOccludesContacts } };
        var modes = new Dictionary<string, object>();
        foreach (var mode in new[] { "replay", "data", "dataAim" })
        {
            Projectile.SweepDisagreements = Projectile.SweepTests = 0;
            modes[mode] = RunMode(mode, cat, flights, clocks, maps, mapOf, root, samples);
            Console.WriteLine();
        }
        report["modes"] = modes;
        report["findings"] = new Dictionary<string, object>
        {
            { "fixedByComponentRules", new List<object> {
                "Motion = retail #f.#4b::UpdatePosition: Lerp(Start, Start+Dir*Range, PositionCurve(u)) + Right(Dir)*SidePositionCurve(u), u=min((Age-ReflectTime)/(Range/Speed),1); curves sampled with retail #vNb.#W7b. SidePositionCurve lifts TrickShot/StackedDeck from 110/176 and 114/151 straight-rule hits to ~170/176 and ~148/151.",
                "PriorityCollision component (data): allies are candidates at PriorityCollisionRadius (SoulBolt, SoulBoltPixie, TrickShot family) - generic, no per-object code.",
                "Map: retail SpatialMapCollision.MovingCircleInCollision on the arena .clg with the projectile's CollisionFlags (71 = LowBlock|HighBlock|InvisWalls|SpawnBlock) and MapCollisionRadius. Spawn gates (SpawnBlock polygons that live characters stand inside, geo 6/7 on 37bc7...) are open during rounds; solid SpawnBlock walls (geo 5/8, spawn-room backs, hit 19 times) stay on.",
                "Tick order: character contacts and range end resolve before the map pass (a wall only ends a flight on a tick with no character contact and no range end): +12 range ends, +1 hit vs ordering by distance along the segment.",
                "BouncingProjectile: hold BounceDelay with Age 0 (IsDelayingBounce), then fly; the bounce never re-hits FiredFrom (MalevolentSpiritSecond 4/14 -> 14/14 hits).",
                "Redirects: flight age = Age - ReflectTime with ReflectTime snapped to a tick age (wire rounds it to 0.01 s): GrandConjuration redirected pierce 2/6 -> 6/6.",
                "IceLance non-piercing and GrandConjuration bespoke pierce via the exception registry." } },
            { "wireRoundingNoise", new List<object> {
                "Wall points: 0.01-quantized StartPosition/Direction move the wall point up to ~0.1 m; tolerance 0.15 m (wallPointError reports the share within 0.05).",
                "+-1..3 tick hit/range residuals at contact boundaries in the generic set (11 hits, ~10 range ends) - the same set the Python prototype leaves; quantization explains the size, not yet proven." } },
            { "knownExceptionsOrUnmodeled", new List<object> {
                "GrandConjuration synced Range 11.5 comes from battlerite ArcaneShenanigans (982286593, equipped in all 28 casts): data-only mode uses 10 and misses those range ends/pierces (needs the modifier system).",
                "DivineShieldProjectile: 5 range ends where the component pierces a character but the server sent no pierce payload (DefaultCategoryFilter 5 vs 21 - undecoded filter).",
                "PolarBarrierProjectileAlt 'other' removals (Living projectile) and the guideContact/blocked/non-character classes are scored for consistency only.",
                "Alcove back wall (geo 5/8) predicted 2-5 ticks early for 6-7 flights that reached range end in the replay; cause unknown.",
                "GrandConjuration wall removals after a reflection (2): the bounce limit/second-wall rule is not modeled.",
                "HealingPotion removal is 0-2 ticks after LifeTime (36 exact, 71 within 2).",
                "dataAim mode: the owner's synced AimDirection is smoothed and 0.01-quantized; using it as the cast direction drops hits ~16 points, so the cast system must supply the server's aim at release." } },
        };
        report["maps"] = mapReport;
        var rules = new List<object>();
        foreach (var kv in ProjectileRules.All)
            rules.Add(new Dictionary<string, object> { { "typeId", kv.Key }, { "name", kv.Value.Name }, { "modeled", kv.Value.Modeled }, { "piercingOverride", kv.Value.Piercing }, { "note", kv.Value.Note } });
        report["exceptionRegistry"] = rules;
        // Curves: every projectile-family PositionCurve/SidePositionCurve through the retail sampler, cross-checked against
        // the Data stream's Hermite re-implementation.
        var curves = new List<object>();
        foreach (var t in cat.Types.Where(ProjectileDef.IsProjectileFamily))
            foreach (var cn in new[] { "PositionCurve", "SidePositionCurve" })
            {
                var cs = CurveSampler.For(t, cn); var rc = t.Curve(cn);
                if (cs == null || rc == null) continue;
                double maxd = 0; for (int i = 0; i <= 20; i++) maxd = Math.Max(maxd, Math.Abs(cs.Sample(i / 20f) - rc.Evaluate(i / 20.0)));
                if (cs.Guid == "9b7e69d7c4174ab3af4bbe9079daad18" && maxd < 1e-5 && cs.UsesRetail) continue; // template linear curve, listed once below
                curves.Add(new Dictionary<string, object> { { "type", t.Name }, { "curve", cn }, { "guid", cs.Guid }, { "retailSampler", cs.UsesRetail }, { "maxAbsDiffVsDataEvaluate", Math.Round(maxd, 7) }, { "u0.5", Math.Round(cs.Sample(0.5f), 5) } });
            }
        var lin = CurveSampler.For(cat.Get(ProjectileDef.ProjectileId), "PositionCurve");
        report["curves"] = new Dictionary<string, object> { { "templateLinear", new Dictionary<string, object> { { "guid", lin.Guid }, { "retailSampler", lin.UsesRetail }, { "u0.5", lin.Sample(0.5f) } } }, { "nonTemplate", curves } };
        File.WriteAllText(outPath, Json(report, 0) + "\n", new UTF8Encoding(false));
        Console.WriteLine("wrote " + outPath);
        return 0;
    }

    sealed class GateWorld : IWorldQuery
    {
        public int Now; public List<CharacterView> Chars = new List<CharacterView>(); public MapGeometry Map;
        public int NowMillis { get { return Now; } }
        public IReadOnlyList<CharacterView> Characters { get { return Chars; } }
        public bool SweepMap(Vector2 a, Vector2 b, float r, int flags, out MapHit hit)
        {
            if (Map == null) { hit = default(MapHit); return false; }
            return Map.Sweep(a, b, r, flags & MapMask, out hit);
        }
    }

    sealed class Track { public EntityId Id; public int Type, Team; public float Radius; public Dictionary<int, object[]> Poses = new Dictionary<int, object[]>(); }

    sealed class Tally
    {
        public readonly SortedDictionary<string, int[]> Classes = new SortedDictionary<string, int[]>(StringComparer.Ordinal); // [n, pass]
        public void Add(string cls, bool pass) { int[] c; if (!Classes.TryGetValue(cls, out c)) Classes[cls] = c = new int[2]; c[0]++; if (pass) c[1]++; }
        public object ToJson()
        {
            var d = new Dictionary<string, object>();
            int n = 0, p = 0;
            foreach (var kv in Classes) { d[kv.Key] = new Dictionary<string, object> { { "n", kv.Value[0] }, { "pass", kv.Value[1] }, { "rate", Rate(kv.Value[1], kv.Value[0]) } }; n += kv.Value[0]; p += kv.Value[1]; }
            d["ALL"] = new Dictionary<string, object> { { "n", n }, { "pass", p }, { "rate", Rate(p, n) } };
            return d;
        }
    }
    static object Rate(int p, int n) { return n == 0 ? (object)null : Math.Round(100.0 * p / n, 2); }

    static Dictionary<string, object> RunMode(string mode, RetailCatalog cat, List<Dictionary<string, object>> flights, Dictionary<string, Dictionary<int, int>> clocks,
        Dictionary<string, MapGeometry> maps, Dictionary<string, string> mapOf, string root, int samples)
    {
        var total = new Tally(); var generic = new Tally(); var exact = new Tally();
        var byType = new SortedDictionary<string, Tally>(StringComparer.Ordinal);
        var byTemplate = new SortedDictionary<string, Tally>(StringComparer.Ordinal);
        var byAttr = new SortedDictionary<string, Tally>(StringComparer.Ordinal);
        var mismatchClasses = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var mismatches = new List<object>();
        var seedFallback = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var wallErr = new List<double>(); var tickDelta = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var radiusCache = new Dictionary<int, float>();
        var world = new GateWorld();
        int idx = 0;
        foreach (var r in flights)
        {
            idx++;
            string rec = (string)r["recording"];
            int typeId = I(r["objectTypeId"]);
            RetailType type; if (!cat.TryGet(typeId, out type)) continue;
            var def = ProjectileDef.For(type);
            string name = (string)r["objectName"], template = (string)r["template"];
            var clk = clocks[rec];
            string mapGuid; if (!mapOf.TryGetValue(rec, out mapGuid)) mapGuid = "37bc7bd5353c26b4e93cb844b3c67c12";
            MapGeometry map; if (!maps.TryGetValue(mapGuid, out map)) throw new InvalidOperationException("map not prepared " + mapGuid);
            world.Map = map;

            int spawnTick = I(r["spawnTick"]);
            int? removalTick = r["removalTick"] == null ? (int?)null : I(r["removalTick"]);
            var spawn = (Dictionary<string, object>)r["spawnState"];
            var removal = r["removal"] as Dictionary<string, object>;
            string actualCls = (string)r["removalClass"];
            var updates = ((object[])r["updates"]).Cast<Dictionary<string, object>>().ToList();
            var owner = r["owner"] == null ? default(EntityId) : Id(r["owner"]);
            int team = spawn.ContainsKey("Team") ? I(spawn["Team"]) : 0;

            // Character tracks
            var tracks = new List<Track>();
            foreach (Dictionary<string, object> ch in (object[])r["characterTrack"])
            {
                var t = new Track { Id = Id(ch["entity"]), Type = I(ch["type"]), Team = ch["Team"] == null ? -1 : I(ch["Team"]) };
                float rad;
                if (!radiusCache.TryGetValue(t.Type, out rad))
                {
                    RetailType ct; RetailState st;
                    rad = cat.TryGet(t.Type, out ct) && ct.TryState("SpellCollisionRadius", out st) ? (float)st.DefaultFloat : 0.5f;
                    radiusCache[t.Type] = rad;
                }
                t.Radius = rad;
                foreach (object[] ps in (object[])ch["poses"]) t.Poses[I(ps[0])] = ps;
                tracks.Add(t);
            }

            // Redirects: updates that change StartPosition/Direction or carry ReflectTime, excluding the bounce release.
            var redirects = new SortedDictionary<int, Dictionary<string, object>>();
            Dictionary<string, object> bounceRelease = null; int bounceReleaseTick = -1;
            bool heldBounce = spawn.ContainsKey("IsDelayingBounce") && B(spawn["IsDelayingBounce"]);
            var curStart = spawn.ContainsKey("StartPosition") ? Vec(spawn["StartPosition"]) : (Vector2?)null;
            var curDir = spawn.ContainsKey("Direction") ? Vec(spawn["Direction"]) : (Vector2?)null;
            foreach (var u in updates)
            {
                var f = (Dictionary<string, object>)u["fields"]; int tick = I(u["tick"]);
                if (heldBounce && bounceRelease == null && f.ContainsKey("IsDelayingBounce") && !B(f["IsDelayingBounce"])) { bounceRelease = f; bounceReleaseTick = tick; curStart = f.ContainsKey("StartPosition") ? Vec(f["StartPosition"]) : curStart; curDir = f.ContainsKey("Direction") ? Vec(f["Direction"]) : curDir; continue; }
                bool changed = f.ContainsKey("ReflectTime")
                    || (f.ContainsKey("StartPosition") && curStart.HasValue && !Same(Vec(f["StartPosition"]), curStart.Value))
                    || (f.ContainsKey("Direction") && curDir.HasValue && !Same(Vec(f["Direction"]), curDir.Value));
                if (changed && (!heldBounce || bounceRelease != null)) redirects[tick] = f;
                if (f.ContainsKey("StartPosition")) curStart = Vec(f["StartPosition"]);
                if (f.ContainsKey("Direction")) curDir = Vec(f["Direction"]);
            }
            bool redirected = redirects.Count > 0;

            // Seed
            var id = Id(r["entity"]);
            int spawnMs = clk[spawnTick];
            Projectile p = null; string seed = "replay";
            var ownerAt = r["ownerAtSpawn"] as Dictionary<string, object>;
            bool ownerPose = ownerAt != null && ownerAt["x"] != null;
            if (def.Template == ProjectileTemplate.AOE)
            {
                var start = Vec(spawn["StartPosition"]);
                if (mode != "replay" && ownerPose) { start = V2.Make(D(ownerAt["x"]), D(ownerAt["y"])); seed = "ownerPose"; }
                p = Projectile.SpawnAOE(def, id, owner, team, start, Vec(spawn["TargetPosition"]), spawnMs);
            }
            else if (def.Template == ProjectileTemplate.Curve || def.Template == ProjectileTemplate.Curve2)
            {
                p = Projectile.FromSynced(def, id, owner, team, spawn.ContainsKey("StartPosition") ? Vec(spawn["StartPosition"]) : new Vector2(0, 0),
                    spawn.ContainsKey("Direction") ? Vec(spawn["Direction"]) : new Vector2(1, 0), 0, spawnMs);
                if (spawn.ContainsKey("LifeTime")) p.State["LifeTime"] = (float)D(spawn["LifeTime"]);
            }
            else if (heldBounce)
            {
                float range = spawn.ContainsKey("Range") ? (float)D(spawn["Range"]) : def.SyncedRange;
                p = Projectile.FromSynced(def, id, owner, team, curStart ?? new Vector2(0, 0), curDir ?? new Vector2(1, 0), range, spawnMs);
                p.BeginBounceHold(curStart, curDir);
                if (spawn.ContainsKey("FiredFrom")) p.State["FiredFrom"] = Id(spawn["FiredFrom"]);
                seed = "bounceRelease";
            }
            else
            {
                if (!spawn.ContainsKey("StartPosition") || !spawn.ContainsKey("Direction")) { seedFallback["noSpawnTable:" + name] = seedFallback.ContainsKey("noSpawnTable:" + name) ? seedFallback["noSpawnTable:" + name] + 1 : 1; continue; }
                var recDir = Vec(spawn["Direction"]);
                bool ownerSpawned = !(name.Contains("Duplicate") || name.StartsWith("StackedDeck") || name == "TrickShotSingleProjectile" || name == "SoulBoltPixie" || name == "CannonShot");
                if (mode != "replay" && ownerPose && ownerSpawned)
                {
                    var aim = recDir;
                    if (mode == "dataAim" && ownerAt["AimDirection"] != null) aim = Vec(ownerAt["AimDirection"]);
                    p = Projectile.Spawn(def, id, owner, team, V2.Make(D(ownerAt["x"]), D(ownerAt["y"])), aim, spawnMs);
                    seed = "data";
                }
                else
                {
                    if (mode != "replay") { string k = (ownerSpawned ? "noOwnerPose:" : "nonOwnerOrigin:") + name; int c; seedFallback.TryGetValue(k, out c); seedFallback[k] = c + 1; }
                    p = Projectile.FromSynced(def, id, owner, team, Vec(spawn["StartPosition"]), recDir, (float)D(spawn["Range"]), spawnMs);
                }
            }

            // Step
            int? predTick = null; ProjectileRemoval pred = null;
            for (int k = spawnTick; k <= spawnTick + 900; k++)
            {
                int ms; if (!clk.TryGetValue(k, out ms)) break;
                world.Now = ms;
                world.Chars.Clear();
                foreach (var t in tracks)
                {
                    object[] pose;
                    if (!t.Poses.TryGetValue(k - 1, out pose) || pose[1] == null) continue;
                    var flags = pose.Length > 4 && pose[4] != null ? ((object[])pose[4]).Cast<string>().ToList() : new List<string>();
                    world.Chars.Add(new CharacterView { Id = t.Id, TypeId = t.Type, Team = t.Team, Position = V2.Make(D(pose[1]), D(pose[2])), SpellCollisionRadius = t.Radius,
                        IsDead = flags.Contains("IsDead"), IsUnHitable = flags.Contains("IsUnHitable"), IsImmaterial = flags.Contains("IsImmaterial") });
                }
                Dictionary<string, object> rd;
                if (redirects.TryGetValue(k, out rd))
                {
                    float? rt = rd.ContainsKey("ReflectTime") ? (float?)D(rd["ReflectTime"]) : null;
                    // ReflectTime is the (world-clock, tick-quantized) Age at the redirect; the wire rounds it to 0.01 s,
                    // so snap it back to the nearest recorded tick age of this flight.
                    if (rt.HasValue)
                    {
                        float best = rt.Value, bestErr = float.MaxValue;
                        for (int j = spawnTick; j <= k; j++) { int mj; if (!clk.TryGetValue(j, out mj)) continue; float aj = (mj - p.EpochMillis) / 1000f; if (Math.Abs(aj - rt.Value) < bestErr) { bestErr = Math.Abs(aj - rt.Value); best = aj; } }
                        rt = best;
                    }
                    p.Redirect(rd.ContainsKey("StartPosition") ? Vec(rd["StartPosition"]) : p.Position, rd.ContainsKey("Direction") ? Vec(rd["Direction"]) : p.Direction, rt,
                        rd.ContainsKey("Owner") ? Id(rd["Owner"]) : (EntityId?)null, rd.ContainsKey("Team") ? I(rd["Team"]) : (int?)null);
                }
                var rm = p.Tick(world);
                if (rm != null) { predTick = k; pred = rm; break; }
            }

            // Score
            EntityId? target = removal != null && removal.ContainsKey("Target") ? Id(removal["Target"]) : (EntityId?)null;
            bool targetIsChar = target.HasValue && tracks.Any(t => t.Id == target.Value);
            string cls; bool pass; string detail = null;
            string predKind = pred == null ? "none" : pred.Kind.ToString();
            if (removalTick == null) { cls = "unremoved"; pass = predTick == null; }
            else if (actualCls == "hit" && targetIsChar)
            {
                cls = "hit"; pass = predTick == removalTick && pred.Kind == RemovalKind.Hit && pred.Target == target.Value;
            }
            else if (actualCls == "rangeEnd") { cls = "rangeEnd"; pass = predTick == removalTick && pred.Kind == RemovalKind.RangeEnd; }
            else if (actualCls == "pierceHit")
            {
                cls = "pierce"; pass = predTick == removalTick && (pred.Kind == RemovalKind.Pierce || pred.Kind == RemovalKind.RangeEnd);
                if (pass && removal.ContainsKey("pierceCount")) detail = "pierceCount actual=" + I(removal["pierceCount"]) + " predicted=" + pred.PierceCount;
            }
            else if (actualCls == "wall")
            {
                cls = "wall";
                pass = predTick == removalTick && pred.Kind == RemovalKind.Wall;
                if (pred != null && pred.Kind == RemovalKind.Wall && removal.ContainsKey("wallPoint"))
                {
                    var wp = Vec(removal["wallPoint"]); double e = V2.Dist(wp, pred.WallPoint);
                    if (predTick == removalTick) wallErr.Add(e);
                    if (e > WallTolerance) { pass = false; detail = "wallPoint err " + e.ToString("0.###", Inv); }
                }
            }
            else if (actualCls == "noPayload" && def.Template == ProjectileTemplate.AOE)
            {
                cls = "aoeEnd";
                int dt = predTick.HasValue ? removalTick.Value - predTick.Value : 99;
                pass = dt >= 0 && dt <= 2; exact.Add("aoeEnd", dt == 0);
                string key = "aoe:" + dt; int c; tickDelta.TryGetValue(key, out c); tickDelta[key] = c + 1;
            }
            else
            {
                cls = "consistency:" + (actualCls == "hit" ? "hitNonCharacter" : actualCls);
                pass = predTick == null || predTick >= removalTick;
            }
            if (cls == "hit" || cls == "rangeEnd" || cls == "wall" || cls == "pierce")
            {
                if (predTick.HasValue && removalTick.HasValue) { string key = cls + ":" + (predTick.Value - removalTick.Value); int c; tickDelta.TryGetValue(key, out c); tickDelta[key] = c + 1; }
                exact.Add(cls, pass);
            }
            if (redirected) cls += "/redirected";

            total.Add(cls, pass);
            bool isGeneric = def.Template == ProjectileTemplate.Projectile && !def.PriorityCollision && !type.Bool("PiercingProjectile")
                && !(name.Contains("Duplicate") || name.Contains("StackedDeck") || name.Contains("TrickShot") || name.Contains("PolarBarrier"));
            if (isGeneric && !redirected) generic.Add(cls, pass);
            Tally tt;
            if (!byType.TryGetValue(name, out tt)) byType[name] = tt = new Tally(); tt.Add(cls, pass);
            if (!byTemplate.TryGetValue(template, out tt)) byTemplate[template] = tt = new Tally(); tt.Add(cls, pass);
            string attr = B(r["attributed"]) ? "attributed" : "notAttributed";
            if (!byAttr.TryGetValue(attr, out tt)) byAttr[attr] = tt = new Tally(); tt.Add(cls, pass);

            if (!pass)
            {
                string mc = name + " " + cls + " -> predicted " + predKind + (predTick.HasValue && removalTick.HasValue ? " dt=" + (predTick.Value - removalTick.Value) : "");
                string mk = cls + " -> " + predKind + (predTick.HasValue && removalTick.HasValue ? (predTick < removalTick ? " early" : predTick > removalTick ? " late" : " sameTick") : "");
                int c; mismatchClasses.TryGetValue(mk, out c); mismatchClasses[mk] = c + 1;
                if (mismatches.Count < samples)
                    mismatches.Add(new Dictionary<string, object> {
                        { "summary", mc }, { "recording", rec }, { "entity", id.ToString() }, { "objectName", name }, { "seed", seed }, { "spawnTick", spawnTick },
                        { "actual", new Dictionary<string, object> { { "tick", removalTick }, { "class", actualCls }, { "target", target.HasValue ? target.Value.ToString() : null }, { "removal", removal } } },
                        { "predicted", new Dictionary<string, object> { { "tick", predTick }, { "kind", predKind }, { "target", pred != null && (pred.Kind == RemovalKind.Hit || pred.Kind == RemovalKind.Pierce) ? pred.Target.ToString() : null },
                            { "elapsed", pred != null ? (object)Math.Round(pred.ElapsedSeconds, 4) : null }, { "wallPoint", pred != null && pred.Kind == RemovalKind.Wall ? new[] { Math.Round(pred.WallPoint.X, 3), Math.Round(pred.WallPoint.Y, 3) } : null },
                            { "wallGeometry", pred != null && pred.Kind == RemovalKind.Wall ? pred.WallGeometryId + "/flags" + pred.WallFlags : null } } },
                        { "detail", detail } });
            }
            else if (detail != null && detail.StartsWith("pierceCount")) { int c; mismatchClasses.TryGetValue("pierceCountInfo:" + detail, out c); mismatchClasses["pierceCountInfo:" + detail] = c + 1; }
        }
        Func<SortedDictionary<string, Tally>, object> dump = m => m.ToDictionary(kv => kv.Key, kv => kv.Value.ToJson());
        var res = new Dictionary<string, object>
        {
            { "totals", total.ToJson() },
            { "genericStraightNonRedirected", generic.ToJson() },
            { "simulableExact", exact.ToJson() },
            { "byTemplate", dump(byTemplate) },
            { "byAttribution", dump(byAttr) },
            { "byObjectType", dump(byType) },
            { "tickDeltaPredictedMinusActual", tickDelta },
            { "wallPointError", wallErr.Count == 0 ? null : new Dictionary<string, object> { { "n", wallErr.Count }, { "median", Pct(wallErr, 0.5) }, { "p95", Pct(wallErr, 0.95) }, { "max", wallErr.Max() }, { "within0.05", wallErr.Count(x => x <= 0.05) }, { "within0.15", wallErr.Count(x => x <= 0.15) } } },
            { "seedFallbacks", seedFallback },
            { "sweepDiagnostics", new Dictionary<string, object> { { "tests", Projectile.SweepTests }, { "retailVsAnalyticDisagreements", Projectile.SweepDisagreements } } },
            { "mismatchClasses", mismatchClasses.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
            { "mismatchSamples", mismatches },
        };
        Console.WriteLine("== " + mode);
        PrintTally("totals", total); PrintTally("generic", generic); PrintTally("simulableExact", exact);
        return res;
    }

    static void PrintTally(string label, Tally t)
    {
        Console.WriteLine("  " + label + ": " + string.Join(", ", t.Classes.Select(kv => kv.Key + " " + kv.Value[1] + "/" + kv.Value[0])));
    }
    static double Pct(List<double> v, double q) { var s = v.OrderBy(x => x).ToList(); return Math.Round(s[Math.Min(s.Count - 1, (int)(q * s.Count))], 4); }

    // ---- JSON helpers ----
    static int I(object o) { return Convert.ToInt32(o, Inv); }
    static double D(object o) { return Convert.ToDouble(o, Inv); }
    static bool B(object o) { if (o is bool) return (bool)o; return o != null && Convert.ToInt32(o, Inv) != 0; }
    static EntityId Id(object o) { var a = (object[])o; return new EntityId(I(a[0]), I(a[1])); }
    static Vector2 Vec(object o) { var a = (object[])o; return V2.Make(D(a[0]), D(a[1])); }
    static bool Same(Vector2 a, Vector2 b) { return Math.Abs(a.X - b.X) < 1e-4 && Math.Abs(a.Y - b.Y) < 1e-4; }

    static string Json(object o, int ind)
    {
        var sb = new StringBuilder(); W(sb, o, ind); return sb.ToString();
    }
    static void W(StringBuilder sb, object o, int ind)
    {
        string pad = new string(' ', ind + 1), endPad = new string(' ', ind);
        if (o == null) { sb.Append("null"); return; }
        if (o is string) { sb.Append(Q((string)o)); return; }
        if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
        if (o is double || o is float || o is decimal) { sb.Append(Convert.ToDouble(o, Inv).ToString("R", Inv)); return; }
        if (o is int || o is long) { sb.Append(Convert.ToString(o, Inv)); return; }
        var dict = o as System.Collections.IDictionary;
        if (dict != null)
        {
            if (dict.Count == 0) { sb.Append("{}"); return; }
            sb.Append("{\n"); bool first = true;
            foreach (System.Collections.DictionaryEntry kv in dict)
            {
                if (!first) sb.Append(",\n"); first = false;
                sb.Append(pad).Append(Q(Convert.ToString(kv.Key, Inv))).Append(": "); W(sb, kv.Value, ind + 1);
            }
            sb.Append("\n").Append(endPad).Append("}"); return;
        }
        var list = o as System.Collections.IEnumerable;
        if (list != null)
        {
            var items = list.Cast<object>().ToList();
            bool flat = items.All(x => x == null || x is string || x.GetType().IsPrimitive || x is decimal);
            if (flat) { sb.Append("["); for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append(", "); W(sb, items[i], ind + 1); } sb.Append("]"); return; }
            sb.Append("[\n");
            for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append(",\n"); sb.Append(pad); W(sb, items[i], ind + 1); }
            sb.Append("\n").Append(endPad).Append("]"); return;
        }
        sb.Append(Q(o.ToString()));
    }
    static string Q(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }
}
