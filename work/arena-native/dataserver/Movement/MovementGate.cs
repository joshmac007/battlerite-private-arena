// MovementGate.exe [gameRoot|-] [tracks.jsonl|-] [actorsDir|-] [out.json|-]
// Replays every v410 movement-family object (outputs/Data host - v410 movement tracks.jsonl) through DataHost.Movement
// from its recorded spawn state and wire updates, and compares per-tick positions, character flags and the removal tick
// with the original server. Replays champion walking from the recorded per-tick commands (actor histories from
// specs/tools/movement/run_movement_tracks.ps1, default %TEMP%\movement-tracks\actors). Attacks the open questions of
// specs/movement.md section 9 with variant runs. Writes outputs/Data host - movement gate.json.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

static class MovementGate
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Tol = 0.05, TolLoose = 0.1, StepTol = 0.02;
    const string DefaultMap = "37bc7bd5353c26b4e93cb844b3c67c12";
    static TextWriter Out; static string DebugName; static bool UseChampionRadius = true; static Dictionary<int, float> ChampRadius = new Dictionary<int, float>();

    static int Main(string[] args)
    {
        string gr = args.Length > 0 && args[0] != "-" && !args[0].StartsWith("--") ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(gr, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new System.Reflection.AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null; };
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        return Run(gr, args);
    }

    // ------------------------------------------------------------------ data model of the tracks file
    sealed class Pose
    {
        public int T, Ms; public double X, Y; public Dictionary<string, object> S;
        public Vector2 P { get { return V2.Make(X, Y); } }
        public bool? Flag(string k) { object o; return S.TryGetValue(k, out o) && o is bool ? (bool?)(bool)o : null; }
        public int? CollisionFlags { get { object o; return S.TryGetValue("CollisionFlags", out o) && o != null ? EnumVal(o) : null; } }
        public Vector2? Vec(string k) { object o; return S.TryGetValue(k, out o) && o is object[] ? (Vector2?)V2.Make(D(((object[])o)[0]), D(((object[])o)[1])) : null; }
        public double? Num(string k) { object o; return S.TryGetValue(k, out o) && o != null && !(o is object[]) && !(o is string) && !(o is bool) ? (double?)D(o) : null; }
    }
    sealed class Obj
    {
        public string Rec, Name, MovedKey; public int TypeId, S; public int? E;
        public Dictionary<string, object> Spawn, Removal; public List<KeyValuePair<int, Dictionary<string, object>>> Updates = new List<KeyValuePair<int, Dictionary<string, object>>>();
        public SortedDictionary<int, Pose> Moved, Owner; public bool OwnerMoves; public DisplacementDef Def; public int[] TargetId, OwnerId;
        public int? NextSpawnOnTarget; public bool TargetIsDummy; public float MovedRadius = 0.6f; public int MovedChampion; public List<Obj> Overlapping = new List<Obj>();
        public bool HitRemoval { get { return Removal != null && (Removal.ContainsKey(RemovalPayload.DashHit.ToString(Inv)) || Removal.ContainsKey(RemovalPayload.Blocked.ToString(Inv))); } }
        public bool OtherPayload { get { return Removal != null && Removal.Keys.Any(k => k != RemovalPayload.Expired.ToString(Inv) && k != RemovalPayload.DashHit.ToString(Inv) && k != RemovalPayload.Blocked.ToString(Inv)); } }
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

    // ------------------------------------------------------------------ main
    static int Run(string root, string[] args)
    {
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && args[i - 1] == "--debug")).ToList();
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        string outputs = Path.Combine(repo, "outputs");
        string tracksPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(outputs, "Data host - v410 movement tracks.jsonl");
        string actorsDir = pos.Count > 2 && pos[2] != "-" ? pos[2] : Path.Combine(Path.GetTempPath(), @"movement-tracks\actors");
        string outPath = pos.Count > 3 && pos[3] != "-" ? pos[3] : Path.Combine(outputs, "Data host - movement gate.json");
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--debug") DebugName = args[i + 1];
        RetailRuntime.Install(root);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        var cat = RetailCatalog.Load(root);
        Out.WriteLine("catalog " + cat.Types.Count + " types");
        if (args.Contains("--knockback-only"))
        {   // refresh only the knockbackRules section of an existing report (all other numbers kept as they are)
            var old = File.Exists(outPath) ? (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(outPath)) : new Dictionary<string, object>();
            old["knockbackRules"] = KnockbackGate.Run(cat, outputs, root, js, Out);
            object fo; var fd = old.TryGetValue("findings", out fo) ? fo as Dictionary<string, object> : null;
            if (fd != null)
            {
                var open = ((object[])fd["open"]).Where(x => !((string)x).StartsWith("Knockback distance spread", StringComparison.Ordinal)).ToArray();
                var resolved = ((object[])fd["resolved"]).Where(x => !((string)x).StartsWith("Knockback rule", StringComparison.Ordinal)).Concat(new object[] { KnockbackFinding }).ToArray();
                fd["open"] = open; fd["resolved"] = resolved;
            }
            File.WriteAllText(outPath, Json(old, 0) + "\n", new UTF8Encoding(false));
            Out.WriteLine("wrote knockbackRules into " + outPath);
            return 0;
        }

        // tracks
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
            if (mc != null && cat.TryGet(Convert.ToInt32(mc), out ct)) { o.MovedChampion = ct.Id; if (ct.TryState("MapCollisionRadius", out rs)) o.MovedRadius = (float)rs.DefaultFloat; }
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

        // actors (locomotion + other characters for contact tests) and maps
        var actors = LoadActors(js, actorsDir);
        var mapOf = new Dictionary<string, string>();
        foreach (var kv in actors) mapOf[kv.Key] = kv.Value.Map;
        var maps = new Dictionary<string, MovementMap>(); var mapReport = new Dictionary<string, object>();
        foreach (var g in objs.GroupBy(o => MapFor(mapOf, o.Rec)))
        {
            var pts = new List<Vector2>();
            foreach (var o in g) foreach (var tr in new[] { o.Moved, o.Owner }) if (tr != null) foreach (var p in tr.Values) if (p.Flag("IsDead") != true) pts.Add(p.P);
            foreach (var kv in actors.Where(a => a.Value.Map == g.Key)) foreach (var ch in kv.Value.Chars.Values) foreach (var st in ch.Rows.Values) if (st.HasPos && !st.Dead) pts.Add(st.P);
            var mm = new MovementMap(root, g.Key); maps[g.Key] = mm;
            var probe = new MapGeometry(root, g.Key);
            var gates = probe.PolygonsContaining(pts.Where((p, i) => i % 7 == 0), MapGeometry.SpawnBlock);
            foreach (int id in gates) mm.DisableGeometry(id);
            mapReport[g.Key] = new Dictionary<string, object> { { "objects", g.Count() }, { "disabledSpawnGates", gates.OrderBy(x => x).Cast<object>().ToList() } };
        }

        var report = new Dictionary<string, object>();
        report["scope"] = "DataHost.Movement (Displacement + Locomotion) replayed against the v410 original server: every movement-family object in the tracks file " +
            "from its recorded spawn state + wire updates (TargetPosition/Duration/ForcedStop/LerpFactor), closed loop (simulated pose feeds the next tick), retail map " +
            "collision; per-tick position, character flags and removal tick compared with the recording. Walking replayed from recorded per-tick commands.";
        report["inputs"] = new Dictionary<string, object> { { "tracks", tracksPath }, { "objects", objs.Count }, { "actorsDir", actorsDir }, { "actorRecordings", actors.Count }, { "maps", mapReport },
            { "tolerance_m", Tol }, { "looseTolerance_m", TolLoose } };

        // ---- displacement replay: baseline and variants for the open questions
        var variants = new List<KeyValuePair<string, Action>>
        {
            new KeyValuePair<string, Action>("baseline", () => { }),
            new KeyValuePair<string, Action>("moverRadius=0.6 (Character default)", () => { UseChampionRadius = false; }),
            new KeyValuePair<string, Action>("dashWalls=StopAtWall r=char", () => { Displacement.DashWalls = WallResponse.StopAtWall; }),
            new KeyValuePair<string, Action>("dashWalls=Slide r=object", () => { Displacement.DashUsesObjectRadius = true; }),
            new KeyValuePair<string, Action>("dashWalls=StopAtWall r=object", () => { Displacement.DashWalls = WallResponse.StopAtWall; Displacement.DashUsesObjectRadius = true; }),
            new KeyValuePair<string, Action>("dashWalls=None", () => { Displacement.DashWalls = WallResponse.None; }),
            new KeyValuePair<string, Action>("knockbackWalls=StopAtWall", () => { Displacement.KnockbackWalls = WallResponse.StopAtWall; }),
            new KeyValuePair<string, Action>("knockbackWalls=None", () => { Displacement.KnockbackWalls = WallResponse.None; }),
            new KeyValuePair<string, Action>("stopTick=hold", () => { Displacement.StepOnStopTick = false; }),
            new KeyValuePair<string, Action>("dashStepOnRemovalTick=true", () => { Displacement.DashStepsOnRemovalTick = true; }),
            new KeyValuePair<string, Action>("knockbackStepOnRemovalTick=false", () => { Displacement.KnockbackStepsOnRemovalTick = false; }),
            new KeyValuePair<string, Action>("travelStepOnRemovalTick=false", () => { Displacement.TravelStepsOnRemovalTick = false; }),
            new KeyValuePair<string, Action>("arrivalTick=movingFlags", () => { Displacement.ArrivalTickIsMoving = true; }),
        };
        var variantRes = new Dictionary<string, object>();
        Dictionary<string, object> baseline = null;
        foreach (var v in variants)
        {
            ResetTunables(); v.Value();
            var res = ReplayAll(objs, maps, mapOf, actors, v.Key == "baseline");
            if (v.Key == "baseline") baseline = res;
            variantRes[v.Key] = Summary(res);
            Out.WriteLine(v.Key + ": " + Json(Summary(res), -1));
        }
        ResetTunables();
        report["displacement"] = SummaryFull(baseline);
        report["variants"] = variantRes;

        // ---- open-loop step analysis (walls) per kind and response
        report["wallSteps"] = WallSteps(objs, maps, mapOf);
        // ---- knockback distance spread / direction source
        report["knockbackAnalysis"] = KnockbackAnalysis(objs);
        // ---- which hits knock back, spawned type, duration, target position (KnockbackRules), vs every v410 knockback
        report["knockbackRules"] = KnockbackGate.Run(cat, outputs, root, js, Out);
        // ---- data-mode target/duration rules (Dash range, UseMinRange, TravelBuff retarget + UseDistanceFraction)
        report["dataModeTargets"] = DataModeTargets(objs);
        // ---- locomotion
        foreach (var t in cat.Types) { RetailState rs; if (t.IsCharacterPath && t.TryState("MapCollisionRadius", out rs)) { try { ChampRadius[t.Id] = (float)rs.DefaultFloat; } catch (FormatException) { } } }
        report["locomotion"] = LocomotionReplay(actors, maps, cat);
        UseChampionRadius = false; Locomotion.Blend = VelocityBlend.AccelerateThenFriction;
        var loc06 = LocomotionPass(actors, maps, null);
        report["locomotionWithRadius06"] = new Dictionary<string, object> { { "positionError_openLoop_byClass", loc06["positionError_openLoop_byClass"] }, { "mapHitTicks", loc06["mapHitTicks"] }, { "mapHitTicksMatched(<=0.02)", loc06["mapHitTicksMatched(<=0.02)"] } };
        UseChampionRadius = true;
        // ---- curves
        var curves = new List<object>();
        foreach (var d in objs.Where(o => o.Def != null).Select(o => o.Def).Distinct())
            foreach (var c in new[] { d.Curve, d.Curve2 })
                if (c != null) curves.Add(new Dictionary<string, object> { { "type", d.Name }, { "guid", c.Guid }, { "row", c.Row }, { "retailSampler", c.UsesRetail }, { "childOverridesDeclaring", c.OverriddenByChild },
                    { "u0.1", Math.Round(c.Sample(0.1f), 5) }, { "u0.5", Math.Round(c.Sample(0.5f), 5) }, { "u1", Math.Round(c.Sample(1f), 5) } });
        report["curves"] = curves;
        report["exceptionRegistry"] = DisplacementRules.All.Select(r => (object)new Dictionary<string, object> { { "name", r.Name }, { "modeled", r.Modeled }, { "forcedStopOnContact", r.ForcedStopOnContact },
            { "removeOnContact", r.RemoveOnContact }, { "holdUntilDuration", r.HoldUntilDuration }, { "note", r.Note } }).ToList();
        report["findings"] = new Dictionary<string, object> {
            { "resolved", new List<object> {
                "Wall radius (open question 1, and knockback slides): the moved character's OWN MapCollisionRadius state (champions 0.5/0.55/0.6/0.7) with StaticCollisionSolver.SolveSlideCollision. wallSteps: Dash blocked+map-hit steps match slide@char (vs 0 for any 0.6/0.8/object-radius/stop response); Knockback 234/238 (slide@0.6: 185, stop: 66-84). Dashes slide like knockbacks; no special dash wall response and no early removal on walls. variants['moverRadius=0.6 (Character default)'] shows the closed-loop loss.",
                "Removal-tick motion: TravelBuff (SetPositionOnTravelEnd) and Knockback take their last step on the removal tick (variants travelStepOnRemovalTick=false and knockbackStepOnRemovalTick=false lose objects). For Dashes it is a tie closed-loop; DestroyAfterDuration dashes (Retribution) visibly hold the previous pose on the removal tick, so the default is no step.",
                "Walking uses the same per-champion MapCollisionRadius: map-hit walking ticks matched within 2 cm rise from about 51% (0.6) to 81% (champion radius); compare locomotion.byVelocityBlend.AccelerateThenFriction with locomotionWithRadius06.",
                "Phase flags: the arrival tick (first age >= Duration) already shows PostWait flags (IsTravelling off for dashes, PostTravelOptions for travels; CollisionFlags back to 87 that tick); a ForcedStop tick still shows moving flags and still takes its step (variants arrivalTick=movingFlags, stopTick=hold).",
                "Friction 20 vs 30 (open question 3): synced Friction is what the server applies (decel matches the synced value on 2,032 of 2,616 clean decel ticks; the other value on 58). Friction switches to 20 exactly when IsMounted becomes True (66/66, together with MovementSpeed 5.2 = mount speed) and back to 30 on dismount (66/66). The '5.2 for every champion' speed is the mount, not a round-start haste.",
                "Velocity blend: v += Input*Acceleration*dt, then friction, then clamp to MovementSpeed (AccelerateThenFriction) beats the net-acceleration blend on every class, notably turns.",
                "Intervene Duration = Duration*D/Range exactly; the 0.01 wire value is rounded, not truncated (dataModeTargets.Intervene).",
                "Newest displacement replaces the older one on its spawn tick (replaced:ok in byType) - generic, any template pair.",
                KnockbackFinding } },
            { "open", new List<object> {
                "Unannounced early dash removals (earlyNoPayload: Retribution 13, PrismaticStrike 22, MoltenFist 5): contact ends the dash without a payload; needs character-contact detection (Displacement.FindContact is provided, not yet scored).",
                "PreWait-end retarget: direction from the owner's aim fits better than the spawn cursor, but the distance also changes (cursor re-read); exact source unknown (dataModeTargets.*retargetErr*).",
                "Moving-target travels (SpiritGuide/SoulTransfer recast), SunriseFly return leg, RootClaw lerped curve: unmodeled by design (exception registry).",
                "Body-vs-body pushes (DynamicSpatialCollision.SolvePosition) are modeled in Movement/BodyPush.cs, Locomotion.cs and Sim/MatchSim.cs (Oracle/ProbeBodyPush.cs); standalone single-actor MovementGate locomotion replay still skips multi-actor pushes.",
                "Locomotion residual: per-tick commands are reconstructed (one input per tick split into ~33 ms commands); turning/accel ticks with mid-tick input changes cannot be reproduced without the real command stream." } } };        report["tunables"] = new Dictionary<string, object> { { "CharacterRadius", Displacement.CharacterRadius }, { "DashWalls", Displacement.DashWalls.ToString() }, { "DashUsesObjectRadius", Displacement.DashUsesObjectRadius },
            { "KnockbackWalls", Displacement.KnockbackWalls.ToString() }, { "TravelWalls", Displacement.TravelWalls.ToString() }, { "StepOnStopTick", Displacement.StepOnStopTick }, { "ArrivalTickIsMoving", Displacement.ArrivalTickIsMoving },
            { "LocomotionBlend", Locomotion.Blend.ToString() } };
        File.WriteAllText(outPath, Json(report, 0) + "\n", new UTF8Encoding(false));
        Out.WriteLine("wrote " + outPath);
        return 0;
    }

    const string KnockbackFinding = "Knockback rule (open question 2, knockbackRules): the +-0.3 m spread is the target's input, not noise. TargetPosition = P0 + dir*KnockbackRange + unit(InputDirection)*k, offset exactly along the input (perpendicular < 1 cm), k = KnockbackInfluence*MovementSpeed*Duration*g, g = KnockbackCanCastAbilities ? 1-exp(-(Range/Duration)/6) : 1 (MoltenFist, CanCast False: k = speed*duration). Direction: projectile travel Direction (p50 0.5 deg on zero-input hits), melee Direction / dash heading / owner aim, owner->target for leaps, PBAoE and aura buffs, impact centre->target for throws, target->owner for pulls (stop 1.25 m short, Duration = base + perRange*distance). Which hits: own KnockbackType+Range+Duration, else the applied buff's (SeismicShock.BuffType -> SeismicShockDebuff), UseKnockback False disables, owner-buff variants (BashCombo.SpringBuff) and suffixed sets (StormMace ...Static vs target Static). Recall 431/432, precision 160/164 on tracked enemy hits.";

    static void ResetTunables()
    {
        Displacement.DashWalls = Displacement.TravelWalls = Displacement.KnockbackWalls = WallResponse.Slide;
        UseChampionRadius = true; Displacement.DashUsesObjectRadius = false; Displacement.StepOnStopTick = true; Displacement.ArrivalTickIsMoving = false;
        Displacement.DashStepsOnRemovalTick = false; Displacement.TravelStepsOnRemovalTick = true; Displacement.KnockbackStepsOnRemovalTick = true;
    }

    static string MapFor(Dictionary<string, string> mapOf, string rec) { string m; return mapOf.TryGetValue(rec, out m) ? m : DefaultMap; }

    // ------------------------------------------------------------------ displacement replay
    static readonly string[] FlagNames = { "IsTravelling", "IsMovementControlled", "IsMovementImpaired", "IsUnHitable", "IsImmaterial", "IsRotationImpaired", "IsInterrupted", "CollisionFlags" };

    sealed class ObjResult
    {
        public Obj O; public string Status; public double MaxErr, MaxErrLoose; public List<double> Errs = new List<double>(); public int? DivergeTick;
        public int? PredRemoval; public string PredReason; public bool RemovalOk; public string RemovalClass;
        public Dictionary<string, int[]> Flags = new Dictionary<string, int[]>(); public bool FlagsOk = true; public List<string> FlagMiss = new List<string>();
        public int WallHits; public int? PredContactTick, RecContactTick;
    }

    static Dictionary<string, object> ReplayAll(List<Obj> objs, Dictionary<string, MovementMap> maps, Dictionary<string, string> mapOf, Dictionary<string, ActorRec> actors, bool details)
    {
        var results = new List<ObjResult>();
        foreach (var o in objs) results.Add(ReplayOne(o, maps[MapFor(mapOf, o.Rec)], actors));
        var res = new Dictionary<string, object>();
        res["_results"] = results;
        return res;
    }

    static ObjResult ReplayOne(Obj o, MovementMap map, Dictionary<string, ActorRec> actors)
    {
        var r = new ObjResult { O = o };
        if (o.Def == null) { r.Status = "noDef"; return r; }
        if (o.Moved == null || !o.Moved.ContainsKey(o.S)) { r.Status = "noTrack"; return r; }
        var tp0 = V(o.Spawn, "TargetPosition") ?? o.Updates.Select(u => V(u.Value, "TargetPosition")).FirstOrDefault(x => x.HasValue);
        object durO; o.Spawn.TryGetValue("Duration", out durO);
        if (!tp0.HasValue || durO == null) { r.Status = "noTarget"; return r; }
        var rows = o.Moved; var p0 = rows[o.S];
        var d = Displacement.FromState(o.Def, p0.Ms, p0.P, tp0.Value, (float)D(durO));
        d.Retargeted = true;   // replay: the retarget arrives on the wire
        d.MoverRadius = UseChampionRadius ? o.MovedRadius : 0.6f;
        object lf; if (o.Spawn.TryGetValue("LerpFactor", out lf)) d.LerpFactor = (float)D(lf);
        Pose prev; if (rows.TryGetValue(o.S - 1, out prev) && prev.CollisionFlags.HasValue) d.CharacterFlags = prev.CollisionFlags.Value == 2 ? 87 : prev.CollisionFlags.Value;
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
                    var tp = V(u, "TargetPosition"); if (tp.HasValue) d.TargetPosition = tp.Value;
                    object x; if (u.TryGetValue("Duration", out x) && x != null) d.Duration = (float)D(x);
                    if (u.TryGetValue("LerpFactor", out x) && x != null) d.LerpFactor = (float)D(x);
                    if (u.TryGetValue("ForcedStop", out x) && x is bool && (bool)x) { d.Stop(row.Ms); if (r.RecContactTick == null) r.RecContactTick = t; }
                }
            if (o.E.HasValue && t == o.E.Value && extRemoval) { r.PredRemoval = t; r.PredReason = o.HitRemoval ? "external:hit" : "external:other"; break; }
            if (o.NextSpawnOnTarget.HasValue && t == o.NextSpawnOnTarget.Value && t > o.S) { r.PredRemoval = t; r.PredReason = "replaced"; break; }
            var st = d.Step(row.Ms, pos, map);
            pos = st.Position; pred[t] = pos; predFlags[t] = st.Flags;
            if (st.WallHit) r.WallHits++;
            if (DebugName == o.Name) Out.WriteLine("  dbg " + o.Rec + " s" + o.S + " t+" + (t - o.S) + " ms" + (row.Ms - p0.Ms) + " pred " + pos.X.ToString("F3", Inv) + "," + pos.Y.ToString("F3", Inv) + " rec " + row.X.ToString("F3", Inv) + "," + row.Y.ToString("F3", Inv) + " " + st.Phase + " " + st.Flags + (st.Remove ? " REMOVE" : "") + (o.E == t ? " <recRemoval>" : "") + " dur" + d.Duration + " tp" + d.TargetPosition.X.ToString("F2", Inv) + "," + d.TargetPosition.Y.ToString("F2", Inv));
            if (st.Remove) { r.PredRemoval = t; r.PredReason = st.Reason.ToString(); break; }
        }
        // removal class first (an earlier recorded removal without payload or replacement = an unannounced stop, e.g. a dash contact)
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
        // removal
        if (!o.E.HasValue) r.RemovalClass = "noRecordedRemoval";
        else if (r.PredReason != null && r.PredReason.StartsWith("external")) { r.RemovalClass = "external"; r.RemovalOk = true; }
        else if (early) { r.RemovalClass = "earlyNoPayload"; r.RemovalOk = false; }
        else { r.RemovalOk = r.PredRemoval == o.E; r.RemovalClass = r.PredReason == "replaced" ? "replaced" : "expired"; }
        // flags (skip ticks shared with another displacement on the same character)
        for (int t = o.S; t <= Math.Min(o.E ?? last, last); t++)
        {
            if (o.Overlapping.Any(x => x.S <= t && x.E >= t)) continue;
            Pose row; if (!rows.TryGetValue(t, out row)) continue;
            MotionFlags f; bool have = predFlags.TryGetValue(t, out f);
            if (!have) f = new MotionFlags { CollisionFlags = d.CharacterFlags };   // removed
            foreach (var fn in FlagNames)
            {
                if (o.Def.Kind == DisplacementKind.Knockback && fn == "IsInterrupted") continue;
                if (o.TargetIsDummy && (fn == "IsUnHitable" || fn == "IsImmaterial")) continue;   // per-source debuff on ArenaDummy (SeismicShock)
                bool ok;
                if (fn == "CollisionFlags") { var rc = row.CollisionFlags; if (!rc.HasValue) continue; ok = rc.Value == f.CollisionFlags; }
                else { var rv = row.Flag(fn); if (!rv.HasValue) continue; ok = rv.Value == FlagValue(f, fn); }
                int[] c; if (!r.Flags.TryGetValue(fn, out c)) r.Flags[fn] = c = new int[2];
                c[0]++; if (ok) c[1]++;
                else if (fn == "IsTravelling" || fn == "IsMovementControlled" || fn == "IsUnHitable" || fn == "IsImmaterial" || fn == "CollisionFlags")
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

    static Dictionary<string, object> Summary(Dictionary<string, object> res)
    {
        var results = (List<ObjResult>)res["_results"];
        var sc = results.Where(r => r.Status == "scored").ToList();
        Func<IEnumerable<ObjResult>, Dictionary<string, object>> agg = g =>
        {
            var l = g.ToList();
            return new Dictionary<string, object> {
                { "objects", l.Count },
                { "positionPass(max<=0.05)", l.Count(r => r.MaxErr <= Tol) }, { "positionPass(max<=0.1)", l.Count(r => r.MaxErr <= TolLoose) },
                { "removalPass", l.Count(r => r.RemovalOk) }, { "removalScored", l.Count(r => r.RemovalClass != "noRecordedRemoval") },
                { "flagsPass", l.Count(r => r.FlagsOk) },
                { "allPass", l.Count(r => r.MaxErr <= TolLoose && r.RemovalOk && r.FlagsOk) },
                { "perTickError", Pct(l.SelectMany(r => r.Errs)) } };
        };
        var s = new Dictionary<string, object>();
        s["total"] = agg(sc);
        s["unscored"] = results.Where(r => r.Status != "scored").GroupBy(r => r.Status).ToDictionary(g => g.Key, g => (object)g.Count());
        foreach (var k in sc.GroupBy(r => r.O.Def.Kind)) s[k.Key.ToString()] = agg(k);
        return s;
    }

    static Dictionary<string, object> SummaryFull(Dictionary<string, object> res)
    {
        var s = Summary(res);
        var results = ((List<ObjResult>)res["_results"]).Where(r => r.Status == "scored").ToList();
        var byType = new Dictionary<string, object>();
        foreach (var g in results.GroupBy(r => r.O.Name).OrderByDescending(g => g.Count()))
        {
            var l = g.ToList(); var def = l[0].O.Def;
            var flagRates = l.SelectMany(r => r.Flags).GroupBy(kv => kv.Key).ToDictionary(x => x.Key, x => (object)Math.Round(x.Sum(k => k.Value[1]) / (double)Math.Max(1, x.Sum(k => k.Value[0])), 4));
            byType[g.Key] = new Dictionary<string, object> {
                { "kind", def.Kind.ToString() }, { "objects", l.Count }, { "ruleModeled", def.Rule == null ? "data" : def.Rule.Modeled ? "rule" : "unmodeled" },
                { "positionPass(<=0.05)", l.Count(r => r.MaxErr <= Tol) }, { "positionPass(<=0.1)", l.Count(r => r.MaxErr <= TolLoose) },
                { "removalPass", l.Count(r => r.RemovalOk) + "/" + l.Count(r => r.RemovalClass != "noRecordedRemoval") },
                { "removalClasses", l.GroupBy(r => r.RemovalClass + (r.RemovalOk ? ":ok" : ":miss")).ToDictionary(x => x.Key, x => (object)x.Count()) },
                { "removalMissDelta(pred-rec)", l.Where(r => !r.RemovalOk && r.PredRemoval.HasValue && r.O.E.HasValue).GroupBy(r => r.PredRemoval.Value - r.O.E.Value).OrderBy(x => x.Key).ToDictionary(x => x.Key.ToString(Inv), x => (object)x.Count()) },
                { "flagsPass", l.Count(r => r.FlagsOk) }, { "flagAgreement", flagRates },
                { "allPass", l.Count(r => r.MaxErr <= TolLoose && r.RemovalOk && r.FlagsOk) },
                { "perTickError", Pct(l.SelectMany(r => r.Errs)) },
                { "objectsWithWallHits", l.Count(r => r.WallHits > 0) },
                { "divergeTick(first>0.05)", l.Where(r => r.DivergeTick.HasValue).GroupBy(r => r.DivergeTick.Value).OrderBy(x => x.Key).Take(8).ToDictionary(x => x.Key.ToString(Inv), x => (object)x.Count()) },
                { "flagMissExamples", l.Where(r => !r.FlagsOk).Take(3).Select(r => (object)(r.O.Rec + " e" + r.O.S + ": " + string.Join(",", r.FlagMiss))).ToList() },
                { "worstExamples", l.OrderByDescending(r => r.MaxErr).Take(2).Select(r => (object)(r.O.Rec + " spawn " + r.O.S + " maxErr " + Math.Round(r.MaxErr, 3) + " divergeTick " + r.DivergeTick + " walls " + r.WallHits)).ToList() } };
        }
        s["byType"] = byType;
        return s;
    }

    // ------------------------------------------------------------------ walls: open-loop per-step comparison
    static Dictionary<string, object> WallSteps(List<Obj> objs, Dictionary<string, MovementMap> maps, Dictionary<string, string> mapOf)
    {
        var acc = new Dictionary<string, Dictionary<string, int>>();
        var respList = new[] { "slide@char", "stop@char", "slide@0.6", "stop@0.6", "slide@obj", "stop@obj", "slide@obj+0.2", "slide@0.8", "stop@0.8", "none", "hold" };
        var examples = new List<object>();
        foreach (var o in objs)
        {
            if (o.Def == null || o.Moved == null || !o.Moved.ContainsKey(o.S) || !o.E.HasValue) continue;
            var tp0 = V(o.Spawn, "TargetPosition"); object durO; o.Spawn.TryGetValue("Duration", out durO);
            if (!tp0.HasValue || durO == null) continue;
            var map = maps[MapFor(mapOf, o.Rec)];
            var rows = o.Moved;
            // desired path from the replay object (pose-independent), stepping on recorded poses
            var d = Displacement.FromState(o.Def, rows[o.S].Ms, rows[o.S].P, tp0.Value, (float)D(durO)); d.Retargeted = true;
            object lf; if (o.Spawn.TryGetValue("LerpFactor", out lf)) d.LerpFactor = (float)D(lf);
            var upd = o.Updates.GroupBy(u => u.Key).ToDictionary(g => g.Key, g => g.Select(x => x.Value).ToList());
            string kind = o.Def.Kind.ToString();
            bool stopped = false;
            for (int t = o.S; t <= o.E.Value; t++)
            {
                Pose row, prow; if (!rows.TryGetValue(t, out row) || !rows.TryGetValue(t - 1, out prow)) continue;
                List<Dictionary<string, object>> us;
                if (t > o.S && upd.TryGetValue(t, out us))
                    foreach (var u in us)
                    {
                        var tp = V(u, "TargetPosition"); if (tp.HasValue) d.TargetPosition = tp.Value;
                        object x; if (u.TryGetValue("Duration", out x) && x != null) d.Duration = (float)D(x);
                        if (u.TryGetValue("ForcedStop", out x) && x is bool && (bool)x) stopped = true;
                    }
                if (stopped || (o.NextSpawnOnTarget.HasValue && t >= o.NextSpawnOnTarget.Value) || (o.HitRemoval && t >= o.E.Value)) break;
                var before = d.Desired;
                var st = d.Step(row.Ms, prow.P, null);
                var after = d.Desired;
                if (st.Remove && t != o.E.Value) { }
                var step = new Vector2(after.X - before.X, after.Y - before.Y);
                if (t == o.S || V2.Len(step) < 1e-4f) continue;
                var a = prow.P; var b = new Vector2(a.X + step.X, a.Y + step.Y);
                int flags = st.Flags.Active ? st.Flags.CollisionFlags : d.FlagsFor(MotionPhase.Moving).CollisionFlags;
                Dictionary<string, int> A; if (!acc.TryGetValue(kind, out A)) acc[kind] = A = new Dictionary<string, int>();
                Inc(A, "steps"); Inc(A, "movedRadius=" + o.MovedRadius.ToString("R", Inv));
                bool blocked = V2.Dist(row.P, b) > StepTol;
                bool anyHit = false;
                var preds = new Dictionary<string, Vector2>();
                foreach (var rr in respList)
                {
                    bool hit; Vector2 p;
                    float rad = rr.EndsWith("@char") ? o.MovedRadius : rr.EndsWith("0.6") ? 0.6f : rr.EndsWith("0.8") ? 0.8f : rr.EndsWith("+0.2") ? o.Def.ObjectMapRadius + 0.2f : o.Def.ObjectMapRadius;
                    if (rr == "none") { p = b; hit = false; }
                    else if (rr == "hold") { p = a; hit = false; }
                    else p = map.Move(a, b, rad, flags, rr.StartsWith("slide") ? WallResponse.Slide : WallResponse.StopAtWall, out hit);
                    preds[rr] = p; if (rr == "slide@0.6" && hit) anyHit = true;
                }
                if (anyHit) Inc(A, "mapReportsHit(slide@0.6)");
                if (!blocked) { Inc(A, "unblocked"); if (anyHit) Inc(A, "unblockedButMapHit"); }
                else
                {
                    Inc(A, "blocked(actual!=desired)");
                    if (anyHit) Inc(A, "blockedWithMapHit");
                    if (anyHit && examples.Count(x => ((string)x).StartsWith(kind)) < 8 && o.Def.Kind != DisplacementKind.Travel)
                        examples.Add(kind + " " + o.Name + " " + o.Rec + " s" + o.S + " t+" + (t - o.S) + " a(" + F(a) + ") b(" + F(b) + ") actual(" + F(row.P) + ") slide(" + F(preds["slide@0.6"]) + ") stop(" + F(preds["stop@0.6"]) + ") movedActual " + V2.Dist(a, row.P).ToString("F3", Inv) + " desiredStep " + V2.Len(step).ToString("F3", Inv));
                }
                foreach (var kv in preds)
                {
                    if (V2.Dist(kv.Value, row.P) <= StepTol) { Inc(A, "match:" + kv.Key); if (blocked) Inc(A, "blockedMatch:" + kv.Key); }
                }
            }
        }
        var res = acc.ToDictionary(k => k.Key, k => (object)k.Value.OrderBy(x => x.Key).ToDictionary(x => x.Key, x => (object)x.Value));
        res["examples(blocked with map hit)"] = examples;
        return res;
    }
    static string F(Vector2 v) { return v.X.ToString("F3", Inv) + "," + v.Y.ToString("F3", Inv); }

    static void Inc(Dictionary<string, int> d, string k) { int v; d.TryGetValue(k, out v); d[k] = v + 1; }

    // ------------------------------------------------------------------ knockback distance / direction
    static Dictionary<string, object> KnockbackAnalysis(List<Obj> objs)
    {
        var kb = objs.Where(o => o.Def != null && o.Def.Kind == DisplacementKind.Knockback && !o.OwnerMoves && o.Moved != null && o.Moved.ContainsKey(o.S) && V(o.Spawn, "TargetPosition").HasValue).ToList();
        var groups = kb.GroupBy(o => o.Name + "|ability" + Convert.ToString(o.Spawn["AbilityType"], Inv) + "|dur" + Convert.ToString(o.Spawn["Duration"], Inv)).Where(g => g.Count() >= 4).ToList();
        var candidates = new Dictionary<string, List<double>>();
        var dirC = new Dictionary<string, List<double>>();
        var perGroup = new List<object>();
        var corr = new List<double[]>();
        foreach (var g in groups)
        {
            var dist0 = g.Select(o => (double)V2.Dist(V(o.Spawn, "TargetPosition").Value, o.Moved[o.S].P)).ToList();
            double med = Median(dist0);
            var gr = new Dictionary<string, object> { { "group", g.Key }, { "n", g.Count() }, { "medianDistance", Math.Round(med, 3) } };
            var spreads = new Dictionary<string, List<double>>();
            foreach (var o in g)
            {
                var tp = V(o.Spawn, "TargetPosition").Value; var rows = o.Moved;
                var dir = V2.Norm(new Vector2(tp.X - rows[o.S].P.X, tp.Y - rows[o.S].P.Y));
                Action<string, Vector2?> cand = (k, p) =>
                {
                    if (!p.HasValue) return; double v = V2.Dist(tp, p.Value) - med;
                    List<double> l; if (!spreads.TryGetValue(k, out l)) spreads[k] = l = new List<double>(); l.Add(v);
                };
                Pose pm1, pm2, pp1; rows.TryGetValue(o.S - 1, out pm1); rows.TryGetValue(o.S - 2, out pm2); rows.TryGetValue(o.S + 1, out pp1);
                cand("P(spawn)", rows[o.S].P);
                if (pm1 != null) { var stp = new Vector2(rows[o.S].P.X - pm1.P.X, rows[o.S].P.Y - pm1.P.Y); cand("P(spawn)+step(spawn)", new Vector2(rows[o.S].P.X + stp.X, rows[o.S].P.Y + stp.Y)); cand("P(spawn)+2*step(spawn)", new Vector2(rows[o.S].P.X + 2 * stp.X, rows[o.S].P.Y + 2 * stp.Y)); }
                if (pp1 != null) cand("P(spawn+1)", pp1.P); cand("P(spawn-1)", pm1 == null ? (Vector2?)null : pm1.P); cand("P(spawn-2)", pm2 == null ? (Vector2?)null : pm2.P);
                var vel = rows[o.S].Vec("Velocity");
                // velocity component along the push over one tick vs the residual
                if (vel.HasValue && pm1 != null)
                    corr.Add(new double[] { V2.Dist(tp, rows[o.S].P) - med, V2.Dot(vel.Value, dir) * 0.034, V2.Dot(new Vector2(rows[o.S].P.X - pm1.P.X, rows[o.S].P.Y - pm1.P.Y), dir) });
                // direction candidates
                Pose ow, owm1; Vector2? ownerP = null, ownerPm1 = null, aim = null;
                if (o.Owner != null && o.Owner.TryGetValue(o.S, out ow)) { ownerP = ow.P; aim = ow.Vec("AimDirection"); }
                if (o.Owner != null && o.Owner.TryGetValue(o.S - 1, out owm1)) ownerPm1 = owm1.P;
                Action<string, Vector2?> dc = (k, v) =>
                {
                    if (!v.HasValue || V2.Len(v.Value) < 1e-3f) return; var n = V2.Norm(v.Value);
                    double ang = Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(n, dir)))) * 180 / Math.PI;
                    List<double> l; if (!dirC.TryGetValue(k, out l)) dirC[k] = l = new List<double>(); l.Add(Math.Min(ang, 180 - ang) == ang ? ang : ang);
                };
                if (ownerP.HasValue) dc("ownerToTarget(spawn)", new Vector2(rows[o.S].P.X - ownerP.Value.X, rows[o.S].P.Y - ownerP.Value.Y));
                if (ownerPm1.HasValue && pm1 != null) dc("ownerToTarget(spawn-1)", new Vector2(pm1.P.X - ownerPm1.Value.X, pm1.P.Y - ownerPm1.Value.Y));
                dc("ownerAimDirection(spawn)", aim);
                // owner aim at the cast (last change of CastingAbility before spawn): aim 3..15 ticks earlier
                for (int back = 5; back <= 15; back += 5) { Pose oa; if (o.Owner != null && o.Owner.TryGetValue(o.S - back, out oa)) dc("ownerAimDirection(spawn-" + back + ")", oa.Vec("AimDirection")); }
                dc("targetVelocity", vel);
            }
            gr["residualSpread_p10_p50_p90"] = spreads.ToDictionary(k => k.Key, k => (object)new[] { Math.Round(Q(k.Value, .1), 3), Math.Round(Q(k.Value, .5), 3), Math.Round(Q(k.Value, .9), 3) });
            perGroup.Add(gr);
            foreach (var kv in spreads) { List<double> l; if (!candidates.TryGetValue(kv.Key, out l)) candidates[kv.Key] = l = new List<double>(); l.AddRange(kv.Value.Select(Math.Abs)); }
        }
        var res = new Dictionary<string, object>();
        res["groups"] = perGroup;
        res["absResidualByP0Candidate"] = candidates.ToDictionary(k => k.Key, k => (object)Pct(k.Value));
        res["pushAngleByDirectionSource_deg"] = dirC.ToDictionary(k => k.Key, k => (object)Pct(k.Value));
        res["residualCorrelation"] = new Dictionary<string, object> {
            { "n", corr.Count },
            { "withTargetVelocityAlongPush*0.034", Math.Round(Corr(corr.Select(x => x[0]), corr.Select(x => x[1])), 3) },
            { "withSpawnTickStepAlongPush", Math.Round(Corr(corr.Select(x => x[0]), corr.Select(x => x[2])), 3) },
            { "regressionSlope(stepAlongPush)", Math.Round(Slope(corr.Select(x => x[2]), corr.Select(x => x[0])), 3) } };
        return res;
    }

    // ------------------------------------------------------------------ data-mode targets (Dash range/UseMinRange, TravelBuff retarget)
    static Dictionary<string, object> DataModeTargets(List<Obj> objs)
    {
        var acc = new Dictionary<string, Dictionary<string, List<double>>>();
        Action<string, string, double> add = (n, k, v) =>
        {
            Dictionary<string, List<double>> A; if (!acc.TryGetValue(n, out A)) acc[n] = A = new Dictionary<string, List<double>>();
            List<double> l; if (!A.TryGetValue(k, out l)) A[k] = l = new List<double>(); l.Add(v);
        };
        foreach (var o in objs)
        {
            if (o.Def == null || o.Def.Kind == DisplacementKind.Knockback || o.Moved == null || !o.Moved.ContainsKey(o.S)) continue;
            var tpS = V(o.Spawn, "TargetPosition"); if (!tpS.HasValue) continue;
            var rows = o.Moved; var P = rows[o.S].P;
            if (o.Def.Kind == DisplacementKind.Dash)
            {
                // Dash: TargetPosition = P0 + dir * ClampDistance(|cursor - P0|) with dir = the synced target direction; the cursor distance
                // is not on the wire, so UseMinRange is checked as |TP - P0| within [DashMinRange, Range] and Duration = C.Duration * D / Range.
                float Dd = V2.Dist(tpS.Value, P);
                add(o.Name, "distanceMinusRule", o.Def.UseMinRange ? Math.Max(0, Math.Max(o.Def.DashMinRange - Dd, Dd - o.Def.Range)) : Dd - o.Def.Range);
                var dur = D(o.Spawn["Duration"]);
                add(o.Name, "durationErr(exact)", dur - o.Def.DurationFor(o.Def.ClampDistance(Dd)));
                add(o.Name, "durationErr(truncated0.01)", dur - Math.Floor(o.Def.DurationFor(o.Def.ClampDistance(Dd)) * 100 + 1e-4) / 100);
                continue;
            }
            // Travel
            if (o.Def.CalculateTargetOnSpawn)
            {
                float Dd = V2.Dist(tpS.Value, P);
                if (o.Def.MaxRange > 0) add(o.Name, "spawnDistanceOutsideClamp", Math.Max(0, Math.Max(o.Def.MinRange - Dd, Dd - o.Def.MaxRange)));
                else add(o.Name, "hopDistance(MaxRange0)", Dd);
                add(o.Name, "durationErr", D(o.Spawn["Duration"]) - o.Def.DurationFor(o.Def.ClampDistance(Dd)));
                continue;
            }
            // CalculateTargetOnSpawn False: predict the PreWait-end retarget from the raw spawn cursor
            var ms0 = rows[o.S].Ms;
            var start = rows.Values.Where(p => p.Ms - ms0 <= o.Def.PreWaitTime * 1000 + 0.5).Select(p => p.T).Where(t => !o.E.HasValue || t <= o.E.Value).DefaultIfEmpty(o.S).Max();
            var upd = o.Updates.Where(u => u.Key > o.S && V(u.Value, "TargetPosition").HasValue && Math.Abs(u.Key - start) <= 3).Select(u => u).FirstOrDefault();
            if (upd.Value == null) { add(o.Name, "noRetargetUpdate", 1); continue; }
            var tpNew = V(upd.Value, "TargetPosition").Value; var p0 = rows[start].P;
            add(o.Name, "retargetTickMinusMotionStart", upd.Key - start - 1);
            var dA = Displacement.FromState(o.Def, ms0, P, tpS.Value, o.Def.Duration); dA.Retarget(p0, tpS.Value, null);
            add(o.Name, "retargetErr(dirFromSpawnCursor)", V2.Dist(dA.TargetPosition, tpNew));
            Pose ow; Vector2? aim = o.Owner != null && o.Owner.TryGetValue(start, out ow) ? ow.Vec("AimDirection") : null;
            if (aim.HasValue) { var dB = Displacement.FromState(o.Def, ms0, P, tpS.Value, o.Def.Duration); dB.Retarget(p0, tpS.Value, aim); add(o.Name, "retargetErr(dirFromOwnerAim)", V2.Dist(dB.TargetPosition, tpNew)); }
            object du; if (upd.Value.TryGetValue("Duration", out du) && du != null) add(o.Name, "retargetDurationErr", D(du) - o.Def.DurationFor(V2.Dist(tpNew, p0)));
        }
        return acc.ToDictionary(k => k.Key, k => (object)k.Value.ToDictionary(x => x.Key, x => (object)Pct(x.Value.Select(Math.Abs))));
    }

    // ------------------------------------------------------------------ actors and locomotion
    sealed class ActorState
    {
        public int T; public double X, Y; public bool HasPos, Dead; public Dictionary<string, object> S;
        public Vector2 P { get { return V2.Make(X, Y); } }
        public bool B(string k) { object o; return S.TryGetValue(k, out o) && o is bool && (bool)o; }
        public double Num(string k, double def = double.NaN) { object o; return S.TryGetValue(k, out o) && o != null && !(o is object[]) && !(o is bool) && !(o is string) ? D(o) : def; }
        public Vector2 Vec(string k) { object o; return S.TryGetValue(k, out o) && o is object[] ? V2.Make(D(((object[])o)[0]), D(((object[])o)[1])) : new Vector2(0, 0); }
    }
    sealed class ActorChar { public string Id; public int Type; public SortedDictionary<int, ActorState> Rows = new SortedDictionary<int, ActorState>(); }
    sealed class ActorRec { public string Map; public Dictionary<string, ActorChar> Chars = new Dictionary<string, ActorChar>(); }

    static Dictionary<string, ActorRec> LoadActors(JavaScriptSerializer js, string dir)
    {
        var res = new Dictionary<string, ActorRec>();
        if (!Directory.Exists(dir)) { Out.WriteLine("actors dir missing: " + dir + " (locomotion replay skipped)"); return res; }
        foreach (var f in Directory.GetFiles(dir, "*.actors.json"))
        {
            var d = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(f));
            var rec = new ActorRec { Map = (string)d["map"] };
            foreach (var kv in (Dictionary<string, object>)d["actors"])
            {
                var a = (Dictionary<string, object>)kv.Value;
                var ch = new ActorChar { Id = kv.Key, Type = Convert.ToInt32(a["type"]) };
                var st = new Dictionary<string, object>();
                foreach (object[] h in (object[])a["history"])
                {
                    int t = Convert.ToInt32(h[0]);
                    st = new Dictionary<string, object>(st);
                    foreach (var fk in (Dictionary<string, object>)h[1]) st[fk.Key] = fk.Value;
                    var s = new ActorState { T = t, S = st };
                    object x, y; if (st.TryGetValue("x", out x) && st.TryGetValue("y", out y) && x != null) { s.HasPos = true; s.X = D(x); s.Y = D(y); }
                    s.Dead = s.B("IsDead");
                    ch.Rows[t] = s;
                }
                rec.Chars[kv.Key] = ch;
            }
            res[Path.GetFileName(f).Replace(".actors.json", "")] = rec;
            Out.WriteLine("actors " + Path.GetFileName(f) + " chars " + rec.Chars.Count);
        }
        return res;
    }

    const int DummyType = 402645651;

    static Dictionary<string, object> LocomotionReplay(Dictionary<string, ActorRec> actors, Dictionary<string, MovementMap> maps, RetailCatalog cat)
    {
        var res = new Dictionary<string, object>();
        if (actors.Count == 0) { res["skipped"] = "no actor histories"; return res; }
        var blends = new[] { VelocityBlend.NetAcceleration, VelocityBlend.MoveTowards, VelocityBlend.AccelerateThenFriction };
        var byBlend = new Dictionary<string, object>();
        foreach (var bl in blends)
        {
            Locomotion.Blend = bl;
            byBlend[bl.ToString()] = LocomotionPass(actors, maps, bl == VelocityBlend.AccelerateThenFriction ? res : null);
        }
        Locomotion.Blend = VelocityBlend.AccelerateThenFriction;
        res["byVelocityBlend"] = byBlend;
        return res;
    }

    static string Cls(Vector2 v0, Vector2 i0, Vector2 i1, float speed)
    {
        float il = V2.Len(i1), vl = V2.Len(v0);
        if (il < 1e-3f) return vl > 0.05f ? "decel" : "rest";
        if (vl < 0.05f) return "accelFromRest";
        if (V2.Dist(i0, i1) > 0.02f) return "turn";
        return Math.Abs(vl - speed) < 0.05f ? "steady" : "accel";
    }

    static Dictionary<string, object> LocomotionPass(Dictionary<string, ActorRec> actors, Dictionary<string, MovementMap> maps, Dictionary<string, object> extra)
    {
        var posErr = new Dictionary<string, List<double>>(); var velErr = new Dictionary<string, List<double>>();
        var frictionTab = new Dictionary<string, int>(); var decelMeasured = new List<double>();
        var closed = new Dictionary<int, List<double>>();
        int ticks = 0, wallTicks = 0, wallMatch = 0, castTicks = 0;
        var friction20By = new Dictionary<string, int>();
        foreach (var rk in actors)
        {
            MovementMap map; if (!maps.TryGetValue(rk.Value.Map, out map)) continue;
            foreach (var ch in rk.Value.Chars.Values)
            {
                if (ch.Type == DummyType) continue;
                var rows = ch.Rows.Values.ToList();
                int runLen = 0; Locomotion run = null; int runStart = 0;
                for (int i = 1; i < rows.Count; i++)
                {
                    var a = rows[i - 1]; var b = rows[i];
                    bool eligible = b.T - a.T == 1 && a.HasPos && b.HasPos && !a.Dead && !b.Dead;
                    foreach (var k in new[] { "IsTravelling", "IsMovementControlled", "IsMovementImpaired", "IsStunned" }) if (a.B(k) || b.B(k)) eligible = false;
                    bool casting = a.B("IsCasting") || b.B("IsCasting") || a.B("IsPostCasting") || b.B("IsPostCasting");
                    float dLct = (float)(b.Num("LastCommandTime", 0) - a.Num("LastCommandTime", 0));
                    if (dLct < 0 || dLct > 0.2f) eligible = false;
                    if (!eligible) { runLen = 0; run = null; continue; }
                    if (casting) { castTicks++; runLen = 0; run = null; continue; }
                    ticks++;
                    float speed = (float)b.Num("MovementSpeed", 3.75), fric = (float)b.Num("Friction", 30), acc = (float)b.Num("Acceleration", 150);
                    var v0 = a.Vec("Velocity"); var i1 = b.Vec("InputDirection"); var i0 = a.Vec("InputDirection");
                    float crad; if (!ChampRadius.TryGetValue(ch.Type, out crad)) crad = 0.6f;
                    var loc = new Locomotion { Radius = UseChampionRadius ? crad : 0.6f, Position = a.P, Velocity = v0, MovementSpeed = speed, Friction = fric, Acceleration = acc, CollisionFlags = (int?)EnumValOrNull(b.S, "CollisionFlags") ?? 87 };
                    int n = Locomotion.CommandsFor(dLct);
                    bool hit = false;
                    for (int c = 0; c < n; c++) { loc.Execute(new MoveCommand(i1, dLct / n, (float)a.Num("LastCommandTime", 0) + dLct * (c + 1) / n), map); hit |= loc.LastHitWall; }
                    string cls = Cls(v0, i0, i1, speed);
                    double pe = V2.Dist(loc.Position, b.P), ve = V2.Dist(loc.Velocity, b.Vec("Velocity"));
                    AddL(posErr, cls, pe); AddL(posErr, "all", pe); AddL(velErr, cls, ve); AddL(velErr, "all", ve);
                    if (hit) { wallTicks++; if (pe <= StepTol) wallMatch++; AddL(posErr, "mapHit", pe); }
                    if (extra != null && cls == "decel" && dLct > 0.02f && n == 1)
                    {
                        double dec = (V2.Len(v0) - V2.Len(b.Vec("Velocity"))) / dLct;
                        if (V2.Len(b.Vec("Velocity")) > 0.01) // not clamped at zero
                        {
                            decelMeasured.Add(dec);
                            string m = Math.Abs(dec - fric) < 2 ? "matchesSyncedFriction" : Math.Abs(dec - (fric == 30 ? 20 : 30)) < 2 ? "matchesOtherValue" : "neither";
                            Inc(frictionTab, "synced" + fric + ":" + m);
                        }
                    }
                    if (extra != null && fric == 20) Inc(friction20By, "type" + ch.Type);
                    // closed loop: carry the simulated state across consecutive eligible ticks
                    if (run == null) { run = new Locomotion { Radius = loc.Radius, Position = a.P, Velocity = v0 }; runStart = a.T; runLen = 0; }
                    run.MovementSpeed = speed; run.Friction = fric; run.Acceleration = acc; run.CollisionFlags = loc.CollisionFlags;
                    for (int c = 0; c < n; c++) run.Execute(new MoveCommand(i1, dLct / n, 0), map);
                    runLen++;
                    if (runLen == 10 || runLen == 30 || runLen == 90) AddL2(closed, runLen, V2.Dist(run.Position, b.P));
                }
            }
        }
        var res = new Dictionary<string, object>();
        res["ticks"] = ticks; res["castingTicksExcluded"] = castTicks;
        res["positionError_openLoop_byClass"] = posErr.ToDictionary(k => k.Key, k => (object)Pct(k.Value));
        res["positionPass(<=0.02)_byClass"] = posErr.ToDictionary(k => k.Key, k => (object)(Math.Round(k.Value.Count(x => x <= StepTol) / (double)k.Value.Count, 4)));
        res["velocityError_byClass"] = velErr.ToDictionary(k => k.Key, k => (object)Pct(k.Value));
        res["velocityPass(<=0.05)_byClass"] = velErr.ToDictionary(k => k.Key, k => (object)(Math.Round(k.Value.Count(x => x <= 0.05) / (double)k.Value.Count, 4)));
        res["mapHitTicks"] = wallTicks; res["mapHitTicksMatched(<=0.02)"] = wallMatch;
        res["closedLoopDrift_afterNTicks"] = closed.ToDictionary(k => k.Key.ToString(Inv), k => (object)Pct(k.Value));
        if (extra != null)
        {
            extra["frictionVsDecel"] = frictionTab.OrderBy(k => k.Key).ToDictionary(k => k.Key, k => (object)k.Value);
            extra["decelerationMeasured"] = Pct(decelMeasured);
            extra["friction20TicksByChampionType"] = friction20By.OrderByDescending(k => k.Value).ToDictionary(k => k.Key, k => (object)k.Value);
            extra["frictionContext"] = FrictionContext(actors);
        }
        return res;
    }

    /// <summary>What is true on the ticks where Friction switches to 20 vs back to 30 (states changed on the same tick).</summary>
    static Dictionary<string, object> FrictionContext(Dictionary<string, ActorRec> actors)
    {
        var to20 = new Dictionary<string, int>(); var to30 = new Dictionary<string, int>(); int n20 = 0, n30 = 0;
        var during = new Dictionary<string, int[]>();
        foreach (var rec in actors.Values)
            foreach (var ch in rec.Chars.Values)
            {
                if (ch.Type == DummyType) continue;
                ActorState prev = null;
                foreach (var s in ch.Rows.Values)
                {
                    double f = s.Num("Friction", double.NaN);
                    if (prev != null)
                    {
                        double pf = prev.Num("Friction", double.NaN);
                        if (!double.IsNaN(f) && f != pf)
                        {
                            var tab = f == 20 ? to20 : to30; if (f == 20) n20++; else n30++;
                            foreach (var kv in s.S) { object pv; prev.S.TryGetValue(kv.Key, out pv); if (!Equals(Convert.ToString(pv, Inv), Convert.ToString(kv.Value, Inv)) && kv.Key != "x" && kv.Key != "y" && kv.Key != "LastCommandTime" && kv.Key != "Friction" && !kv.Key.StartsWith("Aim")) Inc(tab, kv.Key + "=" + Convert.ToString(kv.Value is object[] ? "[..]" : kv.Value, Inv)); }
                        }
                        foreach (var k in new[] { "IsCasting", "IsPostCasting", "IsMovementImpaired", "IsInterrupted", "IsStunned", "IsRotationImpaired", "IsDead" })
                        {
                            int[] c; if (!during.TryGetValue(k, out c)) during[k] = c = new int[4];
                            if (f == 20) { c[0]++; if (s.B(k)) c[1]++; } else if (f == 30) { c[2]++; if (s.B(k)) c[3]++; }
                        }
                    }
                    prev = s;
                }
            }
        return new Dictionary<string, object> {
            { "switchesTo20", n20 }, { "switchesTo30", n30 },
            { "statesChangedWithSwitchTo20_top", to20.OrderByDescending(k => k.Value).Take(12).ToDictionary(k => k.Key, k => (object)k.Value) },
            { "statesChangedWithSwitchTo30_top", to30.OrderByDescending(k => k.Value).Take(12).ToDictionary(k => k.Key, k => (object)k.Value) },
            { "shareTrue_whileFriction20_vs_30", during.ToDictionary(k => k.Key, k => (object)new[] { Math.Round(k.Value[1] / Math.Max(1.0, k.Value[0]), 3), Math.Round(k.Value[3] / Math.Max(1.0, k.Value[2]), 3) }) } };
    }

    static int? EnumValOrNull(Dictionary<string, object> s, string k) { object o; return s.TryGetValue(k, out o) && o != null ? EnumVal(o) : null; }
    static void AddL(Dictionary<string, List<double>> d, string k, double v) { List<double> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<double>(); l.Add(v); }
    static void AddL2(Dictionary<int, List<double>> d, int k, double v) { List<double> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<double>(); l.Add(v); }

    // ------------------------------------------------------------------ stats + json
    static double Q(List<double> v, double q) { if (v.Count == 0) return double.NaN; var s = v.OrderBy(x => x).ToList(); return s[Math.Min(s.Count - 1, Math.Max(0, (int)Math.Ceiling(q * s.Count) - 1))]; }
    static double Median(List<double> v) { return Q(v, 0.5); }
    static Dictionary<string, object> Pct(IEnumerable<double> values)
    {
        var s = values.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList();
        if (s.Count == 0) return new Dictionary<string, object> { { "n", 0 } };
        Func<double, double> q = p => Math.Round(s[Math.Min(s.Count - 1, Math.Max(0, (int)Math.Ceiling(p * s.Count) - 1))], 4);
        return new Dictionary<string, object> { { "n", s.Count }, { "p50", q(.5) }, { "p75", q(.75) }, { "p90", q(.9) }, { "p99", q(.99) }, { "max", q(1) } };
    }
    static double Corr(IEnumerable<double> a, IEnumerable<double> b)
    {
        var x = a.ToArray(); var y = b.ToArray(); if (x.Length < 3) return double.NaN;
        double mx = x.Average(), my = y.Average(), sxy = 0, sx = 0, sy = 0;
        for (int i = 0; i < x.Length; i++) { sxy += (x[i] - mx) * (y[i] - my); sx += (x[i] - mx) * (x[i] - mx); sy += (y[i] - my) * (y[i] - my); }
        return sx > 0 && sy > 0 ? sxy / Math.Sqrt(sx * sy) : double.NaN;
    }
    static double Slope(IEnumerable<double> a, IEnumerable<double> b)
    {
        var x = a.ToArray(); var y = b.ToArray(); if (x.Length < 3) return double.NaN;
        double mx = x.Average(), my = y.Average(), sxy = 0, sx = 0;
        for (int i = 0; i < x.Length; i++) { sxy += (x[i] - mx) * (y[i] - my); sx += (x[i] - mx) * (x[i] - mx); }
        return sx > 0 ? sxy / sx : double.NaN;
    }

    static string Json(object o, int indent)
    {
        var sb = new StringBuilder(); Write(sb, o, indent); return sb.ToString();
    }
    static void Write(StringBuilder sb, object o, int ind)
    {
        string nl = ind >= 0 ? "\n" + new string(' ', ind + 1) : "", end = ind >= 0 ? "\n" + new string(' ', ind) : "";
        int next = ind >= 0 ? ind + 1 : -1;
        if (o == null) { sb.Append("null"); return; }
        if (o is string) { sb.Append('"').Append(((string)o).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n")).Append('"'); return; }
        if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
        if (o is double || o is float) { double d = Convert.ToDouble(o); sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", Inv)); return; }
        if (o is int || o is long) { sb.Append(Convert.ToString(o, Inv)); return; }
        if (o is decimal) { sb.Append(Convert.ToDouble(o).ToString("R", Inv)); return; }
        var dict = o as System.Collections.IDictionary;
        if (dict != null)
        {
            sb.Append('{'); bool first = true;
            foreach (System.Collections.DictionaryEntry kv in dict)
            {
                if (kv.Key is string && ((string)kv.Key).StartsWith("_")) continue;
                if (!first) sb.Append(','); first = false; sb.Append(nl);
                Write(sb, Convert.ToString(kv.Key, Inv), next); sb.Append(ind >= 0 ? ": " : ":"); Write(sb, kv.Value, next);
            }
            sb.Append(first ? "" : end).Append('}'); return;
        }
        var list = o as System.Collections.IEnumerable;
        if (list != null)
        {
            bool simple = true; foreach (var x in list) if (x is System.Collections.IDictionary || (x is System.Collections.IEnumerable && !(x is string))) { simple = false; break; }
            sb.Append('['); bool first = true;
            foreach (var x in list) { if (!first) sb.Append(simple ? ", " : ","); first = false; if (!simple) sb.Append(nl); Write(sb, x, next); }
            sb.Append(first || simple ? "" : end).Append(']'); return;
        }
        sb.Append('"').Append(Convert.ToString(o, Inv)).Append('"');
    }
}
