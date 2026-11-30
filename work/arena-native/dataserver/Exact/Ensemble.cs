// Interval / ensemble evaluator: re-run a replay check with seeds drawn from the quantization intervals of every wire-seeded
// input and classify a raw failure as
//   noise : some admissible seed (inside every input's interval) reproduces the recorded outcome,
//   real  : none of the tried admissible seeds does (center, axis extremes, corners, random interior points).
// "real" is a search result, not a proof; Tried says how many admissible seeds were run. Outcomes that are a tick or a value
// also record the range the ensemble produced, so a recorded value outside that range is a strong real verdict.
using System;
using System.Collections.Generic;
using System.Linq;

namespace DataHost.Exact
{
    public enum DimKind { Scalar, Angle }

    public sealed class Dim
    {
        public string Name; public DimKind Kind; public double Lo, Hi, Nominal;
        public bool Degenerate { get { return Hi - Lo <= 1e-12; } }
        public override string ToString() { return Name + "[" + Lo.ToString("0.#####") + "," + Hi.ToString("0.#####") + "]"; }
    }

    /// <summary>The admissible seed box of one check: a list of named dimensions.</summary>
    public sealed class SeedSpace
    {
        public readonly List<Dim> Dims = new List<Dim>();
        readonly Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.Ordinal);
        public int Count { get { return Dims.Count; } }
        public int Free { get { return Dims.Count(d => !d.Degenerate); } }

        public SeedSpace Add(string name, QInterval q)
        {
            return AddRaw(name, DimKind.Scalar, q.Lo, q.Hi, q.Decoded);
        }
        public SeedSpace AddRaw(string name, DimKind kind, double lo, double hi, double nominal)
        {
            if (index.ContainsKey(name)) throw new ArgumentException("duplicate dim " + name);
            index[name] = Dims.Count; Dims.Add(new Dim { Name = name, Kind = kind, Lo = lo, Hi = hi, Nominal = nominal });
            return this;
        }
        /// <summary>A 2D vector field as two scalar dims name.x / name.y.</summary>
        public SeedSpace AddVec(string name, QInterval x, QInterval y) { Add(name + ".x", x); return Add(name + ".y", y); }
        /// <summary>A unit direction: one angle dim over the arc of the unit circle inside the component box (falls back to
        /// the box as two scalar dims when the box misses the circle).</summary>
        public SeedSpace AddDir(string name, QInterval x, QInterval y)
        {
            double lo, hi;
            if (WireQuant.UnitArc(x, y, out lo, out hi)) return AddRaw(name + ".angle", DimKind.Angle, lo, hi, Math.Atan2(y.Decoded, x.Decoded));
            return AddVec(name, x, y);
        }
        /// <summary>Prior knowledge: when an independently known server value (e.g. a data constant the server syncs unmodified)
        /// lies inside the dim's interval, the dim collapses to it. Narrows the admissible set (stricter noise test). Returns
        /// whether the pin applied.</summary>
        public bool Pin(string name, double value, string why)
        {
            int i = IndexOf(name); if (i < 0) return false;
            var d = Dims[i];
            if (value < d.Lo || value > d.Hi) { Notes.Add(name + ": " + why + " " + value.ToString("R") + " outside wire interval, not pinned"); return false; }
            d.Lo = d.Hi = value; Notes.Add(name + " pinned to " + why + " " + value.ToString("R"));
            return true;
        }
        public readonly List<string> Notes = new List<string>();
        public bool Has(string name) { return index.ContainsKey(name); }
        public int IndexOf(string name) { int i; return index.TryGetValue(name, out i) ? i : -1; }

        /// <summary>Seed points in search order: center, one-axis extremes, box corners (all when 2^free &lt;= maxCorners,
        /// else random corners), then uniform interior points.</summary>
        public IEnumerable<Seed> Points(int random, int maxCorners, int rngSeed)
        {
            int n = Dims.Count;
            var rng = new Random(rngSeed);
            Func<Func<int, double>, Seed> mk = f => { var v = new double[n]; for (int i = 0; i < n; i++) v[i] = f(i); return new Seed(this, v); };
            yield return mk(i => 0.5 * (Dims[i].Lo + Dims[i].Hi));
            var free = Enumerable.Range(0, n).Where(i => !Dims[i].Degenerate).ToList();
            foreach (int j in free)
            {
                int jj = j;
                yield return mk(i => i == jj ? Dims[i].Lo : 0.5 * (Dims[i].Lo + Dims[i].Hi));
                yield return mk(i => i == jj ? Dims[i].Hi : 0.5 * (Dims[i].Lo + Dims[i].Hi));
            }
            if (free.Count > 0)
            {
                if (free.Count <= 20 && (1L << free.Count) <= maxCorners)
                    for (long m = 0; m < (1L << free.Count); m++)
                    {
                        long mm = m;
                        yield return mk(i => { int k = free.IndexOf(i); return k < 0 ? Dims[i].Lo : ((mm >> k) & 1) == 0 ? Dims[i].Lo : Dims[i].Hi; });
                    }
                else
                    for (int c = 0; c < maxCorners; c++)
                        yield return mk(i => rng.Next(2) == 0 ? Dims[i].Lo : Dims[i].Hi);
                for (int c = 0; c < random; c++)
                    yield return mk(i => Dims[i].Lo + rng.NextDouble() * (Dims[i].Hi - Dims[i].Lo));
            }
        }

