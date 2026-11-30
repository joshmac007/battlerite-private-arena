// ExactCastGate.exe [gameRoot|-] [timelines.tsv.gz|-] [out.json|-]
// Copy of the main run of Cast/Harness/CastGate.cs (best model, per-owner fitted latency, causal tracker, chain prediction) with
// an exact pass. Per released cast five checks as the raw gate classifies them: release tick (windup casts), post-cast end,
// per-tick cast fields (+AbilityCastCount), clock (CastingAbilityCastTime within 0.01), energy delta; plus recorded interrupts.
// Quantized inputs of this gate: the Energy fed per tick (wire precision from NetworkStructure, truncated) and the recorded values
// the checks compare against (CastingAbilityCastTime 0.01, Energy). Exact pass:
//   - the owner is re-simulated with the fed Energy raised inside its interval (offset u in [0, quantum) for every tick:
//     u = center, top, and random offsets); a failing check that passes in any of these runs is noise;
//   - energy delta: recorded delta of two truncated values admits (delta - q, delta + q); noise when the predicted delta lies inside;
//   - clock: both sides sit on the 0.01 grid (the component truncates like the wire), so the raw +-1 centi tolerance already covers
//     the quantum; a larger residual is real.
// World-clock ms, ticks, status bools and ability ids are exact. The per-cast latency compensation is a hidden (non-wire) input:
// it never makes a failure noise, but real release/post failures are annotated with whether the oracle latency (the cast's own
// observed value) reproduces them. Writes the "Cast" section of outputs/Data host - exact gates.json.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DataHost;
using DataHost.Cast;
using DataHost.Exact;

static class ExactCastGate {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    sealed class Tick {
        public bool IsCasting, IsPost, CAIsCasting, CAIsPost, Impaired, Controlled, Travelling, Dead, Has;
        public int CAType; public double Clock, PostClock, Energy = double.NaN; public int Count = -1; public long Ms;
    }
    sealed class Owner {
        public string Rec; public int Ent, Gen, Champ; public int T0, T1; public Tick[] Ticks;
        public Tick At(int t) { return t >= T0 && t <= T1 ? Ticks[t - T0] : null; }
        public string Key { get { return Rec.Substring(0, 13) + ":" + Ent + "/" + Gen; } }
    }
    sealed class Release { public int Tick, Ability, CastObject; }
    sealed class Rec { public string Name; public Dictionary<int, long> Ms = new Dictionary<int, long>(); public List<Owner> Owners = new List<Owner>(); public Dictionary<string, List<Release>> Rel = new Dictionary<string, List<Release>>(); }
    sealed class Cast {
        public Owner O; public AbilityDef A; public int Press; public int F = -1; public int R = -1; public int RecEnd = -1; public bool Instant, Released, Unattributed;
        public int Idle;
        public int CompR = int.MinValue, CompEnd = int.MinValue; public int TickMismatch, ClockMismatch, Ticks;
        public bool CompInterrupted; public string Reject; public double? RecEnergyDelta, CompEnergyDelta; public int? CountDelta;
        public List<int> ClockResiduals = new List<int>();
        public string ChainPred;
    }
    /// <summary>Per-cast check outcomes of one simulation run.</summary>
    sealed class Res { public bool? Release, Post, Fields, Clock, Energy, Interrupt; public int Rr, Pr; public double EnergyErr; }

    static Dictionary<int, int> wire = new Dictionary<int, int>();
    static string latencyMode = "tracker";
    static double energyOffset;              // exact pass: offset added to every fed Energy (inside the wire interval)
    static int ObservedC(Cast c) { return c.A.CastTicksRaw - (c.R - (c.F - 1)); }
    static bool Unconstrained(Cast c) { return c.Released && !c.Instant && c.Idle >= 3 && c.A.CastTime > 0.1 && c.F > 0 && ObservedC(c) >= 0 && ObservedC(c) <= 4; }
    static AbilityLibrary lib;
    static TextWriter Out;

