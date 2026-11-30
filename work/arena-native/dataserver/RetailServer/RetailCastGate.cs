// RetailCastGate.exe [timelines.tsv.gz] [report.json] [gameRoot] [actorsDir]
// Reruns the cast gate's v410 casts (Cast/Harness/CastGate.cs extraction, compiled into this exe by build_retailserver.ps1 as
// `partial class RetailCastGate`) through RetailCastAuthority (the retail AbilityStateSystem, IsServer branches), side by side with
// DataHost.Cast.AbilitySystem (the library, CastGate main model), and replays recorded walking commands through RetailWalkAuthority
// vs DataHost.Movement.Locomotion. Report: outputs/Data host - retail cast gate.json.
//
// Retail feed per owner tick t (same recorded data the library gets): game clock = world ms(t)/1000, dt = ms(t)-ms(t-1), Character.Latency
// (constant: every v410 recording shows 66-67 ms, specs/feel.md; the field is owner-only and not in the timelines), Character.Energy =
// recorded energy at t-1 (the value entering the tick; the release subtracts the cost), IsDead. Presses: the recorded ability is forced
// (ability index of its type) at the first IsCasting tick, seeded (a retail #WX rejection is logged and the cast starts anyway), as the
// library gate does. Instant casts (no flagged windup) are pressed on their release tick.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Cast;
using DataHost.Components;
using DataHost.Movement;
using DataHost.RetailServer;
using MathCore;

static partial class RetailCastGate
{
    static int Main(string[] args)
    {
        string root = args.Length > 2 ? args[2] : @"D:\Steam\steamapps\common\Battlerite";
        RetailHost.InstallResolver(root);
        try { return Run(args, root); }
        catch (Exception e) { DataHost.Oracle.RetailWorld.Out.WriteLine("FAIL " + DataHost.Oracle.RetailWorld.Unwrap(e)); if (host != null) foreach (var x in host.RecentErrors(5)) DataHost.Oracle.RetailWorld.Out.WriteLine("  retail log " + x); return 1; }
    }

    static RetailHost host;
    static HashSet<string> baseline;
    static readonly TextWriter Out = DataHost.Oracle.RetailWorld.Out;
    static float retailLatency = 0.0667f;
    static Func<Owner, float> latOf = o => retailLatency;
    /// <summary>Causal Latency tracker (as the library gate's main mode): each cast uses 33.35 ms x the compensation observed on the owner's previous
    /// unconstrained cast (idle >= 3, CT > 0.1), starting from the per-owner value.</summary>
    static bool retailTracker = false;
    static bool interruptOnControlledEdge = false;
    static readonly Dictionary<string, List<double>> perfCast = new Dictionary<string, List<double>>();
    static readonly Dictionary<string, List<double>> errPerStep = new Dictionary<string, List<double>>();