        public object ToJson()
        {
            var l = Dims.Select(d => (object)new Dictionary<string, object> { { "dim", d.Name }, { "lo", Math.Round(d.Lo, 6) }, { "hi", Math.Round(d.Hi, 6) }, { "nominal", Math.Round(d.Nominal, 6) } }).ToList();
            foreach (var n in Notes) l.Add(n);
            return l;
        }
    }

    /// <summary>One admissible seed. Unknown names fall back to the caller's default (the decoded value).</summary>
    public sealed class Seed
    {
        readonly SeedSpace space; readonly double[] v;
        public Seed(SeedSpace s, double[] values) { space = s; v = values; }
        public double Get(string name, double fallback) { int i = space.IndexOf(name); return i < 0 ? fallback : v[i]; }
        public float F(string name, double fallback) { return (float)Get(name, fallback); }
        /// <summary>Vector field: name.x / name.y dims, else name.angle (unit vector), else the fallback.</summary>
        public MathCore.Vector2 Vec(string name, MathCore.Vector2 fallback)
        {
            int a = space.IndexOf(name + ".angle");
            if (a >= 0) return new MathCore.Vector2((float)Math.Cos(v[a]), (float)Math.Sin(v[a]));
            return new MathCore.Vector2((float)Get(name + ".x", fallback.X), (float)Get(name + ".y", fallback.Y));
        }
        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < v.Length; i++) d[space.Dims[i].Name] = Math.Round(v[i], 6);
            return d;
        }
    }

    public enum Verdict { Pass, Noise, Real, NotEvaluated }

    public sealed class EnsembleResult
    {
        public Verdict Verdict; public int Tried, FreeDims; public Seed Witness; public string Note;
        public double? OutcomeMin, OutcomeMax;     // e.g. predicted tick range over the seeds tried
        public Dictionary<string, int> Outcomes = new Dictionary<string, int>(StringComparer.Ordinal);
        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object> { { "verdict", Verdict.ToString().ToLowerInvariant() }, { "seedsTried", Tried }, { "freeDims", FreeDims } };
            if (OutcomeMin.HasValue) d["outcomeRange"] = new[] { OutcomeMin.Value, OutcomeMax.Value };
            if (Outcomes.Count > 0) d["outcomes"] = Outcomes.OrderByDescending(x => x.Value).Take(6).ToDictionary(x => x.Key, x => (object)x.Value);
            if (Witness != null) d["witness"] = Witness.ToJson();
            if (Note != null) d["note"] = Note;
            return d;
        }
    }

    public static class Ensemble
    {
        public static int RandomSamples = 48, MaxCorners = 64;

        /// <summary>Search the seed space. <paramref name="eval"/> returns (reproduces recorded outcome, outcome label, numeric
        /// outcome or NaN). Stops at the first reproducing seed.</summary>
        public static EnsembleResult Search(SeedSpace space, Func<Seed, Tuple<bool, string, double>> eval, int rngSeed = 12345)
        {
            var r = new EnsembleResult { FreeDims = space.Free, Verdict = Verdict.Real };
            if (space.Free == 0) { r.Note = "no quantized seed input"; }
            foreach (var s in space.Points(space.Free == 0 ? 0 : RandomSamples, space.Free == 0 ? 0 : MaxCorners, rngSeed))
            {
                r.Tried++;
                Tuple<bool, string, double> o;
                try { o = eval(s); }
                catch (Exception ex) { o = Tuple.Create(false, "exception:" + ex.GetBaseException().GetType().Name, double.NaN); }
                if (o.Item2 != null) { int c; r.Outcomes.TryGetValue(o.Item2, out c); r.Outcomes[o.Item2] = c + 1; }
                if (!double.IsNaN(o.Item3)) { r.OutcomeMin = Math.Min(r.OutcomeMin ?? double.MaxValue, o.Item3); r.OutcomeMax = Math.Max(r.OutcomeMax ?? double.MinValue, o.Item3); }
                if (o.Item1) { r.Verdict = Verdict.Noise; r.Witness = s; break; }
                if (space.Free == 0) break;
            }
            return r;
        }

        public static Tuple<bool, string, double> O(bool ok, string label, double value = double.NaN) { return Tuple.Create(ok, label, value); }
    }
}