    static List<Rec> Load(string path) {
        var recs = new List<Rec>(); Rec cur = null;
        var deltas = new Dictionary<string, SortedDictionary<int, string[]>>(); var champ = new Dictionary<string, int[]>();
        Action flush = () => {
            if (cur == null) return;
            foreach (var kv in deltas) {
                var c = champ[kv.Key]; var ticks = kv.Value;
                var o = new Owner { Rec = cur.Name, Ent = c[0], Gen = c[1], Champ = c[2], T0 = ticks.Keys.First(), T1 = ticks.Keys.Last() };
                o.Ticks = new Tick[o.T1 - o.T0 + 1];
                var st = new Tick();
                for (int t = o.T0; t <= o.T1; t++) {
                    var n = new Tick { IsCasting = st.IsCasting, IsPost = st.IsPost, CAIsCasting = st.CAIsCasting, CAIsPost = st.CAIsPost, Impaired = st.Impaired, Controlled = st.Controlled,
                        Travelling = st.Travelling, Dead = st.Dead, CAType = st.CAType, Clock = st.Clock, PostClock = st.PostClock, Energy = st.Energy, Count = st.Count };
                    string[] kvs; if (ticks.TryGetValue(t, out kvs)) { n.Has = true; foreach (var e in kvs) Apply(n, e); }
                    long ms; n.Ms = cur.Ms.TryGetValue(t, out ms) ? ms : -1;
                    o.Ticks[t - o.T0] = n; st = n;
                }
                cur.Owners.Add(o);
            }
            deltas.Clear(); champ.Clear();
        };
        using (var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress))
        using (var r = new StreamReader(gz, Encoding.UTF8)) {
            string line;
            while ((line = r.ReadLine()) != null) {
                var p = line.Split('\t');
                switch (p[0]) {
                    case "W": wire[int.Parse(p[1])] = int.Parse(p[2]); break;
                    case "REC": flush(); cur = new Rec { Name = p[1] }; recs.Add(cur); break;
                    case "T": cur.Ms[int.Parse(p[1])] = long.Parse(p[2]); break;
                    case "E": {
                        string key = p[2] + "/" + p[3];
                        SortedDictionary<int, string[]> d; if (!deltas.TryGetValue(key, out d)) { deltas[key] = d = new SortedDictionary<int, string[]>(); champ[key] = new[] { int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]) }; }
                        d[int.Parse(p[1])] = p[5].Split('\x1f'); break;
                    }
                    case "R": {
                        string key = p[2] + "/" + p[3]; List<Release> l; if (!cur.Rel.TryGetValue(key, out l)) cur.Rel[key] = l = new List<Release>();
                        l.Add(new Release { Tick = int.Parse(p[1]), Ability = int.Parse(p[5]), CastObject = int.Parse(p[6]) }); break;
                    }
                }
            }
        }
        flush();
        return recs;
    }
    static void Apply(Tick n, string kv) {
        int i = kv.IndexOf('='); var k = kv.Substring(0, i); var v = kv.Substring(i + 1);
        switch (k) {
            case "IsCasting": n.IsCasting = v == "True"; break;
            case "IsPostCasting": n.IsPost = v == "True"; break;
            case "CastingAbilityIsCasting": n.CAIsCasting = v == "True"; break;
            case "CastingAbilityIsPostCasting": n.CAIsPost = v == "True"; break;
            case "CastingAbilityType": { int w = int.Parse(v); int id; n.CAType = w == 0 ? 0 : wire.TryGetValue(w, out id) ? id : -w; break; }
            case "CastingAbilityCastTime": n.Clock = double.Parse(v, Inv); break;
            case "CastingAbilityPostCastTime": n.PostClock = double.Parse(v, Inv); break;
            case "AbilityCastCount": n.Count = int.Parse(v); break;
            case "Energy": n.Energy = double.Parse(v, Inv); break;
            case "IsMovementImpaired": n.Impaired = v == "True"; break;
            case "IsMovementControlled": n.Controlled = v == "True"; break;
            case "IsTravelling": n.Travelling = v == "True"; break;
            case "IsDead": n.Dead = v == "True"; break;
        }
    }

    static List<Cast> Casts(Rec rec, Owner o) {
        var list = new List<Cast>();
        List<Release> rels; rec.Rel.TryGetValue(o.Ent + "/" + o.Gen, out rels); rels = rels ?? new List<Release>();
        var starts = new List<int>();
        for (int t = o.T0 + 1; t <= o.T1; t++) {
            var a = o.At(t); var b = o.At(t - 1);
            if (a.IsCasting && a.CAIsCasting && a.CAType != 0 && (!b.CAIsCasting || !b.IsCasting || b.CAType != a.CAType || b.Clock > a.Clock + 1e-9)) starts.Add(t);
        }
        var used = new HashSet<int>();
        foreach (var r in rels.OrderBy(x => x.Tick)) {
            var A = lib.Get(r.Ability); if (A == null) continue;
            var c = new Cast { O = o, A = A, R = r.Tick, Released = true };
            int n = 0;
            while (true) { var t = o.At(r.Tick - 1 - n); if (t == null || !(t.IsCasting && t.CAIsCasting && t.CAType == r.Ability) || n > 80) break; n++; if (starts.Contains(r.Tick - n)) break; }
            if (n > 0 && starts.Contains(r.Tick - n)) { c.F = r.Tick - n; c.Press = c.F; used.Add(c.F); }
            else c.Instant = true;
            list.Add(c);
        }
        foreach (var f in starts) {
            if (used.Contains(f)) continue;
            var A = lib.Get(o.At(f).CAType); if (A == null) continue;
            int t = f; while (o.At(t + 1) != null && o.At(t + 1).CAIsCasting && o.At(t + 1).CAType == A.TypeId && t - f < 90) t++;
            var e = o.At(t + 1);
            var c = new Cast { O = o, A = A, F = f, Press = f };
            if (e != null && e.CAIsPost && e.CAType == A.TypeId) { c.Released = true; c.Unattributed = true; c.R = t + 1; }
            list.Add(c);
        }
        list.Sort((x, y) => (x.Instant ? x.R : x.Press).CompareTo(y.Instant ? y.R : y.Press));
        foreach (var c in list) {
            if (c.F < 0) continue;
            int t = c.F; while (o.At(t + 1) != null && o.At(t + 1).IsCasting && o.At(t + 1).CAType == c.A.TypeId && !(t + 1 > c.F && o.At(t + 1).CAIsCasting && !o.At(t).CAIsCasting && o.At(t).CAType == c.A.TypeId && o.At(t).CAIsPost) && t - c.F < 200) t++;
            c.RecEnd = t + 1;
            int idle = 0; while (o.At(c.F - 1 - idle) != null && !o.At(c.F - 1 - idle).IsCasting && idle < 300) idle++;
            c.Idle = idle;
        }
        return list;
    }

    static StatusFlags Flags(Tick t) {
        return new StatusFlags { MovementImpaired = t.Impaired, MovementControlled = t.Controlled, Dead = t.Dead, Energy = double.IsNaN(t.Energy) ? t.Energy : t.Energy + energyOffset, WorldMs = t.Ms };
    }

    static void Simulate(Owner o, List<Cast> casts, int? latency) {
        var m = new CastModel(); if (latency.HasValue) m.LatencyCompTicks = latency.Value;
        var sys = AbilitySystem.ForCharacter(lib, o.Champ, m);
        var byPress = new Dictionary<int, Cast>();
        foreach (var c in casts) { c.CompR = int.MinValue; c.CompEnd = int.MinValue; c.TickMismatch = c.ClockMismatch = c.Ticks = 0; c.ClockResiduals.Clear(); c.Reject = null; c.CompInterrupted = false; c.ChainPred = null; }
        var order = casts.Where(c => !c.Instant).ToList();
        var instants = casts.Where(c => c.Instant).ToList();
        var startTick = Math.Max(o.T0 + 1, casts.Count == 0 ? o.T0 : casts.Min(c => (c.Instant ? c.R : c.Press)) - 2);
        var endTick = Math.Min(o.T1, casts.Count == 0 ? o.T0 : casts.Max(c => c.RecEnd > 0 ? c.RecEnd : c.R) + 40);
        var fields = new Dictionary<int, CastFields>();
        int instIdx = 0; instants.Sort((a, b) => a.R.CompareTo(b.R));
        foreach (var c in order) byPress[c.Press] = c;
        var active = new Dictionary<int, Cast>();
        int ev0 = 0;
        Cast curCast = null; int trackC = latency ?? 2;
        double prevEnergy = double.NaN;
        for (int t = startTick; t <= endTick; t++) {
            var rt = o.At(t);
            if (rt != null && !double.IsNaN(rt.Energy)) { if (!double.IsNaN(prevEnergy) && rt.Energy > prevEnergy + 0.5) sys.NotifyHit(0, t, 1); prevEnergy = rt.Energy; }
            Cast c;
            if (byPress.TryGetValue(t, out c)) {
                if (latency.HasValue && latencyMode == "tracker") { m.LatencyCompTicks = trackC; if (Unconstrained(c)) trackC = ObservedC(c); }
                if (latency.HasValue && latencyMode == "oracle" && Unconstrained(c)) m.LatencyCompTicks = ObservedC(c);
                var slot = sys.ResolveSlot(c.A.TypeId);
                if (sys.Charged != null) sys.SetChargedReady(t, c.A == sys.Charged.Ability);
                if (slot != null && IsChainMember(slot, c.A)) { var pred = sys.Resolve(slot, t, false); c.ChainPred = pred == null ? "-" : pred.Name; }
                sys.Press(slot != null ? slot.Index : 0, t, 0, 0, false, c.A.TypeId, true); active[t] = c;
            }
            while (instIdx < instants.Count && instants[instIdx].R - 3 <= t) {
                var ic = instants[instIdx];
                int T = sys.WindupTicks(ic.A, t - 1, false);
                if (t - 1 + T == ic.R || t == ic.R) { var slot = sys.ResolveSlot(ic.A.TypeId); sys.Press(slot != null ? slot.Index : 0, t, 0, 0, false, ic.A.TypeId, true); ic.Press = t; active[t] = ic; instIdx++; }
                else break;
            }
            var f = sys.Step(t, Flags(rt));
            fields[t] = f;
            for (; ev0 < sys.Events.Count; ev0++) {
                var e = sys.Events[ev0];
                if (e.Kind == CastEventKind.Started) { active.TryGetValue(e.Tick, out curCast); }
                if (curCast == null) continue;
                if (e.Kind == CastEventKind.Rejected && e.Reason != null && e.Reason.StartsWith("seeded:")) { var cc = active.ContainsKey(e.Tick) ? active[e.Tick] : null; if (cc != null) cc.Reject = e.Reason.Substring(7); }
                if (e.Kind == CastEventKind.Released) { curCast.CompR = e.Tick; curCast.CompEnergyDelta = e.EnergyDelta; }
                if (e.Kind == CastEventKind.PostEnded || e.Kind == CastEventKind.Interrupted) { if (curCast.CompEnd == int.MinValue) curCast.CompEnd = e.Tick; if (e.Kind == CastEventKind.Interrupted) curCast.CompInterrupted = true; }
            }
        }
        var sortedPress = casts.Select(x => x.Press).OrderBy(x => x).ToList();
        foreach (var c in casts) {
            if (c.Press <= 0) continue;
            int next = sortedPress.FirstOrDefault(p => p > c.Press); if (next == 0) next = int.MaxValue;
            int recEnd = c.RecEnd > 0 ? c.RecEnd : (c.R >= 0 ? RecEndFromRelease(o, c) : c.Press);
            if (c.Instant) c.RecEnd = recEnd;
            int to = Math.Min(Math.Max(recEnd, c.CompEnd == int.MinValue ? recEnd : c.CompEnd), next - 1);
            int count0 = o.At(c.Press - 1) != null ? o.At(c.Press - 1).Count : -1;
            int ccount0 = fields.ContainsKey(c.Press - 1) ? fields[c.Press - 1].AbilityCastCount : 0;
            for (int t = c.Press; t <= to; t++) {
                var r = o.At(t); CastFields f; if (r == null || !fields.TryGetValue(t, out f)) continue;
                c.Ticks++;
                bool boolOk = r.IsCasting == f.IsCasting && r.IsPost == f.IsPostCasting && r.CAIsCasting == f.CastingAbilityIsCasting && r.CAIsPost == f.CastingAbilityIsPostCasting
                    && (r.IsCasting ? r.CAType == f.CastingAbilityType : f.CastingAbilityType == 0 || !f.IsCasting);
                bool cntOk = count0 < 0 || r.Count < 0 || (r.Count - count0) == (f.AbilityCastCount - ccount0);
                if (!boolOk || !cntOk) c.TickMismatch++;
                if (boolOk) {
                    double rc = r.CAIsCasting ? r.Clock : r.CAIsPost ? r.PostClock : 0, fc = f.CastingAbilityIsCasting ? f.CastingAbilityCastTime : f.CastingAbilityIsPostCasting ? f.CastingAbilityPostCastTime : 0;
                    if (r.IsCasting) { int res = (int)Math.Round((fc - rc) * 100); c.ClockResiduals.Add(res); if (Math.Abs(res) > 1) c.ClockMismatch++; }
                }
            }
            if (c.R >= 0) {
                var a = o.At(c.R - 1); var b = o.At(c.R);
                c.RecEnergyDelta = a != null && b != null && !double.IsNaN(a.Energy) && !double.IsNaN(b.Energy) ? b.Energy - a.Energy : (double?)null;
                c.CountDelta = a != null && b != null && a.Count >= 0 && b.Count >= 0 ? b.Count - a.Count : (int?)null;
            }
        }
    }
    static int RecEndFromRelease(Owner o, Cast c) { int t = c.R; while (o.At(t) != null && o.At(t).IsPost && o.At(t).CAType == c.A.TypeId && t - c.R < 120) t++; return t; }
    static bool IsChainMember(AbilitySlot s, AbilityDef a) {
        var d = s.Base; var seen = new HashSet<int>();
        while (d != null && seen.Add(d.TypeId)) { if (d.TypeId == a.TypeId) return d.AbilityNext != 0 || seen.Count > 1; d = lib.Get(d.AbilityNext); }
        return false;
    }

    /// <summary>Raw gate classification turned into per-check outcomes (null = check not applicable).</summary>
    static Res Judge(Cast c, double energyTol) {
        var r = new Res();
        if (c.Press <= 0) return null;
        if (!c.Released) { r.Interrupt = c.CompInterrupted && Math.Abs(c.CompEnd - c.RecEnd) <= 1; return r; }
        r.Rr = c.CompR == int.MinValue ? 999 : c.CompR - c.R;
        r.Pr = c.CompEnd == int.MinValue ? 999 : c.CompEnd - c.RecEnd;
        bool falseInt = c.CompInterrupted && c.CompR == int.MinValue;
        if (!c.Instant) r.Release = r.Rr == 0 && !falseInt;
        r.Post = r.Rr == 0 && r.Pr == 0;
        r.Fields = c.TickMismatch == 0;
        r.Clock = c.ClockMismatch == 0;
        bool energyChecked = c.A.EffectiveEnergyCost > 0 && c.A.SubtractEnergy && c.RecEnergyDelta.HasValue;
        if (energyChecked) { r.EnergyErr = Math.Abs(c.RecEnergyDelta.Value - (c.CompEnergyDelta ?? 0)); r.Energy = r.EnergyErr < energyTol; }
        return r;
    }
    static readonly string[] CheckNames = { "release", "postEnd", "fields", "clock", "energy", "interrupt" };
    static bool? Get(Res r, string k) {
        switch (k) { case "release": return r.Release; case "postEnd": return r.Post; case "fields": return r.Fields; case "clock": return r.Clock; case "energy": return r.Energy; default: return r.Interrupt; }
    }

    static int Main(string[] args) {
        string game = args.Length > 0 && args[0] != "-" ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(game, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new System.Reflection.AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null; };
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        return Run(game, args);
    }

    static int Run(string game, string[] args) {
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        string data = args.Length > 1 && args[1] != "-" ? args[1] : Path.GetFullPath(Path.Combine(exeDir, @"..\Cast\data\v410_cast_timelines.tsv.gz"));
        string report = args.Length > 2 && args[2] != "-" ? args[2] : Path.GetFullPath(Path.Combine(exeDir, @"..\..\..\..\outputs\Data host - exact gates.json"));
        var cat = RetailCatalog.Load(game); lib = new AbilityLibrary(cat);
        SchemaQuant.Install(game);
        var recs = Load(data);
        var owners = new List<KeyValuePair<Owner, List<Cast>>>();
        foreach (var r in recs) foreach (var o in r.Owners) { RetailType ct; if (!cat.TryGet(o.Champ, out ct)) continue; owners.Add(new KeyValuePair<Owner, List<Cast>>(o, Casts(r, o))); }
        var all = owners.SelectMany(x => x.Value).ToList();
        Out.WriteLine("owners " + owners.Count + " casts " + all.Count);
        var fitted = new Dictionary<Owner, int>();
        foreach (var kv in owners) {
            var res = kv.Value.Where(c => c.Released && !c.Instant && c.Idle >= 3 && c.A.CastTime > 0.1 && c.R - (c.F - 1) - c.A.CastTicksRaw >= -4)
                .GroupBy(c => c.A.CastTicksRaw - (c.R - (c.F - 1))).OrderByDescending(g => g.Count()).FirstOrDefault();
            fitted[kv.Key] = res == null ? 2 : Math.Max(0, Math.Min(4, res.Key));
        }
        // energy quantum per champion (wire precision of the Energy field)
        var quantum = new Dictionary<int, double>();
        foreach (var kv in owners) if (!quantum.ContainsKey(kv.Key.Champ)) { var fq = FieldTable.Get(kv.Key.Champ, "Energy"); quantum[kv.Key.Champ] = fq != null && fq.Ranged ? Math.Pow(10, -fq.Precision) : 0; }

        // raw (main) run
        energyOffset = 0; latencyMode = "tracker";
        foreach (var kv in owners) Simulate(kv.Key, kv.Value, fitted[kv.Key]);
        var raw = all.ToDictionary(c => c, c => Judge(c, 0.5));
        var rawDetail = all.ToDictionary(c => c, c => new { c.CompR, c.CompEnd, c.CompInterrupted, c.Reject, c.TickMismatch, c.ClockMismatch, c.CompEnergyDelta, c.RecEnergyDelta, Max = c.ClockResiduals.Count == 0 ? 0 : c.ClockResiduals.Max(x => Math.Abs(x)) });
        // exact runs: Energy offsets inside [0, quantum)
        var offsets = new List<double> { 0.5, 0.999 }; var rng = new Random(7); for (int i = 0; i < 6; i++) offsets.Add(rng.NextDouble());
        var noiseBy = new Dictionary<Cast, Dictionary<string, double>>();
        foreach (var u in offsets) {
            foreach (var kv in owners) {
                double q = quantum[kv.Key.Champ]; if (q <= 0) continue;
                energyOffset = u * q * (1 - 1e-9);
                Simulate(kv.Key, kv.Value, fitted[kv.Key]);
                foreach (var c in kv.Value) {
                    var r0 = raw[c]; if (r0 == null) continue;
                    var r1 = Judge(c, 0.5); if (r1 == null) continue;
                    foreach (var k in CheckNames) if (Get(r0, k) == false && Get(r1, k) == true) { Dictionary<string, double> d; if (!noiseBy.TryGetValue(c, out d)) noiseBy[c] = d = new Dictionary<string, double>(); if (!d.ContainsKey(k)) d[k] = energyOffset; }
                }
            }
            Out.WriteLine("  energy offset " + u.ToString("0.###", Inv) + " done");
        }
        energyOffset = 0;
        // hidden-input annotation: oracle latency (not a wire input; never turns a failure into noise)
        latencyMode = "oracle";
        foreach (var kv in owners) Simulate(kv.Key, kv.Value, fitted[kv.Key]);
        var oracle = all.ToDictionary(c => c, c => Judge(c, 0.5));
        latencyMode = "tracker";

        var tally = new ExactTally("Cast", "Cast stream (Cast/AbilitySystem.cs, specs/cast-pipeline.md)");
        int oracleFix = 0;
        foreach (var c in all) {
            var r0 = raw[c]; if (r0 == null) continue;
            string key = c.O.Key + ":" + c.A.Name + "@" + (c.Instant ? c.R : c.Press);
            string primary = CheckNames.FirstOrDefault(k => Get(r0, k) == false);   // raw gate priority: release, postEnd, fields, clock, energy
            foreach (var k in CheckNames) {
                var v = Get(r0, k); if (!v.HasValue) continue;
                if (v.Value) { tally.Add(key, c.A.Name, k, Verdict.Pass); continue; }
                Verdict verdict = Verdict.Real; string why = null;
                Dictionary<string, double> nb;
                if (noiseBy.TryGetValue(c, out nb) && nb.ContainsKey(k)) { verdict = Verdict.Noise; why = "fed Energy +" + nb[k].ToString("0.###", Inv) + " (inside the wire interval) passes"; }
                if (k == "energy" && verdict == Verdict.Real) {
                    double q = quantum[c.O.Champ];
                    if (q > 0 && r0.EnergyErr < q - 1e-9) { verdict = Verdict.Noise; why = "recorded delta of two truncated Energy values admits +-" + q.ToString(Inv) + "; |rec-pred| = " + r0.EnergyErr.ToString("0.###", Inv); }
                }
                var ro = oracle[c]; bool? oracleOk = ro == null ? (bool?)null : Get(ro, k);
                if (verdict == Verdict.Real && oracleOk == true && (k == "release" || k == "postEnd")) oracleFix++;
                string cls = k != primary ? "cascade after " + primary : k == "release" ? (c.Instant ? "instant" : "windup") + Sign(r0.Rr) : k == "postEnd" ? (r0.Rr != 0 ? "release" + Sign(r0.Rr) : "postEnd" + Sign(r0.Pr)) : k == "interrupt" ? "recordedInterruptNotReproduced" : k == "clock" ? "clock residual " + rawDetail[c].Max + " centis" : k;
                if (k == primary && verdict == Verdict.Real && (k == "release" || k == "postEnd") && oracleOk == true) cls += " [oracle latency fixes: hidden input]";
                var rd = rawDetail[c];
                tally.Add(key, c.A.Name, k, verdict, cls, new Dictionary<string, object> {
                    { "press", c.Press }, { "R", c.R }, { "compR", rd.CompR == int.MinValue ? (int?)null : rd.CompR }, { "recEnd", c.RecEnd }, { "compEnd", rd.CompEnd == int.MinValue ? (int?)null : rd.CompEnd },
                    { "idle", c.Idle }, { "instant", c.Instant }, { "unattributed", c.Unattributed }, { "compInterrupted", rd.CompInterrupted }, { "violation", rd.Reject },
                    { "fieldTickMismatches", rd.TickMismatch }, { "clockMismatches", rd.ClockMismatch }, { "maxClockResidualCentis", rd.Max },
                    { "energy", rd.RecEnergyDelta.HasValue ? new[] { rd.RecEnergyDelta.Value, rd.CompEnergyDelta ?? 0 } : null },
                    { "latencyOracleReproduces(hidden input, not noise)", oracleOk }, { "why", why } },
                    new EnsembleResult { Verdict = verdict, Tried = 1 + offsets.Count, FreeDims = quantum[c.O.Champ] > 0 ? 1 : 0, Note = why });
            }
        }
        tally.Extra["energyQuantumByChampion"] = quantum.ToDictionary(k => (cat.Types.First(t => t.Id == k.Key).Name), k => (object)k.Value);
        tally.Extra["fittedLatencyOwners"] = fitted.Count;
        tally.Extra["realReleaseOrPostFailuresReproducedByOracleLatency"] = oracleFix;
        tally.Extra["note"] = "Main run of Cast/Harness/CastGate.cs (CastModel defaults, per-owner fitted latency, causal tracker). Checks per released cast: release (windup casts; component-interrupted counts as a miss), postEnd (release and post end exact), fields (bools + CastingAbilityType + AbilityCastCount every tick), clock (|residual| <= 1 centi), energy (|delta| < 0.5); recorded interrupts reproduced within 1 tick.";
        ExactReport.Write(report, "Cast", tally.ToJson());
        var tot = tally.CheckTotals();
        Out.WriteLine("Cast checks " + tot[0] + ": pass " + tot[1] + ", noise-only fail " + tot[2] + ", real fail " + tot[3] + " (oracle latency would fix " + oracleFix + " real release/post failures)");
        Out.WriteLine("wrote " + report);
        return 0;
    }
    static string Sign(int v) { return v == 999 ? ":none" : (v > 0 ? "+" : "") + v; }
}
