// Exact-gate bookkeeping: per family, per object type and per check counts of pass / noise-only fail / real fail, the list of
// real failures (the true work list) and the merge into outputs/Data host - exact gates.json (one section per family; every
// Exact*Gate.exe rewrites only its own section).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace DataHost.Exact
{
    public sealed class ExactTally
    {
        public readonly string Family;
        public string Owner;                                      // stream that owns the component (work list owner)
        readonly SortedDictionary<string, int[]> byCheck = new SortedDictionary<string, int[]>(StringComparer.Ordinal);       // [n, pass, noise, real, notEval]
        readonly SortedDictionary<string, int[]> byType = new SortedDictionary<string, int[]>(StringComparer.Ordinal);        // per object
        readonly SortedDictionary<string, SortedDictionary<string, int[]>> byTypeCheck = new SortedDictionary<string, SortedDictionary<string, int[]>>(StringComparer.Ordinal);
        readonly Dictionary<string, Verdict> objWorst = new Dictionary<string, Verdict>();
        readonly Dictionary<string, string> objType = new Dictionary<string, string>();
        public readonly List<Dictionary<string, object>> RealFailures = new List<Dictionary<string, object>>();
        public readonly List<Dictionary<string, object>> NoiseSamples = new List<Dictionary<string, object>>();
        public readonly Dictionary<string, object> Extra = new Dictionary<string, object>();
        public int MaxNoiseSamples = 40;
        readonly SortedDictionary<string, int> realClasses = new SortedDictionary<string, int>(StringComparer.Ordinal);

        public ExactTally(string family, string owner) { Family = family; Owner = owner; }

        static int Slot(Verdict v) { return v == Verdict.Pass ? 1 : v == Verdict.Noise ? 2 : v == Verdict.Real ? 3 : 4; }
        static void Bump(SortedDictionary<string, int[]> d, string k, Verdict v) { int[] c; if (!d.TryGetValue(k, out c)) d[k] = c = new int[5]; c[0]++; c[Slot(v)]++; }

        /// <summary>Record one check of one object. objectKey identifies the object (recording/entity/spawn); cls is the real
        /// failure class (grouping key of the work list), detail any JSON-able payload.</summary>
        public void Add(string objectKey, string type, string check, Verdict v, string cls = null, object detail = null, EnsembleResult e = null)
        {
            Bump(byCheck, check, v);
            SortedDictionary<string, int[]> tc; if (!byTypeCheck.TryGetValue(type, out tc)) byTypeCheck[type] = tc = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            Bump(tc, check, v);
            Verdict w; if (!objWorst.TryGetValue(objectKey, out w) || Rank(v) > Rank(w)) objWorst[objectKey] = v;
            objType[objectKey] = type;
            if (v == Verdict.Real)
            {
                string k = type + " | " + check + (cls != null ? " | " + cls : "");
                int c; realClasses.TryGetValue(k, out c); realClasses[k] = c + 1;
                var row = new Dictionary<string, object> { { "object", objectKey }, { "type", type }, { "check", check }, { "class", cls }, { "detail", detail } };
                if (e != null) row["ensemble"] = e.ToJson();
                RealFailures.Add(row);
            }
            else if (v == Verdict.Noise && NoiseSamples.Count < MaxNoiseSamples)
            {
                var row = new Dictionary<string, object> { { "object", objectKey }, { "type", type }, { "check", check }, { "class", cls }, { "detail", detail } };
                if (e != null) row["ensemble"] = e.ToJson();
                NoiseSamples.Add(row);
            }
        }
        static int Rank(Verdict v) { return v == Verdict.Pass ? 0 : v == Verdict.NotEvaluated ? 1 : v == Verdict.Noise ? 2 : 3; }

        static Dictionary<string, object> Row(int[] c)
        {
            return new Dictionary<string, object> { { "n", c[0] }, { "pass", c[1] }, { "noiseOnlyFail", c[2] }, { "realFail", c[3] }, { "notEvaluated", c[4] },
                { "rawFail", c[2] + c[3] + c[4] }, { "rawPassPct", Pct(c[1], c[0]) }, { "exactPassPct(pass+noise)", Pct(c[1] + c[2], c[0]) } };
        }
        static object Pct(int a, int n) { return n == 0 ? (object)null : Math.Round(100.0 * a / n, 2); }

        public int[] ObjectTotals()
        {
            var t = new int[5];
            foreach (var v in objWorst.Values) { t[0]++; t[Slot(v)]++; }
            return t;
        }
        public int[] CheckTotals()
        {
            var t = new int[5];
            foreach (var c in byCheck.Values) for (int i = 0; i < 5; i++) t[i] += c[i];
            return t;
        }

        public Dictionary<string, object> ToJson()
        {
            var perType = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var g in objWorst.GroupBy(kv => objType[kv.Key]))
            {
                var c = new int[5]; foreach (var kv in g) { c[0]++; c[Slot(kv.Value)]++; }
                var row = Row(c);
                row["checks"] = byTypeCheck[g.Key].ToDictionary(x => x.Key, x => (object)Row(x.Value));
                perType[g.Key] = row;
            }
            return new Dictionary<string, object>
            {
                { "owner", Owner },
                { "objects", Row(ObjectTotals()) },
                { "checks", Row(CheckTotals()) },
                { "byCheck", byCheck.ToDictionary(x => x.Key, x => (object)Row(x.Value)) },
                { "realFailureClasses", realClasses.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => (object)x.Value) },
                { "byObjectType", perType },
                { "realFailures", RealFailures },
                { "noiseSamples", NoiseSamples },
                { "extra", Extra },
            };
        }
    }

    public static class ExactReport
    {
        public const string Scope = "Exact gates (dataserver/Exact): every replay-seeded check of the Projectile, Cast, Strikes and Movement gates re-run as in the raw gate, then each raw failure re-run with seeds drawn inside the wire quantization intervals of its quantized inputs (retail truncation (int)(v*10^p) toward zero, clamped to the field range; precision/range from NetworkStructure.bin FieldDescriptors). noiseOnlyFail = some admissible seed reproduces the recorded outcome (the failure is measurement noise); realFail = no tried admissible seed does (a rule difference: the work list). Search order: interval centers, one-axis extremes, box corners, 48 random interior points. Unquantized inputs (float32 transform positions, world-clock milliseconds, ints, bools, ids) are exact and never perturbed.";

        /// <summary>Merge one family section into the shared report.</summary>
        public static void Write(string path, string family, Dictionary<string, object> section)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };
            Dictionary<string, object> root = null;
            if (File.Exists(path)) { try { root = js.DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>; } catch { root = null; } }
            root = root ?? new Dictionary<string, object>();
            root["scope"] = Scope;
            object fo; var fams = root.TryGetValue("families", out fo) ? fo as Dictionary<string, object> : null;
            fams = fams ?? new Dictionary<string, object>();
            section["generated"] = DateTime.Now.ToString("s");
            fams[family] = section;
            root["families"] = fams;
            // headline: per family raw vs real
            var head = new Dictionary<string, object>();
            foreach (var kv in fams.OrderBy(k => k.Key))
            {
                var s = kv.Value as Dictionary<string, object>; if (s == null) continue;
                object c, o; s.TryGetValue("checks", out c); s.TryGetValue("objects", out o);
                var cd = c as Dictionary<string, object>; var od = o as Dictionary<string, object>;
                if (cd == null) continue;
                head[kv.Key] = new Dictionary<string, object> {
                    { "checks", cd["n"] }, { "rawFail", cd["rawFail"] }, { "noiseOnlyFail", cd["noiseOnlyFail"] }, { "realFail", cd["realFail"] }, { "notEvaluated", cd["notEvaluated"] },
                    { "objects", od == null ? null : od["n"] }, { "objectsRawFail", od == null ? null : od["rawFail"] }, { "objectsRealFail", od == null ? null : od["realFail"] }, { "owner", s.ContainsKey("owner") ? s["owner"] : null } };
            }
            root["headline"] = head;
            var ordered = new Dictionary<string, object> { { "scope", root["scope"] }, { "headline", root["headline"] } };
            foreach (var kv in root) if (!ordered.ContainsKey(kv.Key)) ordered[kv.Key] = kv.Value;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Json(ordered, 0) + "\n", new UTF8Encoding(false));
        }

        // ---- JSON writer (indented; flat lists inline)
        public static string Json(object o, int ind) { var sb = new StringBuilder(); W(sb, o, ind); return sb.ToString(); }
        static void W(StringBuilder sb, object o, int ind)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string pad = new string(' ', ind + 1), endPad = new string(' ', ind);
            if (o == null) { sb.Append("null"); return; }
            if (o is string) { sb.Append(Q((string)o)); return; }
            if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
            if (o is double || o is float || o is decimal) { double d = Convert.ToDouble(o, inv); sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", inv)); return; }
            if (o is int || o is long || o is short || o is byte) { sb.Append(Convert.ToString(o, inv)); return; }
            var dict = o as System.Collections.IDictionary;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n"); bool first = true;
                foreach (System.Collections.DictionaryEntry kv in dict)
                {
                    if (!first) sb.Append(",\n"); first = false;
                    sb.Append(pad).Append(Q(Convert.ToString(kv.Key, inv))).Append(": "); W(sb, kv.Value, ind + 1);
                }
                sb.Append("\n").Append(endPad).Append("}"); return;
            }
            var list = o as System.Collections.IEnumerable;
            if (list != null)
            {
                var items = list.Cast<object>().ToList();
                if (items.Count == 0) { sb.Append("[]"); return; }
                bool flat = items.All(x => x == null || x is string || x.GetType().IsPrimitive || x is decimal);
                if (flat) { sb.Append("["); for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append(", "); W(sb, items[i], ind + 1); } sb.Append("]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append(",\n"); sb.Append(pad); W(sb, items[i], ind + 1); }
                sb.Append("\n").Append(endPad).Append("]"); return;
            }
            // anonymous / plain objects: public properties
            var props = o.GetType().GetProperties();
            if (props.Length > 0 && !(o is IFormattable))
            {
                var d = new Dictionary<string, object>(); foreach (var p in props) if (p.GetIndexParameters().Length == 0) d[p.Name] = p.GetValue(o, null);
                W(sb, d, ind); return;
            }
            sb.Append(Q(Convert.ToString(o, inv)));
        }
        static string Q(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s) { if (c == '"' || c == '\\') sb.Append('\\').Append(c); else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c); }
            return sb.Append('"').ToString();
        }
    }
}