    static int Run(string[] args, string root)
    {
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        string data = args.Length > 0 && args[0] != "-" ? args[0] : Path.GetFullPath(Path.Combine(exeDir, @"..\Cast\data\v410_cast_timelines.tsv.gz"));
        string report = args.Length > 1 && args[1] != "-" ? args[1] : Path.GetFullPath(Path.Combine(exeDir, @"..\..\..\..\outputs\Data host - retail cast gate.json"));
        string actorsDir = args.Length > 3 && args[3] != "-" ? args[3] : Path.Combine(Path.GetTempPath(), @"movement-tracks\actors");
        var clock = Stopwatch.StartNew();
        var cat = RetailCatalog.Load(root); lib = new AbilityLibrary(cat);
        host = RetailHost.Create(root);
        baseline = host.Snapshot();
        Out.WriteLine("retail host up in " + clock.ElapsedMilliseconds + " ms (IsServer patched copy)");
        var recs = Load(data);
        var owners = new List<KeyValuePair<Owner, List<Cast>>>();
        foreach (var r in recs) foreach (var o in r.Owners) { RetailType ct; if (!cat.TryGet(o.Champ, out ct)) continue; owners.Add(new KeyValuePair<Owner, List<Cast>>(o, Casts(r, o))); }
        { var lim = Environment.GetEnvironmentVariable("RCG_OWNERS"); if (lim != null) owners = owners.Take(int.Parse(lim)).ToList(); }
        var all = owners.SelectMany(x => x.Value).ToList();
        Out.WriteLine("casts " + all.Count + " released " + all.Count(c => c.Released));

        // ---- library (CastGate main: per-owner fitted latency, causal tracker, press by slot)
        var fitted = new Dictionary<Owner, int>();
        foreach (var kv in owners)
        {
            var res = kv.Value.Where(c => c.Released && !c.Instant && c.Idle >= 3 && c.A.CastTime > 0.1 && c.R - (c.F - 1) - c.A.CastTicksRaw >= -4)
                .GroupBy(c => c.A.CastTicksRaw - (c.R - (c.F - 1))).OrderByDescending(g => g.Count()).FirstOrDefault();
            fitted[kv.Key] = res == null ? 2 : Math.Max(0, Math.Min(4, res.Key));
        }
        latencyMode = "tracker"; useMs = true; feedHits = true;
        var libPerf = new Dictionary<string, List<double>>();
        foreach (var kv in owners)
        {
            var sw = Stopwatch.StartNew(); Simulate(kv.Key, kv.Value, () => new CastModel(), fitted[kv.Key], true); sw.Stop();
            int ticks = Math.Max(1, kv.Value.Count == 0 ? 1 : kv.Value.Max(c => c.RecEnd > 0 ? c.RecEnd : c.R) + 40 - kv.Value.Min(c => c.Instant ? c.R : c.Press) + 2);
            Add(libPerf, ChampName(cat, kv.Key.Champ), sw.Elapsed.TotalMilliseconds * 1000 / ticks);
        }
        var libMain = Score("library", all); var libAtt = Score("library", all.Where(c => !c.Unattributed).ToList());
        var libPerAbility = PerAbility(all);
        var libPerChamp = PerChampion(cat, owners);
        var libCast = all.ToDictionary(c => c, c => new int[] { c.CompR, c.CompEnd });
        Out.WriteLine("library: release exact " + Pct(libMain.WindupExact, libMain.Windup) + "% post exact " + Pct(libMain.PostExact, libMain.Casts) + "% energy " + Pct(libMain.EnergyExact, libMain.EnergyCasts) + "%");

        // ---- retail authority
        var retailRuns = new Dictionary<string, object>();
        RunStats retMain = null, retAtt = null; Dictionary<string, object> retPerAbility = null, retPerChamp = null, retDiag = null;
        // Character.Latency per owner: only the recorder's own Latency is on the wire (66-67 ms); the others are inferred from the same per-owner
        // windup compensation the library gate fits (c ticks -> Latency = c * 33.35 ms; c = 2 -> 0.0667 s). Negative entries = constants.
        var ownerLat = owners.ToDictionary(kv => kv.Key, kv => 0.03335f * fitted[kv.Key]);
        latOf = o => retailLatency >= 0 ? retailLatency : ownerLat[o];
        foreach (var lat in new[] { -1f, 0.0667f, 0.05f, 0.08f, 0f })
        {
            retailLatency = lat;
            foreach (var kv in owners) SimulateRetail(kv.Key, kv.Value, cat);
            var s = Score("retail", all);
            Out.WriteLine("retail Latency " + lat + ": release exact " + Pct(s.WindupExact, s.Windup) + "% post exact " + Pct(s.PostExact, s.Casts) + "% energy " + Pct(s.EnergyExact, s.EnergyCasts) + "%  (" + clock.ElapsedMilliseconds + " ms)");
            if (lat < 0)
            {
                retMain = s; retAtt = Score("retail", all.Where(c => !c.Unattributed).ToList()); retPerAbility = PerAbility(all); retPerChamp = PerChampion(cat, owners);
                retDiag = Diagnose(all, libCast);
            }
            else retailRuns["Latency " + lat.ToString("0.####", Inv) + " s for every owner"] = Brief(s);
        }
        retailLatency = -1; retailTracker = true;
        foreach (var kv in owners) SimulateRetail(kv.Key, kv.Value, cat);
        { var s = Score("retail", all); retailRuns["per-owner Latency + causal tracker (library main mode)"] = Brief(s); Out.WriteLine("retail tracker: release exact " + Pct(s.WindupExact, s.Windup) + "% post " + Pct(s.PostExact, s.Casts)); }
        retailTracker = false;
        // oracle bound: best constant Latency per owner on a 10 ms grid
        {
            var best = owners.ToDictionary(kv => kv.Key, kv => -1); var bestLat = owners.ToDictionary(kv => kv.Key, kv => 0f);
            for (int g = 0; g <= 6; g++)
            {
                retailLatency = g * 0.02f;
                foreach (var kv in owners) { SimulateRetail(kv.Key, kv.Value, cat); int ex = kv.Value.Count(c => c.Released && !c.Instant && c.Press > 0 && c.CompR == c.R); if (ex > best[kv.Key]) { best[kv.Key] = ex; bestLat[kv.Key] = retailLatency; } }
            }
            retailLatency = -1; latOf = o => bestLat[o];
            foreach (var kv in owners) SimulateRetail(kv.Key, kv.Value, cat);
            var s = Score("retail", all); var b = Brief(s); b["latencyPerOwner_s"] = bestLat.GroupBy(x => x.Value).OrderBy(x => x.Key).ToDictionary(x => x.Key.ToString("0.00", Inv), x => (object)x.Count());
            retailRuns["oracle: best Latency per owner (20 ms grid 0..0.12 s, upper bound)"] = b;
            Out.WriteLine("retail oracle latency: release exact " + Pct(s.WindupExact, s.Windup));
            latOf = o => retailLatency >= 0 ? retailLatency : ownerLat[o];
        }
        retailLatency = -1; interruptOnControlledEdge = true; perfCast.Clear(); errPerStep.Clear();
        foreach (var kv in owners) SimulateRetail(kv.Key, kv.Value, cat);
        { var s = Score("retail", all); retailRuns["per-owner Latency + interrupt on IsMovementControlled rising edge"] = Brief(s); }
        interruptOnControlledEdge = false; retailLatency = -1;
        // rerun the chosen configuration last so per-cast results in the samples refer to it (and to time it cleanly)
        perfCast.Clear(); errPerStep.Clear();
        foreach (var kv in owners) SimulateRetail(kv.Key, kv.Value, cat);

        // ---- walking
        Out.WriteLine("walking ...");
        var walk = Environment.GetEnvironmentVariable("RCG_NOWALK") != null ? new Dictionary<string, object> { { "skipped", "RCG_NOWALK" } } : WalkGate(cat, root, actorsDir);

        // ---- report
        var rep = new Dictionary<string, object>();
        rep["scope"] = "RetailCastAuthority (retail #f.#mY / #f.#JY AbilityStateSystem, IsServer branches, patched private MergedUnity) vs DataHost.Cast.AbilitySystem on the cast gate's v410 casts (" +
            string.Join(", ", recs.Select(r => r.Name)) + "); RetailWalkAuthority (#vNb.#E7b::#Ot server path) vs DataHost.Movement.Locomotion on recorded walking commands.";
        rep["generated"] = DateTime.Now.ToString("s", Inv);
        rep["castsTotal"] = all.Count; rep["released"] = all.Count(c => c.Released); rep["attributedReleases"] = all.Count(c => c.Released && !c.Unattributed);
        rep["instantSeeded"] = all.Count(c => c.Instant); rep["recordedInterruptedWindups"] = all.Count(c => !c.Released);
        rep["retailFeed"] = "per owner tick: game clock = world ms/1000, dt = world ms delta, Character.Latency per owner = 33.35 ms x the windup compensation ticks the library gate fits per owner (2 ticks -> 0.0667 s, the value every recorder shows: 66-67 ms; the field is owner-only so other heroes' Latency is not recorded), Energy = recorded value entering the tick, IsDead; press = recorded ability forced at the first IsCasting tick (seeded; instants at the release tick). Client input frames are not used here: the timelines carry no #Xd cast counter/aim and the recorder's frames cover one hero per recording.";
        rep["headline"] = new Dictionary<string, object> {
            { "releaseExactPct_retail", Pct(retMain.WindupExact, retMain.Windup) }, { "releaseExactPct_library", Pct(libMain.WindupExact, libMain.Windup) },
            { "postEndExactPct_retail", Pct(retMain.PostExact, retMain.Casts) }, { "postEndExactPct_library", Pct(libMain.PostExact, libMain.Casts) },
            { "energyExactPct_retail", Pct(retMain.EnergyExact, retMain.EnergyCasts) }, { "energyExactPct_library", Pct(libMain.EnergyExact, libMain.EnergyCasts) },
            { "seededChargeViolations_retail", Get(retMain.Rejects, "charges") }, { "seededChargeViolations_library", Get(libMain.Rejects, "charges") },
            { "seededGcdViolations_retail", Get(retMain.Rejects, "gcd") }, { "seededGcdViolations_library", Get(libMain.Rejects, "gcd") },
            { "seededCooldownViolations_retail", Get(retMain.Rejects, "cooldown") }, { "seededCooldownViolations_library", Get(libMain.Rejects, "cooldown") },
            { "passPct_retail", Pct(retMain.Pass, retMain.Casts) }, { "passPct_library", Pct(libMain.Pass, libMain.Casts) },
            { "timingAndFieldsPassPct_retail", Pct(retMain.TickPass, retMain.Casts) }, { "timingAndFieldsPassPct_library", Pct(libMain.TickPass, libMain.Casts) } };
        rep["retail"] = SummaryDict(retMain); rep["library"] = SummaryDict(libMain);
        rep["retailAttributedReleasesOnly"] = SummaryDict(retAtt); rep["libraryAttributedReleasesOnly"] = SummaryDict(libAtt);
        rep["retailVariants"] = retailRuns; rep["retailDiagnostics"] = retDiag;
        rep["perChampion"] = retPerChamp.Keys.OrderBy(x => x).ToDictionary(k => k, k => (object)new Dictionary<string, object> { { "retail", retPerChamp[k] }, { "library", libPerChamp.ContainsKey(k) ? libPerChamp[k] : null } });
        rep["perAbility"] = retPerAbility.Keys.ToDictionary(k => k, k => (object)new Dictionary<string, object> { { "retail", retPerAbility[k] }, { "library", libPerAbility.ContainsKey(k) ? libPerAbility[k] : null } });
        rep["performance"] = new Dictionary<string, object> {
            { "note", "microseconds per champion per server tick. Retail: RetailCastAuthority.Step (states in, #WX/#ZX intake, #JY.Update, fields out; compiled delegates, no reflection per call) measured inside the authority; library: whole AbilitySystem replay loop of the owner divided by its ticks. Walk: RetailWalkAuthority.Execute per command vs Locomotion.Execute (in walking)." },
            { "retailCastStepMicros_perChampion", perfCast.ToDictionary(k => k.Key, k => (object)Stat(k.Value)) },
            { "libraryCastStepMicros_perChampion", libPerf.ToDictionary(k => k.Key, k => (object)Stat(k.Value)) },
            { "retailLogErrorsPerStep_perChampion (each captures Environment.StackTrace)", errPerStep.ToDictionary(k => k.Key, k => (object)Stat(k.Value)) },
            { "retailCastStepMicros_all", Stat(perfCast.Values.SelectMany(x => x).ToList()) }, { "libraryCastStepMicros_all", Stat(libPerf.Values.SelectMany(x => x).ToList()) } };
        rep["walking"] = walk;
        rep["mismatchSamples_retail"] = all.Where(c => c.Released && c.Press > 0 && (c.CompR != c.R || c.CompEnd != c.RecEnd)).Take(80).Select(c =>
            c.O.Key + " " + c.A.Name + " CT " + c.A.CastTime + " press " + c.Press + " R " + c.R + "/" + (c.CompR == int.MinValue ? "none" : c.CompR.ToString()) + " end " + c.RecEnd + "/" + (c.CompEnd == int.MinValue ? "none" : c.CompEnd.ToString()) +
            " lib " + libCast[c][0] + "/" + libCast[c][1] + " idle " + c.Idle + (c.Instant ? " instant" : "") + (c.Reject != null ? " viol " + c.Reject : "")).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(report));
        File.WriteAllText(report, Indent(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(rep)), new UTF8Encoding(false));
        Out.WriteLine("wrote " + report + " in " + clock.ElapsedMilliseconds + " ms");
        return 0;
    }

    static Dictionary<string, object> SummaryDict(RunStats s)
    {
        Func<Dictionary<int, int>, Dictionary<string, object>> h = d => d.OrderBy(x => x.Key).ToDictionary(x => x.Key.ToString(), x => (object)x.Value);
        return new Dictionary<string, object> {
            { "castsReleased", s.Casts }, { "passPct", Pct(s.Pass, s.Casts) }, { "timingAndFieldsPassPct", Pct(s.TickPass, s.Casts) }, { "windupCasts", s.Windup },
            { "releaseExactPct", Pct(s.WindupExact, s.Windup) }, { "postEndExactPct", Pct(s.PostExact, s.Casts) }, { "energyCasts", s.EnergyCasts }, { "energyExactPct", Pct(s.EnergyExact, s.EnergyCasts) },
            { "castCountPlusOnePct", Pct(s.CountOk, s.CountN) }, { "componentInterruptedReleasedCasts", s.FalseInterrupts }, { "recordedInterrupts", s.InterruptCasts },
            { "recordedInterruptsReproducedWithin1Tick", s.InterruptHit }, { "seededRuleViolations", s.Rejects.ToDictionary(x => x.Key, x => (object)x.Value) },
            { "classes", s.Classes.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => (object)x.Value) }, { "releaseResidualTicks", h(s.RelRes) },
            { "postEndResidualTicksWhenReleaseExact", h(s.PostRes) }, { "clockResidualCentis", h(s.ClockRes) } };
    }
    /// <summary>Pretty-print compact JSON (JavaScriptSerializer output).</summary>
    static string Indent(string json)
    {
        var sb = new StringBuilder(); int d = 0; bool q = false;
        for (int i = 0; i < json.Length; i++)
        {
            char ch = json[i];
            if (q) { sb.Append(ch); if (ch == '\\') sb.Append(json[++i]); else if (ch == '"') q = false; continue; }
            switch (ch)
            {
                case '"': q = true; sb.Append(ch); break;
                case '{': case '[': sb.Append(ch).Append('\n').Append(' ', ++d * 2); break;
                case '}': case ']': sb.Append('\n').Append(' ', --d * 2).Append(ch); break;
                case ',': sb.Append(ch).Append('\n').Append(' ', d * 2); break;
                case ':': sb.Append(": "); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }
    static string ChampName(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }
    static void Add(Dictionary<string, List<double>> d, string k, double v) { List<double> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<double>(); l.Add(v); }
    static int Get(Dictionary<string, int> d, string k) { int v; return d.TryGetValue(k, out v) ? v : 0; }
    static Dictionary<string, double> Stat(List<double> v)
    {
        if (v.Count == 0) return new Dictionary<string, double> { { "n", 0 } };
        var s = v.OrderBy(x => x).ToList();
        return new Dictionary<string, double> { { "n", s.Count }, { "mean", Math.Round(s.Average(), 2) }, { "p50", Math.Round(s[s.Count / 2], 2) }, { "p95", Math.Round(s[Math.Min(s.Count - 1, (int)(s.Count * 0.95))], 2) } };
    }
    static Dictionary<string, object> Brief(RunStats s)
    {
        return new Dictionary<string, object> { { "releaseExactPct", Pct(s.WindupExact, s.Windup) }, { "postEndExactPct", Pct(s.PostExact, s.Casts) }, { "energyExactPct", Pct(s.EnergyExact, s.EnergyCasts) },
            { "recordedInterruptsReproducedWithin1Tick", s.InterruptHit + "/" + s.InterruptCasts }, { "releasedCastsInterrupted", s.FalseInterrupts }, { "releaseResidual", s.RelRes.OrderBy(x => x.Key).ToDictionary(x => x.Key.ToString(), x => (object)x.Value) } };
    }
    static Dictionary<string, object> PerAbility(List<Cast> all)
    {
        var d = new Dictionary<string, object>();
        foreach (var g in all.Where(c => c.Released && c.Press > 0).GroupBy(c => c.A.Name).OrderByDescending(g => g.Count()))
        {
            var s = Score(g.Key, g.ToList());
            d[g.Key] = new Dictionary<string, object> { { "n", s.Casts }, { "releaseExactPct", Pct(s.WindupExact, s.Windup) }, { "postEndExactPct", Pct(s.PostExact, s.Casts) }, { "energyExactPct", Pct(s.EnergyExact, s.EnergyCasts) },
                { "violations", s.Rejects.ToDictionary(x => x.Key, x => (object)x.Value) }, { "releaseResidual", s.RelRes.OrderBy(x => x.Key).ToDictionary(x => x.Key.ToString(), x => (object)x.Value) } };
        }
        return d;
    }
    static Dictionary<string, object> PerChampion(RetailCatalog cat, List<KeyValuePair<Owner, List<Cast>>> owners)
    {
        var d = new Dictionary<string, object>();
        foreach (var g in owners.GroupBy(o => ChampName(cat, o.Key.Champ)))
        {
            var s = Score(g.Key, g.SelectMany(x => x.Value).ToList());
            d[g.Key] = new Dictionary<string, object> { { "casts", s.Casts }, { "releaseExactPct", Pct(s.WindupExact, s.Windup) }, { "postEndExactPct", Pct(s.PostExact, s.Casts) }, { "energyExactPct", Pct(s.EnergyExact, s.EnergyCasts) } };
        }
        return d;
    }
    /// <summary>Where retail and library disagree on the release tick, which one matches the recording.</summary>
    static Dictionary<string, object> Diagnose(List<Cast> all, Dictionary<Cast, int[]> lib0)
    {
        int both = 0, retOnly = 0, libOnly = 0, neither = 0; var retOnlyAb = new Dictionary<string, int>(); var libOnlyAb = new Dictionary<string, int>();
        var notInTables = new Dictionary<string, int>();
        foreach (var c in all.Where(c => c.Released && !c.Instant && c.Press > 0))
        {
            bool r = c.CompR == c.R, l = lib0[c][0] == c.R;
            if (r && l) both++; else if (r) { retOnly++; Inc(retOnlyAb, c.A.Name); } else if (l) { libOnly++; Inc(libOnlyAb, c.A.Name); } else neither++;
            if (c.Reject == "noRetailAbility") Inc(notInTables, c.A.Name);
        }
        var instRes = new Dictionary<int, int>();
        foreach (var c in all.Where(c => c.Instant && c.Released)) Inc(instRes, c.CompR == int.MinValue ? 999 : Math.Max(-9, Math.Min(9, c.CompR - c.R)));
        return new Dictionary<string, object> { { "windupReleaseExact_both", both }, { "retailOnly", retOnly }, { "libraryOnly", libOnly }, { "neither", neither },
            { "retailOnlyByAbility", retOnlyAb.OrderByDescending(x => x.Value).Take(25).ToDictionary(x => x.Key, x => (object)x.Value) },
            { "libraryOnlyByAbility", libOnlyAb.OrderByDescending(x => x.Value).Take(25).ToDictionary(x => x.Key, x => (object)x.Value) },
            { "abilitiesMissingFromRetailTables", notInTables.ToDictionary(x => x.Key, x => (object)x.Value) },
            { "instantCastsReleaseResidual(pressed on the recorded release tick)", instRes.OrderBy(x => x.Key).ToDictionary(x => x.Key.ToString(), x => (object)x.Value) } };
    }

    // ---------------- retail replay of one owner ----------------
    static void SimulateRetail(Owner o, List<Cast> casts, RetailCatalog cat)
    {
        foreach (var c in casts) { c.CompR = int.MinValue; c.CompEnd = int.MinValue; c.TickMismatch = c.ClockMismatch = c.Ticks = 0; c.ClockResiduals.Clear(); c.Reject = null; c.CompInterrupted = false; c.ChainPred = null; c.CompEnergyDelta = null; }
        if (casts.Count == 0) return;
        var ch = host.AddChampion(ChampName(cat, o.Champ), 1, 0, 0, lib);
        var auth = ch.Cast; auth.LatencySeconds = latOf(o);
        float trackL = auth.LatencySeconds;
        var byPress = new Dictionary<int, Cast>();
        foreach (var c in casts.Where(c => !c.Instant)) byPress[c.Press] = c;
        var instants = casts.Where(c => c.Instant).GroupBy(c => c.R).ToDictionary(g => g.Key, g => g.First());
        int startTick = Math.Max(o.T0 + 1, casts.Min(c => c.Instant ? c.R : c.Press) - 2);
        int endTick = Math.Min(o.T1, casts.Max(c => c.RecEnd > 0 ? c.RecEnd : c.R) + 40);
        var fields = new Dictionary<int, CastFields>();
        var active = new Dictionary<int, Cast>(); Cast cur = null; int ev0 = 0; bool prevCtl = false;
        long t0 = Stopwatch.GetTimestamp(); int steps = 0;
        int err0 = host.ErrorCount;
        for (int t = startTick; t <= endTick; t++)
        {
            var rt = o.At(t); var rp = o.At(t - 1);
            Cast c;
            if (retailTracker && byPress.TryGetValue(t, out c)) { auth.LatencySeconds = trackL; if (Unconstrained(c)) trackL = 0.03335f * ObservedC(c); }
            if (byPress.TryGetValue(t, out c) || instants.TryGetValue(t, out c)) { auth.Press(0, t, 0, 0, false, c.A.TypeId, true); if (c.Instant) c.Press = t; active[t] = c; }
            if (interruptOnControlledEdge && rt != null) { if (rt.Controlled && !prevCtl) auth.Interrupt(t, "controlled"); prevCtl = rt.Controlled; }
            var f = new StatusFlags { Dead = rt != null && rt.Dead, Energy = rp != null ? rp.Energy : double.NaN, WorldMs = rt != null ? rt.Ms : -1 };
            float dt = rt != null && rp != null && rt.Ms > 0 && rp.Ms > 0 && rt.Ms > rp.Ms ? (rt.Ms - rp.Ms) / 1000f : 1f / 30f;
            fields[t] = auth.Step(t, f, dt); steps++;
            for (; ev0 < auth.Events.Count; ev0++)
            {
                var e = auth.Events[ev0];
                if (e.Kind == CastEventKind.Rejected) { Cast cc; if (active.TryGetValue(e.Tick, out cc) || byPress.TryGetValue(e.Tick, out cc) || instants.TryGetValue(e.Tick, out cc)) cc.Reject = e.Reason != null && e.Reason.StartsWith("seeded:") ? e.Reason.Substring(7) : e.Reason; continue; }
                if (e.Kind == CastEventKind.Started) { active.TryGetValue(e.Tick, out cur); continue; }
                if (cur == null) continue;
                if (e.Kind == CastEventKind.Released) { if (cur.CompR == int.MinValue) { cur.CompR = e.Tick; cur.CompEnergyDelta = e.EnergyDelta; } }
                if (e.Kind == CastEventKind.PostEnded || e.Kind == CastEventKind.Interrupted) { if (cur.CompEnd == int.MinValue) cur.CompEnd = e.Tick; if (e.Kind == CastEventKind.Interrupted && cur.CompR == int.MinValue) cur.CompInterrupted = true; }
            }
        }
        Add(perfCast, ch.TypeName, auth.MicrosPerStep);
        Add(errPerStep, ch.TypeName, (host.ErrorCount - err0) / (double)Math.Max(1, steps));
        host.FreeAllExcept(baseline);
        Compare(o, casts, fields);
    }

    /// <summary>Per-cast field comparison (the second half of CastGate.Simulate, unchanged).</summary>
    static void Compare(Owner o, List<Cast> casts, Dictionary<int, CastFields> fields)
    {
        var sortedPress = casts.Select(x => x.Press).OrderBy(x => x).ToList();
        foreach (var c in casts)
        {
            if (c.Press <= 0) continue;
            int next = sortedPress.FirstOrDefault(p => p > c.Press); if (next == 0) next = int.MaxValue;
            int recEnd = c.RecEnd > 0 ? c.RecEnd : (c.R >= 0 ? RecEndFromRelease(o, c) : c.Press);
            if (c.Instant) c.RecEnd = recEnd;
            int to = Math.Min(Math.Max(recEnd, c.CompEnd == int.MinValue ? recEnd : c.CompEnd), next - 1);
            int count0 = o.At(c.Press - 1) != null ? o.At(c.Press - 1).Count : -1;
            int ccount0 = fields.ContainsKey(c.Press - 1) ? fields[c.Press - 1].AbilityCastCount : 0;
            for (int t = c.Press; t <= to; t++)
            {
                var r = o.At(t); CastFields f; if (r == null || !fields.TryGetValue(t, out f)) continue;
                c.Ticks++;
                bool boolOk = r.IsCasting == f.IsCasting && r.IsPost == f.IsPostCasting && r.CAIsCasting == f.CastingAbilityIsCasting && r.CAIsPost == f.CastingAbilityIsPostCasting
                    && (r.IsCasting ? r.CAType == f.CastingAbilityType : f.CastingAbilityType == 0 || !f.IsCasting);
                bool cntOk = count0 < 0 || r.Count < 0 || (r.Count - count0) == (f.AbilityCastCount - ccount0);
                if (!boolOk || !cntOk) c.TickMismatch++;
                if (boolOk)
                {
                    double rc = r.CAIsCasting ? r.Clock : r.CAIsPost ? r.PostClock : 0, fc = f.CastingAbilityIsCasting ? f.CastingAbilityCastTime : f.CastingAbilityIsPostCasting ? f.CastingAbilityPostCastTime : 0;
                    if (r.IsCasting) { int res = (int)Math.Round((fc - rc) * 100); c.ClockResiduals.Add(res); if (Math.Abs(res) > 1) c.ClockMismatch++; }
                }
            }
            if (c.R >= 0)
            {
                var a = o.At(c.R - 1); var b = o.At(c.R);
                c.RecEnergyDelta = a != null && b != null && !double.IsNaN(a.Energy) && !double.IsNaN(b.Energy) ? b.Energy - a.Energy : (double?)null;
                c.CountDelta = a != null && b != null && a.Count >= 0 && b.Count >= 0 ? b.Count - a.Count : (int?)null;
            }
        }
    }

    // ---------------- walking ----------------
    sealed class ARow { public int T; public bool HasPos, Dead; public Vector2 P; public Dictionary<string, object> S; }
    static double Dbl(object o) { return Convert.ToDouble(o, Inv); }
    static bool B(ARow r, string k) { object o; return r.S.TryGetValue(k, out o) && o is bool && (bool)o; }
    static double Num(ARow r, string k, double d) { object o; return r.S.TryGetValue(k, out o) && o != null && !(o is object[]) && !(o is bool) && !(o is string) ? Dbl(o) : d; }
    static Vector2 Vec(ARow r, string k) { object o; return r.S.TryGetValue(k, out o) && o is object[] ? V2.Make(Dbl(((object[])o)[0]), Dbl(((object[])o)[1])) : new Vector2(0, 0); }

    static Dictionary<string, object> WalkGate(RetailCatalog cat, string root, string dir)
    {
        var res = new Dictionary<string, object>();
        if (!Directory.Exists(dir)) { res["skipped"] = "no actor histories in " + dir + " (specs/tools/movement/run_movement_tracks.ps1)"; return res; }
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        var radius = new Dictionary<int, float>();
        foreach (var t in cat.Types) { RetailState rs; if (t.IsCharacterPath && t.TryState("MapCollisionRadius", out rs)) { try { radius[t.Id] = (float)rs.DefaultFloat; } catch (FormatException) { } } }
        var errR = new Dictionary<string, List<double>>(); var errL = new Dictionary<string, List<double>>(); var velR = new Dictionary<string, List<double>>(); var velL = new Dictionary<string, List<double>>(); var errR3 = new Dictionary<string, List<double>>(); var errL3 = new Dictionary<string, List<double>>(); var errLX = new Dictionary<string, List<double>>(); var velR3 = new Dictionary<string, List<double>>(); var velL3 = new Dictionary<string, List<double>>();
        var rl = new List<double>(); int ticks = 0, overspeedTicks = 0;
        var perfWalkR = new List<double>(); double locoTicks = 0; long locoSw = 0;
        foreach (var f in Directory.GetFiles(dir, "*.actors.json"))
        {
            var d = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(f));
            string guid = (string)d["map"];
            host.W.LoadMap(root, guid);
            var mm = new MovementMap(root, guid); var probe = new MapGeometry(root, guid);
            var chars = new List<KeyValuePair<int, List<ARow>>>();
            var pts = new List<Vector2>();
            foreach (var kv in (Dictionary<string, object>)d["actors"])
            {
                var a = (Dictionary<string, object>)kv.Value; int type = Convert.ToInt32(a["type"]);
                var rows = new List<ARow>(); var st = new Dictionary<string, object>();
                foreach (object[] hh in (object[])a["history"])
                {
                    st = new Dictionary<string, object>(st); foreach (var fk in (Dictionary<string, object>)hh[1]) st[fk.Key] = fk.Value;
                    var r = new ARow { T = Convert.ToInt32(hh[0]), S = st }; object x, y;
                    if (st.TryGetValue("x", out x) && st.TryGetValue("y", out y) && x != null) { r.HasPos = true; r.P = V2.Make(Dbl(x), Dbl(y)); }
                    r.Dead = B(r, "IsDead"); rows.Add(r);
                    if (r.HasPos && !r.Dead) pts.Add(r.P);
                }
                if (type != 402645651) chars.Add(new KeyValuePair<int, List<ARow>>(type, rows));
            }
            foreach (int gid in probe.PolygonsContaining(pts.Where((p, i) => i % 7 == 0), MapGeometry.SpawnBlock)) mm.DisableGeometry(gid);
            foreach (var chv in chars)
            {
                RetailType ct; if (!cat.TryGet(chv.Key, out ct)) continue;
                RetailChampion rc;
                try { rc = host.AddChampion(ct.Name, 1, 0, 0, lib); } catch { continue; }
                var walk = rc.Walk; float crad; if (!radius.TryGetValue(chv.Key, out crad)) crad = 0.6f;
                var rows = chv.Value;
                for (int i = 1; i < rows.Count; i++)
                {
                    var a = rows[i - 1]; var b = rows[i];
                    bool ok = b.T - a.T == 1 && a.HasPos && b.HasPos && !a.Dead && !b.Dead;
                    foreach (var k in new[] { "IsTravelling", "IsMovementControlled", "IsStunned" }) if (B(a, k) || B(b, k)) ok = false;
                    bool casting = B(a, "IsCasting") || B(b, "IsCasting") || B(a, "IsPostCasting") || B(b, "IsPostCasting");
                    bool impaired = B(a, "IsMovementImpaired") || B(b, "IsMovementImpaired");
                    float dLct = (float)(Num(b, "LastCommandTime", 0) - Num(a, "LastCommandTime", 0));
                    if (dLct < 0 || dLct > 0.2f || casting) ok = false;
                    if (impaired && !(B(a, "IsMovementImpaired") && B(b, "IsMovementImpaired"))) ok = false;   // CC edge ticks: timing within the tick unknown
                    if (!ok) continue;
                    ticks++;
                    float speed = (float)Num(b, "MovementSpeed", 3.75), fric = (float)Num(b, "Friction", 30), acc = (float)Num(b, "Acceleration", 150);
                    var v0 = Vec(a, "Velocity"); var i1 = Vec(b, "InputDirection"); var i0 = Vec(a, "InputDirection");
                    int n = Locomotion.CommandsFor(dLct); float lct0 = (float)Num(a, "LastCommandTime", 0);
                    // retail
                    walk.SetPose(a.P, v0); walk.MovementSpeed = speed; walk.Friction = fric; walk.Acceleration = acc; walk.Impaired = impaired;
                    for (int k = 0; k < n; k++) walk.Execute(new MoveCommand(i1, dLct / n, lct0 + dLct * (k + 1) / n));
                    // library
                    long s0 = Stopwatch.GetTimestamp();
                    var loc = new Locomotion { Radius = crad, Position = a.P, Velocity = v0, MovementSpeed = speed, Friction = fric, Acceleration = acc, Impaired = impaired, CollisionFlags = (int?)EnumVal(b, "CollisionFlags") ?? 87 };
                    bool hit = false;
                    for (int k = 0; k < n; k++) { loc.Execute(new MoveCommand(i1, dLct / n, lct0 + dLct * (k + 1) / n), mm); hit |= loc.LastHitWall; }
                    locoSw += Stopwatch.GetTimestamp() - s0; locoTicks += n;
                    string cls = impaired ? "impaired" : Cls(v0, i0, i1, speed);
                    if (V2.Len(v0) > speed + 0.05f && !impaired) { cls = "overspeed"; overspeedTicks++; }
                    foreach (var key in new[] { cls, "all", hit ? "mapHit" : null })
                    {
                        if (key == null) continue;
                        AddL(errR, key, V2.Dist(walk.Position, b.P)); AddL(errL, key, V2.Dist(loc.Position, b.P));
                        AddL(velR, key, V2.Dist(walk.Velocity, Vec(b, "Velocity"))); AddL(velL, key, V2.Dist(loc.Velocity, Vec(b, "Velocity")));
                    }
                    rl.Add(V2.Dist(walk.Position, loc.Position));
                    // variant: 3 commands per tick (retail v410 clients send ~10 ms frames, specs/feel.md); library also with OverspeedEpsilon 0 (bit-exact rule)
                    int n3 = n * 3;
                    walk.SetPose(a.P, v0);
                    for (int k = 0; k < n3; k++) walk.Execute(new MoveCommand(i1, dLct / n3, lct0 + dLct * (k + 1) / n3));
                    var loc3 = new Locomotion { Radius = crad, Position = a.P, Velocity = v0, MovementSpeed = speed, Friction = fric, Acceleration = acc, Impaired = impaired, CollisionFlags = loc.CollisionFlags };
                    for (int k = 0; k < n3; k++) loc3.Execute(new MoveCommand(i1, dLct / n3, lct0 + dLct * (k + 1) / n3), mm);
                    float epsKeep = Locomotion.OverspeedEpsilon; Locomotion.OverspeedEpsilon = 0;
                    var locX = new Locomotion { Radius = crad, Position = a.P, Velocity = v0, MovementSpeed = speed, Friction = fric, Acceleration = acc, Impaired = impaired, CollisionFlags = loc.CollisionFlags };
                    for (int k = 0; k < n; k++) locX.Execute(new MoveCommand(i1, dLct / n, lct0 + dLct * (k + 1) / n), mm);
                    Locomotion.OverspeedEpsilon = epsKeep;
                    foreach (var key in new[] { cls, "all" }) { AddL(errR3, key, V2.Dist(walk.Position, b.P)); AddL(errL3, key, V2.Dist(loc3.Position, b.P)); AddL(errLX, key, V2.Dist(locX.Position, b.P)); AddL(velR3, key, V2.Dist(walk.Velocity, Vec(b, "Velocity"))); AddL(velL3, key, V2.Dist(loc3.Velocity, Vec(b, "Velocity"))); }
                }
                if (walk.Commands > 0) perfWalkR.Add(walk.MicrosPerCommand);
            }
            host.FreeAllExcept(baseline);
            Out.WriteLine("  walk " + Path.GetFileName(f) + " ticks so far " + ticks);
        }
        Func<Dictionary<string, List<double>>, double, Dictionary<string, object>> pass = (m, tol) => m.ToDictionary(k => k.Key, k => (object)Math.Round(k.Value.Count(x => x <= tol) / (double)Math.Max(1, k.Value.Count), 4));
        res["method"] = "Actor histories (movement gate input): every walking tick (no cast/post-cast, travel, control, stun, death; IsMovementImpaired only when held on both ticks) replayed open loop from the recorded pose and Velocity with the tick's ΔLastCommandTime split into ~33 ms commands carrying the recorded InputDirection (as MovementGate.LocomotionPass); MovementSpeed/Friction/Acceleration from the wire. Retail = RetailWalkAuthority (#E7b::#Ot server path, retail map + slide solver, SpawnBlock off); library = Locomotion (retail #y7b velocity rule since this change) with MovementMap.";
        res["ticks"] = ticks; res["overspeedTicks"] = overspeedTicks;
        res["positionPass(<=0.02)_retail"] = pass(errR, 0.02); res["positionPass(<=0.02)_library"] = pass(errL, 0.02);
        res["velocityPass(<=0.05)_retail"] = pass(velR, 0.05); res["velocityPass(<=0.05)_library"] = pass(velL, 0.05);
        res["positionError_retail"] = errR.ToDictionary(k => k.Key, k => (object)Stat(k.Value)); res["positionError_library"] = errL.ToDictionary(k => k.Key, k => (object)Stat(k.Value));
        res["retailVsLibraryPosition"] = Stat(rl);
        res["variant_3commandsPerTick"] = new Dictionary<string, object> { { "positionPass(<=0.02)_retail", pass(errR3, 0.02) }, { "positionPass(<=0.02)_library", pass(errL3, 0.02) }, { "velocityPass(<=0.05)_retail", pass(velR3, 0.05) }, { "velocityPass(<=0.05)_library", pass(velL3, 0.05) } };
        res["variant_libraryOverspeedEpsilon0_1commandPerTick_positionPass(<=0.02)"] = pass(errLX, 0.02);
        res["retailVsLibraryPosition<=1mm"] = Math.Round(rl.Count(x => x <= 0.001) / (double)Math.Max(1, rl.Count), 4);
        res["performance_microsPerCommand"] = new Dictionary<string, object> { { "retail", Stat(perfWalkR) }, { "library", Math.Round(locoSw * 1e6 / Stopwatch.Frequency / Math.Max(1, locoTicks), 3) } };
        res["note"] = "Body push: other champions are separate RetailChampions placed only when stepped, so the retail dynamic-collision push is not exercised here (open-loop single-actor replay, as the library gate).";
        return res;
    }
    static int? EnumVal(ARow r, string k)
    {
        object o; if (!r.S.TryGetValue(k, out o) || o == null) return null;
        if (o is int || o is long || o is double || o is decimal) return Convert.ToInt32(o, Inv);
        var dd = o as Dictionary<string, object>; object v; if (dd != null && dd.TryGetValue("value", out v)) return Convert.ToInt32(v, Inv);
        return null;
    }
    static string Cls(Vector2 v0, Vector2 i0, Vector2 i1, float speed)
    {
        float il = V2.Len(i1), vl = V2.Len(v0);
        if (il < 1e-3f) return vl > 0.05f ? "decel" : "rest";
        if (vl < 0.05f) return "accelFromRest";
        if (V2.Dist(i0, i1) > 0.02f) return "turn";
        return Math.Abs(vl - speed) < 0.05f ? "steady" : "accel";
    }
    static void AddL(Dictionary<string, List<double>> d, string k, double v) { List<double> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<double>(); l.Add(v); }
}
