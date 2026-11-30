// Cast gate: replay-seeded comparison of the AbilitySystem component against the v410 original recordings.
// Usage: CastGate.exe [timelines.tsv.gz] [report.json] [gameRoot]
//   timelines: Cast/data/v410_cast_timelines.tsv.gz (Cast/tools/extract_timelines.py)
// For every cast with a recorded start (first IsCasting tick F, virtual start F-1) the press is fed at F with the recorded
// status flags and energy; per-tick cast fields, release tick, post-cast end, AbilityCastCount and the energy delta are
// compared. Then competing models for the open rules are scored on the same data.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DataHost;
using DataHost.Cast;

static class CastGate {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---------- recorded data ----------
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

    // a cast to replay
    sealed class Cast {
        public Owner O; public AbilityDef A; public int Press; public int F = -1; public int R = -1; public int RecEnd = -1; public bool Instant, Released, Unattributed;
        public int Idle; // recorded idle ticks up to the virtual start
        // results
        public int CompR = int.MinValue, CompEnd = int.MinValue, CompT; public int TickMismatch, ClockMismatch, Ticks;
        public bool CountOk, CompInterrupted; public string Reject; public double? RecEnergyDelta, CompEnergyDelta; public int? CountDelta;
        public List<int> ClockResiduals = new List<int>();
        public string ChainPred;
    }

    static Dictionary<int, int> wire = new Dictionary<int, int>();
    static bool useMs = true;
    /// <summary>Latency source per cast: "owner" = fitted constant per owner; "tracker" = causal estimate from the previous
    /// unconstrained cast of that owner (what a host with an RTT estimate would use); "oracle" = this cast's own value.</summary>
    static string latencyMode = "tracker";
    static int ObservedC(Cast c) { return c.A.CastTicksRaw - (c.R - (c.F - 1)); }
    static bool Unconstrained(Cast c) { return c.Released && !c.Instant && c.Idle >= 3 && c.A.CastTime > 0.1 && c.F > 0 && ObservedC(c) >= 0 && ObservedC(c) <= 4; }
    static AbilityLibrary lib;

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

    // ---------- cast extraction ----------
    static List<Cast> Casts(Rec rec, Owner o) {
        var list = new List<Cast>();
        List<Release> rels; rec.Rel.TryGetValue(o.Ent + "/" + o.Gen, out rels); rels = rels ?? new List<Release>();
        // windup starts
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
            // end of the windup: unattributed release if AbilityCastCount steps and post-cast follows, else interrupted
            int t = f; while (o.At(t + 1) != null && o.At(t + 1).CAIsCasting && o.At(t + 1).CAType == A.TypeId && t - f < 90) t++;
            var e = o.At(t + 1);
            var c = new Cast { O = o, A = A, F = f, Press = f };
            if (e != null && e.CAIsPost && e.CAType == A.TypeId) { c.Released = true; c.Unattributed = true; c.R = t + 1; }
            list.Add(c);
        }
        list.Sort((x, y) => (x.Instant ? x.R : x.Press).CompareTo(y.Instant ? y.R : y.Press));
        // recorded end (first tick IsCasting false, or a different cast takes over)
        foreach (var c in list) {
            if (c.F < 0) continue;
            int t = c.F; while (o.At(t + 1) != null && o.At(t + 1).IsCasting && o.At(t + 1).CAType == c.A.TypeId && !(t + 1 > c.F && o.At(t + 1).CAIsCasting && !o.At(t).CAIsCasting && o.At(t).CAType == c.A.TypeId && o.At(t).CAIsPost) && t - c.F < 200) t++;
            c.RecEnd = t + 1;
            int idle = 0; while (o.At(c.F - 1 - idle) != null && !o.At(c.F - 1 - idle).IsCasting && idle < 300) idle++;
            c.Idle = idle;
        }
        return list;
    }

    // ---------- simulation ----------
    static StatusFlags Flags(Tick t) {
        return new StatusFlags { MovementImpaired = t.Impaired, MovementControlled = t.Controlled, Dead = t.Dead, Energy = t.Energy, WorldMs = useMs ? t.Ms : -1 };
    }

    sealed class RunStats {
        public string Name; public int Casts, Windup, WindupExact, PostExact, Pass, TickPass, EnergyCasts, EnergyExact, CountOk, CountN;
        public Dictionary<string, int> Rejects = new Dictionary<string, int>(), Classes = new Dictionary<string, int>();
        public Dictionary<int, int> RelRes = new Dictionary<int, int>(), PostRes = new Dictionary<int, int>(), ClockRes = new Dictionary<int, int>();
        public int FalseInterrupts, InterruptCasts, InterruptHit, ChainN, ChainOk;
    }
    static void Inc<K>(Dictionary<K, int> d, K k, int n = 1) { int v; d.TryGetValue(k, out v); d[k] = v + n; }

    /// <summary>Run the component for one owner over its casts. latency: per-owner override (null = model default).</summary>
    static bool feedHits = true;
    static void Simulate(Owner o, List<Cast> casts, Func<CastModel> mk, int? latency, bool pressBySlot) {
        var m = mk(); if (latency.HasValue) m.LatencyCompTicks = latency.Value;
        var sys = AbilitySystem.ForCharacter(lib, o.Champ, m);
        // presses: windup casts at F; instant casts at the tick that makes the component release on R
        var byPress = new Dictionary<int, Cast>();
        int first = int.MaxValue, last = int.MinValue;
        foreach (var c in casts) { c.CompR = int.MinValue; c.CompEnd = int.MinValue; c.TickMismatch = c.ClockMismatch = c.Ticks = 0; c.ClockResiduals.Clear(); c.Reject = null; c.CompInterrupted = false; c.ChainPred = null; }
        var order = casts.Where(c => !c.Instant).ToList();
        var instants = casts.Where(c => c.Instant).ToList();
        var startTick = Math.Max(o.T0 + 1, casts.Count == 0 ? o.T0 : casts.Min(c => (c.Instant ? c.R : c.Press)) - 2);
        var endTick = Math.Min(o.T1, casts.Count == 0 ? o.T0 : casts.Max(c => c.RecEnd > 0 ? c.RecEnd : c.R) + 40);
        var fields = new Dictionary<int, CastFields>();
        int instIdx = 0; instants.Sort((a, b) => a.R.CompareTo(b.R));
        foreach (var c in order) byPress[c.Press] = c;
        var active = new Dictionary<int, Cast>(); // press tick -> cast (for events)
        int ev0 = 0;
        Cast curCast = null; int trackC = latency ?? 2;
        double prevEnergy = double.NaN;
        for (int t = startTick; t <= endTick; t++) {
            var rt = o.At(t);
            // CooldownBooster hits: recorded energy gains of the owner stand in for its character hits (gain on hit, spec R10)
            if (feedHits && rt != null && !double.IsNaN(rt.Energy)) { if (!double.IsNaN(prevEnergy) && rt.Energy > prevEnergy + 0.5) sys.NotifyHit(0, t, 1); prevEnergy = rt.Energy; }
            Cast c;
            if (byPress.TryGetValue(t, out c)) {
                if (latency.HasValue && latencyMode == "tracker") { m.LatencyCompTicks = trackC; if (Unconstrained(c)) trackC = ObservedC(c); }
                if (latency.HasValue && latencyMode == "oracle" && Unconstrained(c)) m.LatencyCompTicks = ObservedC(c);
                var slot = sys.ResolveSlot(c.A.TypeId);
                // recorded Rage fed like the other status fields (v410: Rage=1 exactly on the charged-variant presses, 146/146)
                if (sys.Charged != null) sys.SetChargedReady(t, c.A == sys.Charged.Ability);
                if (pressBySlot && slot != null && IsChainMember(slot, c.A)) { var pred = sys.Resolve(slot, t, false); c.ChainPred = pred == null ? "-" : pred.Name; }
                sys.Press(slot != null ? slot.Index : 0, t, 0, 0, false, c.A.TypeId, true); active[t] = c;
            }
            // instant casts: press so that release lands on R (try a = R, R-1, ...)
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
        // compare per cast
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
        // base link or reachable through AbilityNext from the base
        var d = s.Base; var seen = new HashSet<int>();
        while (d != null && seen.Add(d.TypeId)) { if (d.TypeId == a.TypeId) return d.AbilityNext != 0 || seen.Count > 1; d = lib.Get(d.AbilityNext); }
        return false;
    }

    static RunStats Score(string name, List<Cast> all) {
        var s = new RunStats { Name = name };
        foreach (var c in all) {
            if (c.Press <= 0) continue;
            if (!c.Released) { // recorded interrupt
                s.InterruptCasts++;
                if (c.CompInterrupted && Math.Abs(c.CompEnd - c.RecEnd) <= 1) s.InterruptHit++;
                continue;
            }
            s.Casts++;
            if (c.Reject != null) Inc(s.Rejects, c.Reject);
            string cls;
            int rr = c.CompR == int.MinValue ? 999 : c.CompR - c.R;
            int pr = c.CompEnd == int.MinValue ? 999 : c.CompEnd - c.RecEnd;
            if (!c.Instant) { s.Windup++; Inc(s.RelRes, Math.Max(-9, Math.Min(9, rr))); if (rr == 0) s.WindupExact++; }
            if (rr == 0) Inc(s.PostRes, Math.Max(-9, Math.Min(9, pr)));
            if (rr == 0 && pr == 0) s.PostExact++;
            foreach (var r in c.ClockResiduals) Inc(s.ClockRes, Math.Max(-9, Math.Min(9, r)));
            bool energyChecked = c.A.EffectiveEnergyCost > 0 && c.A.SubtractEnergy && c.RecEnergyDelta.HasValue;
            bool energyOk = !energyChecked || Math.Abs(c.RecEnergyDelta.Value - (c.CompEnergyDelta ?? 0)) < 0.5;
            if (energyChecked) { s.EnergyCasts++; if (energyOk) s.EnergyExact++; }
            if (c.CountDelta.HasValue) { s.CountN++; if (c.CountDelta == 1) s.CountOk++; }
            if (c.CompInterrupted && c.CompR == int.MinValue) { s.FalseInterrupts++; cls = "componentInterrupted"; }
            else if (rr != 0) cls = c.Instant ? "instant:release" + Sign(rr) : "windup" + Sign(rr);
            else if (pr != 0) cls = "postEnd" + Sign(pr);
            else if (c.TickMismatch > 0) cls = "fields";
            else if (c.ClockMismatch > 0) cls = "clock";
            else if (!energyOk) cls = "energy";
            else cls = "pass";
            if (cls == "pass" || cls == "clock") s.TickPass++;
            if (cls == "pass") s.Pass++;
            Inc(s.Classes, cls);
            if (c.ChainPred != null) { s.ChainN++; if (c.ChainPred == c.A.Name) s.ChainOk++; }
        }
        return s;
    }
    static string Sign(int v) { return v == 999 ? ":none" : (v > 0 ? "+" : "") + v; }

    // ---------- JSON ----------
    sealed class J {
        readonly StringBuilder b = new StringBuilder(); bool first = true; int depth;
        void Sep() { if (!first) b.Append(','); first = false; b.Append('\n').Append(' ', depth * 2); }
        public J Open(string k = null, char c = '{') { Sep(); if (k != null) b.Append(Q(k)).Append(": "); b.Append(c); depth++; first = true; return this; }
        public J Close(char c = '}') { depth--; b.Append('\n').Append(' ', depth * 2).Append(c); first = false; return this; }
        public J V(string k, object v) { Sep(); if (k != null) b.Append(Q(k)).Append(": "); b.Append(Val(v)); return this; }
        static string Q(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\""; }
        static string Val(object v) {
            if (v == null) return "null"; if (v is string) return Q((string)v); if (v is bool) return (bool)v ? "true" : "false";
            if (v is double) { var d = (double)v; return double.IsNaN(d) ? "null" : Math.Round(d, 4).ToString("R", Inv); }
            if (v is IDictionary<int, int>) return "{" + string.Join(", ", ((IDictionary<int, int>)v).OrderBy(x => x.Key).Select(x => Q(x.Key.ToString()) + ": " + x.Value)) + "}";
            if (v is IDictionary<string, int>) return "{" + string.Join(", ", ((IDictionary<string, int>)v).OrderByDescending(x => x.Value).Select(x => Q(x.Key) + ": " + x.Value)) + "}";
            if (v is IDictionary<string, double>) return "{" + string.Join(", ", ((IDictionary<string, double>)v).Select(x => Q(x.Key) + ": " + Val(x.Value))) + "}";
            if (v is System.Collections.IEnumerable) return "[" + string.Join(", ", ((System.Collections.IEnumerable)v).Cast<object>().Select(Val)) + "]";
            return Convert.ToString(v, Inv);
        }
        public override string ToString() { return b.ToString(); }
    }
    static string ClockLine(RunStats s) {
        int n = s.ClockRes.Values.Sum(); int e; s.ClockRes.TryGetValue(0, out e); int w = s.ClockRes.Where(x => Math.Abs(x.Key) <= 1).Sum(x => x.Value);
        return "exact " + Pct(e, n) + "%, within 0.01 " + Pct(w, n) + "% of " + n + " casting-tick samples (release-exact casts and others)";
    }
    static double Pct(int a, int b) { return b == 0 ? double.NaN : Math.Round(100.0 * a / b, 2); }
    static void Summary(J j, RunStats s, string key = null) {
        j.Open(key ?? s.Name);
        j.V("castsReleased", s.Casts).V("passPct", Pct(s.Pass, s.Casts)).V("timingAndFieldsPassPct", Pct(s.TickPass, s.Casts));
        j.V("windupCasts", s.Windup).V("releaseExactPct", Pct(s.WindupExact, s.Windup)).V("postEndExactPct", Pct(s.PostExact, s.Casts));
        j.V("energyCasts", s.EnergyCasts).V("energyExactPct", Pct(s.EnergyExact, s.EnergyCasts)).V("castCountPlusOnePct", Pct(s.CountOk, s.CountN));
        j.V("componentInterruptedReleasedCasts", s.FalseInterrupts).V("recordedInterrupts", s.InterruptCasts).V("recordedInterruptsReproducedWithin1Tick", s.InterruptHit);
        if (s.ChainN > 0) j.V("chainPredictions", s.ChainN).V("chainLinkCorrectPct", Pct(s.ChainOk, s.ChainN));
        j.V("seededRuleViolations", s.Rejects).V("classes", s.Classes).V("releaseResidualTicks", s.RelRes).V("postEndResidualTicksWhenReleaseExact", s.PostRes).V("clockResidualCentis", s.ClockRes);
        j.Close();
    }

    // ---------- main ----------
    static int Main(string[] args) {
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        string data = args.Length > 0 ? args[0] : Path.GetFullPath(Path.Combine(exeDir, @"..\Cast\data\v410_cast_timelines.tsv.gz"));
        string report = args.Length > 1 ? args[1] : Path.GetFullPath(Path.Combine(exeDir, @"..\..\..\..\outputs\Data host - cast gate.json"));
        string game = args.Length > 2 ? args[2] : @"D:\Steam\steamapps\common\Battlerite";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var cat = RetailCatalog.Load(game); lib = new AbilityLibrary(cat);
        var recs = Load(data);
        Console.WriteLine("loaded " + recs.Count + " recordings in " + clock.ElapsedMilliseconds + " ms");
        var owners = new List<KeyValuePair<Owner, List<Cast>>>();
        foreach (var r in recs) foreach (var o in r.Owners) { RetailType ct; if (!cat.TryGet(o.Champ, out ct)) continue; owners.Add(new KeyValuePair<Owner, List<Cast>>(o, Casts(r, o))); }
        var all = owners.SelectMany(x => x.Value).ToList();
        Console.WriteLine("casts: " + all.Count + " released " + all.Count(c => c.Released) + " (attributed " + all.Count(c => c.Released && !c.Unattributed) + ", instant " + all.Count(c => c.Instant) + "), interrupted windups " + all.Count(c => !c.Released));

        // per-owner latency compensation fitted from idle (g>=3) windups, CT>0.1
        var fitted = new Dictionary<Owner, int>();
        foreach (var kv in owners) {
            var res = kv.Value.Where(c => c.Released && !c.Instant && c.Idle >= 3 && c.A.CastTime > 0.1 && c.R - (c.F - 1) - c.A.CastTicksRaw >= -4)
                .GroupBy(c => c.A.CastTicksRaw - (c.R - (c.F - 1))).OrderByDescending(g => g.Count()).FirstOrDefault();
            fitted[kv.Key] = res == null ? 2 : Math.Max(0, Math.Min(4, res.Key));
            if (Environment.GetEnvironmentVariable("CASTGATE_DEBUG") == kv.Key.Key)
                foreach (var c in kv.Value.Where(c => c.Released && !c.Instant)) Console.WriteLine(c.A.Name + " F " + c.F + " R " + c.R + " idle " + c.Idle + " key " + (c.A.CastTicksRaw - (c.R - (c.F - 1))));
        }

        Func<CastModel> best = () => new CastModel();
        Func<Func<CastModel>, bool, bool, RunStats> run = (mk, perOwner, bySlot) => {
            foreach (var kv in owners) Simulate(kv.Key, kv.Value, mk, perOwner ? fitted[kv.Key] : (int?)null, bySlot);
            return Score("", all);
        };

        var j = new J(); j.Open();
        j.V("scope", "Replay-seeded comparison of Cast/AbilitySystem.cs against v410 original recordings (" + string.Join(", ", recs.Select(r => r.Name)) + "). Press = first IsCasting tick (virtual start = press-1); instant casts without a flagged windup are seeded so the release lands on the recorded tick (release not tested, post/count/energy are). Recorded status flags (IsMovementImpaired/Controlled/Dead) and Energy are fed per tick.");
        j.V("generated", DateTime.Now.ToString("s", Inv));
        j.V("castsTotal", all.Count).V("released", all.Count(c => c.Released)).V("attributedReleases", all.Count(c => c.Released && !c.Unattributed)).V("unattributedReleases", all.Count(c => c.Unattributed))
         .V("instantSeeded", all.Count(c => c.Instant)).V("recordedInterruptedWindups", all.Count(c => !c.Released));
        j.V("fittedLatencyCompTicksPerOwner", fitted.ToDictionary(k => k.Key.Key + " " + cat.Types.First(t => t.Id == k.Key.Champ).Name, k => (double)k.Value));

        // main run: best model with per-owner latency
        var main = run(best, true, true);
        Console.WriteLine("main: pass " + Pct(main.Pass, main.Casts) + "%  release exact " + Pct(main.WindupExact, main.Windup) + "%  post exact " + Pct(main.PostExact, main.Casts) + "%");
        Summary(j, main, "main");
        { var att = Score("", all.Where(c => !c.Unattributed).ToList()); Summary(j, att, "mainAttributedReleasesOnly");
          Console.WriteLine("attributed only: pass " + Pct(att.Pass, att.Casts) + "% timing+fields " + Pct(att.TickPass, att.Casts) + "% release exact " + Pct(att.WindupExact, att.Windup) + "% post exact " + Pct(att.PostExact, att.Casts) + "% energy " + Pct(att.EnergyExact, att.EnergyCasts) + "%"); }
        // per ability
        j.Open("perAbility");
        foreach (var g in all.Where(c => c.Released && c.Press > 0).GroupBy(c => c.A.Name).OrderByDescending(g => g.Count())) {
            var s = Score(g.Key, g.ToList());
            j.Open(g.Key).V("n", s.Casts).V("castTime", g.First().A.CastTime).V("windupTicksModal", g.Where(c => !c.Instant).GroupBy(c => c.R - c.F + 1).OrderByDescending(x => x.Count()).Select(x => (object)x.Key).FirstOrDefault())
             .V("passPct", Pct(s.Pass, s.Casts)).V("releaseExactPct", Pct(s.WindupExact, s.Windup)).V("postEndExactPct", Pct(s.PostExact, s.Casts))
             .V("energyExactPct", Pct(s.EnergyExact, s.EnergyCasts)).V("classes", s.Classes).V("violations", s.Rejects).V("releaseResidual", s.RelRes).Close();
        }
        j.Close();
        // mismatch samples
        j.Open("mismatchSamples", '[');
        foreach (var c in all.Where(c => c.Released && c.Press > 0 && (c.CompR != c.R || c.CompEnd != c.RecEnd)).Take(60))
            j.V(null, c.O.Key + " " + c.A.Name + " press " + c.Press + " R " + c.R + "/" + c.CompR + " end " + c.RecEnd + "/" + c.CompEnd + " idle " + c.Idle + (c.CompInterrupted ? " compInterrupted" : "") + (c.Reject != null ? " viol " + c.Reject : ""));
        j.Close(']');

        // ---------- experiments ----------
        j.Open("experiments");
        // E1 windup jitter
        j.Open("windupModel");
        foreach (var mode in new[] { "fixed2", "owner", "tracker", "oracle" }) foreach (var cap in new[] { false, true }) {
            latencyMode = mode == "fixed2" ? "owner" : mode; bool cp = cap;
            var s = run(() => new CastModel { CapCompensationByIdle = cp }, mode != "fixed2", false);
            string n = (mode == "fixed2" ? "c=2 for everyone" : mode == "owner" ? "c fitted per owner (constant)" : mode == "tracker" ? "c from the owner's previous unconstrained cast (causal RTT tracker)" : "c = this cast's own unconstrained value (oracle upper bound)") + (cap ? ", capped by idle ticks c=min(L,max(0,g+L-2))" : ", no idle cap");
            j.Open(n).V("releaseExactPct", Pct(s.WindupExact, s.Windup)).V("postEndExactPct", Pct(s.PostExact, s.Casts)).V("residual", s.RelRes).Close();
            Console.WriteLine("E1 " + n + ": " + Pct(s.WindupExact, s.Windup));
        }
        latencyMode = "tracker";
        useMs = false; { var s = run(best, true, false); j.V("clockFromTickCount_CTk/T_rounded", ClockLine(s)); Console.WriteLine("clock k/T: " + ClockLine(s)); }
        useMs = true; { var s = run(best, true, false); j.V("clockFromWorldMs_truncated (chosen)", ClockLine(s)); Console.WriteLine("clock ms: " + ClockLine(s)); }
        WindupDiagnostics(j, all, fitted);
        j.Close();

        // E2 cooldown start, E3 GCD, E4 chain, E5 charges (analysis over recorded starts / releases)
        CooldownExperiment(j, owners);
        GcdExperiment(j, owners);
        j.Open("gcdSimulated");
        foreach (var v in new[] { new { n = "none (post-cast only)", a = (CastModel.Anchor?)null, o = 0 }, new { n = "cast start +0", a = (CastModel.Anchor?)CastModel.Anchor.CastStart, o = 0 },
                                  new { n = "release +0", a = (CastModel.Anchor?)CastModel.Anchor.Release, o = 0 }, new { n = "release +2", a = (CastModel.Anchor?)CastModel.Anchor.Release, o = 2 },
                                  new { n = "release +1 (chosen)", a = (CastModel.Anchor?)CastModel.Anchor.Release, o = 1 }, new { n = "release +3", a = (CastModel.Anchor?)CastModel.Anchor.Release, o = 3 }, new { n = "post end +0", a = (CastModel.Anchor?)CastModel.Anchor.PostEnd, o = 0 } }) {
            var vv = v; var s = run(() => new CastModel { GcdAnchor = vv.a, GcdOffsetTicks = vv.o }, true, false);
            int g; s.Rejects.TryGetValue("gcd", out g); j.V(v.n, g + " seeded GCD violations");
        }
        j.Close();
        j.Open("chainResetSimulated");
        foreach (var anchor in new[] { CastModel.Anchor.CastStart, CastModel.Anchor.Release, CastModel.Anchor.PostEnd })
            foreach (var other in new[] { false, true }) {
                var a = anchor; var ot = other;
                var s = run(() => new CastModel { ChainAnchor = a, ChainResetOnOtherSlot = ot }, true, true);
                j.V(anchor + (other ? " + reset on other slot" : ""), Pct(s.ChainOk, s.ChainN) + "% of " + s.ChainN);
                Console.WriteLine("E4 chain " + anchor + " other=" + other + ": " + Pct(s.ChainOk, s.ChainN));
            }
        j.Close();
        ChainExperiment(j, owners);
        j.Open("charges");
        foreach (var fh in new[] { false, true }) foreach (var seq in new[] { true, false }) {
            feedHits = fh; var q = seq;
            var s = run(() => new CastModel { ChargesSequential = q }, true, false);
            int v; s.Rejects.TryGetValue("charges", out v);
            j.V((seq ? "sequential" : "parallel") + ", period=Cooldown, " + (fh ? "CooldownBooster on recorded energy-gain hits" : "no booster") + (!seq && fh ? " (chosen)" : ""), v + " violations");
            Console.WriteLine("E5 charges " + (seq ? "sequential" : "parallel") + (fh ? " +booster" : "") + ": " + v + " violations");
        }
        feedHits = false;
        foreach (var seq in new[] { true, false }) foreach (var sc in new[] { 1.0, 0.9, 0.8, 0.75, 0.7, 0.6, 0.5 }) {
            var q = seq; var scl = sc;
            var s = run(() => new CastModel { ChargesSequential = q, ChargePeriodScale = scl }, true, false);
            int v; s.Rejects.TryGetValue("charges", out v);
            j.V((seq ? "sequential" : "parallel") + " period=" + sc + "*Cooldown", v + " violations");
        }
        ChargeBursts(j, owners);
        j.Open("maxZeroViolationPeriodScalePerAbility");
        foreach (var seq in new[] { true, false }) {
            var best0 = new Dictionary<string, double>();
            for (double sc = 1.0; sc >= 0.39; sc -= 0.02) {
                var q = seq; var scl = sc;
                foreach (var kv in owners) Simulate(kv.Key, kv.Value, () => new CastModel { ChargesSequential = q, ChargePeriodScale = scl }, fitted[kv.Key], false);
                foreach (var g in all.Where(c => c.Released && c.A.MaxCharges > 0).GroupBy(c => c.A.Name))
                    if (!best0.ContainsKey(g.Key) && g.All(c => c.Reject != "charges")) best0[g.Key] = Math.Round(sc, 2);
            }
            j.V(seq ? "sequential" : "parallel", best0);
        }
        j.Close();
        feedHits = true;
        j.Close();
        j.Open("interrupts");
        foreach (var v in new[] { new { n = "controlled", imp = false, con = true }, new { n = "impaired", imp = true, con = false }, new { n = "impaired or controlled", imp = true, con = true } }) {
            var vv = v;
            var s = run(() => new CastModel { InterruptOnImpaired = vv.imp, InterruptOnControl = vv.con }, true, false);
            j.Open(v.n).V("releasedCastsWronglyInterrupted", s.FalseInterrupts).V("recordedInterrupts", s.InterruptCasts).V("reproducedWithin1Tick", s.InterruptHit).Close();
            Console.WriteLine("E7 interrupt " + v.n + ": false " + s.FalseInterrupts + " hit " + s.InterruptHit + "/" + s.InterruptCasts);
        }
        j.Close();
        j.Close();
        j.Close();
        Directory.CreateDirectory(Path.GetDirectoryName(report));
        File.WriteAllText(report, j.ToString(), new UTF8Encoding(false));
        Console.WriteLine("wrote " + report + " in " + clock.ElapsedMilliseconds + " ms");
        return 0;
    }

    // windup residual vs idle ticks, world-clock phase, ms elapsed
    static void WindupDiagnostics(J j, List<Cast> all, Dictionary<Owner, int> fitted) {
        var w = all.Where(c => c.Released && !c.Instant && c.A.CastTime > 0.1 && c.F > 0).ToList();
        Func<Cast, int> res = c => (c.R - (c.F - 1)) - (c.A.CastTicksRaw - 2);
        Func<int, string> gb = g => g == 0 ? "0" : g == 1 ? "1" : g == 2 ? "2" : g <= 6 ? "3-6" : g <= 30 ? "7-30" : ">30";
        foreach (var grp in new[] { 2, 1 }) {
            var gw = w.Where(c => fitted[c.O] == grp).ToList();
            j.Open("residualByIdleTicks_ownersWithLatency" + grp + " (n=" + gw.Count + ")");
            foreach (var g in gw.GroupBy(c => gb(c.Idle)).OrderBy(g => g.Key)) j.V("idle " + g.Key, g.GroupBy(res).ToDictionary(x => x.Key, x => x.Count()));
            j.Close();
            j.Open("residualByWorldMsPhase_ownersWithLatency" + grp);
            foreach (var g in gw.Where(c => c.O.At(c.F - 1).Ms >= 0).GroupBy(c => (int)(c.O.At(c.F - 1).Ms % 34) / 6).OrderBy(g => g.Key)) j.V("ms%34 in [" + g.Key * 6 + "," + (g.Key * 6 + 6) + ")", g.GroupBy(res).ToDictionary(x => x.Key, x => x.Count()));
            j.Close();
        }
    }

    // Cooldown: margin of the next same-group start before the ready tick under each anchor.
    static void CooldownExperiment(J j, List<KeyValuePair<Owner, List<Cast>>> owners) {
        j.Open("cooldownStart");
        j.V("method", "Per cooldown group (slot base + chain links + shared EX; charged abilities excluded), consecutive released casts i,i+1: margin = start(i+1) - (anchor(i) + ceil(30*Cooldown)), start = virtual start (press-1). A correct anchor gives one common minimum margin (= -slack) for every ability; spread of per-ability minima measures fit. Abilities with Cooldown >= 1.5 s and >= 5 gaps.");
        var per = new Dictionary<string, Dictionary<string, List<int>>>();
        foreach (var kv in owners) {
            var sys = AbilitySystem.ForCharacter(lib, kv.Key.Champ);
            var cs = kv.Value.Where(c => c.Released && c.Press > 0).OrderBy(c => c.Press).ToList();
            var lastBy = new Dictionary<string, Cast>();
            foreach (var c in cs) {
                var slot = sys.ResolveSlot(c.A.TypeId); if (slot == null || c.A.MaxCharges > 0 || c.A.Cooldown < 1.5 || c.A.IsUltimate) continue;
                if (slot.Recast == c.A || c.A.Cooldown <= 0) continue;
                string key = kv.Key.Key + "|" + slot.Index + ((c.A == slot.EX && !c.A.EXSharedCooldown) ? "ex" : "");
                Cast p; if (lastBy.TryGetValue(key, out p) && p.A.TypeId == c.A.TypeId) {
                    int cd = p.A.CastTicksRaw >= 0 ? (int)Math.Ceiling(Math.Round(30 * p.A.Cooldown, 6)) : 0;
                    int s2 = c.Press - 1, s1 = p.Press - 1, r1 = p.R, e1 = p.RecEnd > 0 ? p.RecEnd : p.R + p.A.PostTicks;
                    Dictionary<string, List<int>> d; if (!per.TryGetValue(c.A.Name, out d)) per[c.A.Name] = d = new Dictionary<string, List<int>> { { "CastStart", new List<int>() }, { "Release", new List<int>() }, { "PostEnd", new List<int>() }, { "ReleaseToRelease", new List<int>() } };
                    d["CastStart"].Add(s2 - (s1 + cd)); d["Release"].Add(s2 - (r1 + cd)); d["PostEnd"].Add(s2 - (e1 + cd)); d["ReleaseToRelease"].Add(c.R - (r1 + cd));
                }
                lastBy[key] = c;
            }
        }
        var mins = new Dictionary<string, List<int>>();
        j.Open("perAbilityMinMargin");
        var tightNames = new List<string>();
        foreach (var kv in per.Where(x => x.Value["CastStart"].Count >= 5).OrderBy(x => x.Key)) {
            j.V(kv.Key, kv.Value.ToDictionary(x => x.Key, x => (double)x.Value.Min()).Concat(new[] { new KeyValuePair<string, double>("gaps", kv.Value["CastStart"].Count) }).ToDictionary(x => x.Key, x => x.Value));
            // tight = used at cooldown under at least one anchor (min margin within +-10); abilities below -10 under every anchor are
            // exceptions (resets / reductions), abilities above +10 under every anchor were never cast at cooldown
            if (!kv.Value.Where(a => a.Key != "ReleaseToRelease").Any(a => Math.Abs(a.Value.Min()) <= 10)) continue;
            tightNames.Add(kv.Key);
            foreach (var a in kv.Value) { List<int> l; if (!mins.TryGetValue(a.Key, out l)) mins[a.Key] = l = new List<int>(); l.Add(a.Value.Min()); }
        }
        j.Close();
        j.V("tightAbilities", tightNames);
        j.Open("anchorFit");
        foreach (var kv in mins) {
            var l = kv.Value.OrderBy(x => x).ToList(); double mean = l.Average(); double sd = Math.Sqrt(l.Select(x => (x - mean) * (x - mean)).Average());
            var core = l.Where(x => x >= -10).ToList(); int floor = core.Min();
            j.V(kv.Key, new Dictionary<string, double> { { "abilities", l.Count }, { "minOfMins", l.First() }, { "medianMin", l[l.Count / 2] }, { "maxMin", l.Last() }, { "meanMin", Math.Round(mean, 2) }, { "sdMins", Math.Round(sd, 2) },
                { "floorIgnoringBelowMinus10", floor }, { "abilitiesAtFloor", core.Count(x => x == floor) }, { "abilitiesWithin1OfFloor", core.Count(x => x <= floor + 1) }, { "outliersBelowMinus10", l.Count - core.Count } });
        }
        j.Close();
        j.Close();
    }

    // GCD: next start (any slot, not IgnoreGlobalCooldown) vs the previous cast's GCD under each anchor.
    static void GcdExperiment(J j, List<KeyValuePair<Owner, List<Cast>>> owners) {
        j.Open("globalCooldown");
        j.V("method", "Consecutive casts by one owner (both with a flagged windup, the first released). Second not IgnoreGlobalCooldown, first GlobalCooldown>0. margin = start2 - (anchor1 + round(30*GCD1)); postMargin = start2 - postEnd1 (start = first IsCasting tick). Violations = margin < 0. A GCD clock exists if its margin has a hard floor at 0 with a pile-up there (buffered presses), beyond what post-cast already explains.");
        var hist = new Dictionary<string, Dictionary<int, int>> { { "fromCastStart", new Dictionary<int, int>() }, { "fromRelease", new Dictionary<int, int>() }, { "postEnd", new Dictionary<int, int>() } };
        var hist0 = new Dictionary<int, int>(); int n = 0, n0 = 0;
        var shortPost = new Dictionary<int, int>(); var shortPostIgn = new Dictionary<int, int>(); var shortPostOther = new Dictionary<int, int>(); var shortPostWho = new Dictionary<string, int>();
        var cancel = new Dictionary<string, int>();
        foreach (var kv in owners) {
            var cs = kv.Value.Where(c => c.F > 0).OrderBy(c => c.F).ToList();
            for (int i = 1; i < cs.Count; i++) {
                var p = cs[i - 1]; var c = cs[i]; if (!p.Released || p.R < 0) continue;
                int pe = p.RecEnd;
                if (c.F < pe) { Inc(cancel, (c.A.IgnorePostCasting ? "IgnorePostCasting" : "notIgnorePostCasting")); continue; }
                int gt = (int)Math.Round(30 * p.A.GlobalCooldown);
                if (p.A.PostTicks < gt && p.A.GlobalCooldown > 0) {
                    bool sameSlotFamily = p.A.TypeId == c.A.TypeId || p.A.AbilityNext == c.A.TypeId || c.A.AbilityNext == p.A.TypeId;
                    Inc(c.A.IgnoreGlobalCooldown ? shortPostIgn : sameSlotFamily ? shortPost : shortPostOther, Math.Min(20, c.F - p.R));
                    if (!c.A.IgnoreGlobalCooldown && !sameSlotFamily && c.F - p.R <= 10) Inc(shortPostWho, p.A.Name + "(P" + p.A.PostTicks + ")->" + c.A.Name + " +" + (c.F - p.R));
                }
                if (c.A.IgnoreGlobalCooldown) continue;
                if (p.A.GlobalCooldown <= 0) { n0++; Inc(hist0, Math.Min(12, c.F - pe)); continue; }
                n++;
                int g = (int)Math.Round(30 * p.A.GlobalCooldown);
                Inc(hist["fromCastStart"], Math.Min(12, (c.F - 1) - (p.F - 1 + g)));
                Inc(hist["fromRelease"], Math.Min(12, (c.F - 1) - (p.R + g)));
                Inc(hist["postEnd"], Math.Min(12, c.F - pe));
            }
        }
        j.V("pairs", n).V("startsDuringPreviousPostCast", cancel);
        foreach (var kv in hist) j.V(kv.Key + "Margin", kv.Value).V(kv.Key + "Violations", kv.Value.Where(x => x.Key < 0).Sum(x => x.Value));
        j.V("pairsAfterGcd0Ability_postMargin", hist0).V("pairsAfterGcd0Ability", n0);
        j.V("firstPostShorterThanGcd_F2minusR1_sameAbilityOrChain", shortPost).V("firstPostShorterThanGcd_F2minusR1_otherAbility", shortPostOther).V("otherAbilityPairsWithin10", shortPostWho).V("firstPostShorterThanGcd_F2minusR1_secondIgnoresGcd", shortPostIgn);
        j.Close();
    }

    // Chain: was the cast the linked ability (AbilityNext of the previous link of the slot) or the base? Score reset rules.
    static void ChainExperiment(J j, List<KeyValuePair<Owner, List<Cast>>> owners) {
        j.Open("chainResetAnalysis");
        j.V("method", "For each cast of a chain slot after a previous cast of the same slot whose AbilityNext differs from the slot base: linked = cast ability equals previous AbilityNext. Rule 'linked iff gap <= W' scored for clocks (from previous start / release / post end, to this start) and W = previous link's AbilityResetTime, with/without 'another slot cast in between resets'.");
        var rows = new List<object[]>();
        foreach (var kv in owners) {
            var sys = AbilitySystem.ForCharacter(lib, kv.Key.Champ);
            var cs = kv.Value.Where(c => c.Released && c.Press > 0).OrderBy(c => c.Press).ToList();
            var lastBySlot = new Dictionary<int, Cast>(); Cast prevAny = null;
            foreach (var c in cs) {
                var slot = sys.ResolveSlot(c.A.TypeId);
                if (slot != null && IsChainMember(slot, c.A)) {
                    Cast p; if (lastBySlot.TryGetValue(slot.Index, out p) && IsChainMember(slot, p.A) && p.A.AbilityNext != 0 && p.A.AbilityNext != slot.Base.TypeId) {
                        bool linked = c.A.TypeId == p.A.AbilityNext; bool basec = c.A.TypeId == slot.Base.TypeId;
                        if (linked || basec) rows.Add(new object[] { linked, (c.Press - 1) - (p.Press - 1), (c.Press - 1) - p.R, (c.Press - 1) - (p.RecEnd > 0 ? p.RecEnd : p.R), (int)Math.Round(30 * p.A.AbilityResetTime), prevAny != p, c.A.Name });
                    }
                    lastBySlot[slot.Index] = c;
                }
                prevAny = c;
            }
        }
        j.V("pairs", rows.Count).V("linked", rows.Count(r => (bool)r[0]));
        var names = new[] { "fromPrevStart", "fromPrevRelease", "fromPrevPostEnd" };
        for (int k = 0; k < 3; k++) foreach (var other in new[] { false, true }) foreach (var off in new[] { -6, -3, 0, 3, 6, 9, 12 }) {
            int ok = rows.Count(r => (bool)r[0] == ((int)r[1 + k] <= (int)r[4] + off && !(other && (bool)r[5])));
            j.V(names[k] + (other ? "+otherSlotResets" : "") + " W" + (off >= 0 ? "+" : "") + off, Pct(ok, rows.Count));
        }
        // linked-gap / unlinked-gap ranges from release
        j.V("linkedGapFromRelease_minus_W", rows.Where(r => (bool)r[0]).GroupBy(r => Math.Max(-40, Math.Min(40, ((int)r[2] - (int)r[4]) / 5 * 5))).ToDictionary(g => g.Key, g => g.Count()));
        j.V("unlinkedGapFromRelease_minus_W", rows.Where(r => !(bool)r[0]).GroupBy(r => Math.Max(-40, Math.Min(40, ((int)r[2] - (int)r[4]) / 5 * 5))).ToDictionary(g => g.Key, g => g.Count()));
        j.V("unlinkedWithOtherSlotBetween", rows.Count(r => !(bool)r[0] && (bool)r[5])).V("unlinkedNoOtherSlotBetween", rows.Count(r => !(bool)r[0] && !(bool)r[5]));
        j.V("linkedWithOtherSlotBetween", rows.Count(r => (bool)r[0] && (bool)r[5]));
        // per ability breakdown of unlinked within W (from release)
        j.V("unlinkedWithinWByAbility", rows.Where(r => !(bool)r[0] && (int)r[2] <= (int)r[4]).GroupBy(r => (string)r[6]).ToDictionary(g => g.Key, g => g.Count()));
        j.V("linkedBeyondWByAbility", rows.Where(r => (bool)r[0] && (int)r[2] > (int)r[4]).GroupBy(r => (string)r[6]).ToDictionary(g => g.Key, g => g.Count()));
        j.Close();
    }

    // Charges: the tightest windows of k consecutive casts bound the recharge period.
    static void ChargeBursts(J j, List<KeyValuePair<Owner, List<Cast>>> owners) {
        var by = new Dictionary<string, List<int>>(); int oi = 0;
        foreach (var kv in owners) { oi++;
            foreach (var g in kv.Value.Where(c => c.Released && c.A.MaxCharges > 0).GroupBy(c => c.A.Name)) {
                var ts = g.Select(c => c.R).OrderBy(x => x).ToList();
                List<int> l; if (!by.TryGetValue(g.Key, out l)) by[g.Key] = l = new List<int>();
                l.AddRange(ts.Select(t => t + 100000 * oi)); // keep owners separate by offset
            }
        }
        j.Open("chargeWindows");
        foreach (var kv in by) {
            var def = owners.SelectMany(o => o.Value).First(c => c.A.Name == kv.Key).A;
            var ts = kv.Value.OrderBy(x => x).ToList(); var d = new Dictionary<string, double> { { "maxCharges", def.MaxCharges }, { "cooldownTicks", 30 * def.Cooldown }, { "releases", ts.Count } };
            for (int k = 1; k <= 6; k++) {
                int best = int.MaxValue; for (int i = 0; i + k < ts.Count; i++) { int span = ts[i + k] - ts[i]; if (span < 50000) best = Math.Min(best, span); }
                if (best != int.MaxValue) d["minSpan" + (k + 1) + "casts"] = best;
            }
            j.V(kv.Key, d);
        }
        j.Close();
    }
}
