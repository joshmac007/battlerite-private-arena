// Shared helpers for the feel audit tools (specs/feel.md).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DataHost.Feel
{
    public static class FeelCommon
    {
        public static readonly Dictionary<string, NetworkSchema> Cache = new Dictionary<string, NetworkSchema>(StringComparer.OrdinalIgnoreCase);

        /// <summary>v409 data folder: dataserver/data/v409, else Old\409.</summary>
        public static string V409Dir()
        {
            string exeDir = Path.GetDirectoryName(typeof(FeelCommon).Assembly.Location);
            string local = Path.GetFullPath(Path.Combine(exeDir, @"..\data\v409"));
            return File.Exists(Path.Combine(local, "NetworkStructure.bin")) ? local : Path.Combine(RetailPaths.GameRoot, @"Old\409");
        }

        /// <summary>Schema for a replay: private recordings (…\client-N\Battlerite\ClientReplays\x) use that client's data,
        /// retail files by header GameplayVersion (409 -> v409 data, else installed v410).</summary>
        public static NetworkSchema SchemaFor(string replay, string dataOverride = null)
        {
            string key; Func<NetworkSchema> mk;
            if (dataOverride != null) { key = dataOverride; mk = () => NetworkSchema.LoadClient(dataOverride); }
            else
            {
                string clientDir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(replay))));
                bool priv = Path.GetFileName(clientDir ?? "").StartsWith("client-", StringComparison.OrdinalIgnoreCase)
                            && File.Exists(Path.Combine(clientDir, @"Battlerite\NetworkStructure.bin"));
                if (priv) { key = clientDir; mk = () => NetworkSchema.LoadClient(clientDir); }
                else
                {
                    int v = ReplayReader.ReadHeader(replay).GameplayVersion;
                    if (v == 409) { key = "v409"; mk = () => NetworkSchema.LoadClient(V409Dir(), new NetworkSchemaOptions { GameplayVersion = 409 }); }
                    else { key = "v410"; mk = () => NetworkSchema.Default; }
                }
            }
            NetworkSchema s;
            lock (Cache) { if (!Cache.TryGetValue(key, out s)) Cache[key] = s = mk(); }
            return s;
        }

        public static bool IsPrivate(string replay) { return replay.IndexOf("client-", StringComparison.OrdinalIgnoreCase) >= 0 && replay.IndexOf("mixed", StringComparison.OrdinalIgnoreCase) >= 0; }

        // ---- distribution helpers
        public static double Pct(List<double> xs, double p)
        {
            if (xs.Count == 0) return double.NaN;
            var s = xs.OrderBy(x => x).ToList();
            double i = p * (s.Count - 1); int lo = (int)Math.Floor(i), hi = (int)Math.Ceiling(i);
            return s[lo] + (s[hi] - s[lo]) * (i - lo);
        }
        public static Dictionary<string, object> Dist(List<double> xs, int digits = 4)
        {
            var d = new Dictionary<string, object>();
            d["n"] = xs.Count;
            if (xs.Count == 0) return d;
            double mean = xs.Average(); double sd = Math.Sqrt(xs.Sum(x => (x - mean) * (x - mean)) / Math.Max(1, xs.Count - 1));
            d["mean"] = Math.Round(mean, digits); d["sd"] = Math.Round(sd, digits);
            foreach (var p in new[] { 0.01, 0.05, 0.25, 0.5, 0.75, 0.95, 0.99 }) d["p" + (int)Math.Round(p * 100)] = Math.Round(Pct(xs, p), digits);
            d["min"] = Math.Round(xs.Min(), digits); d["max"] = Math.Round(xs.Max(), digits);
            return d;
        }
        /// <summary>Histogram of values rounded to bin (string keys, sorted numerically, top N by count kept).</summary>
        public static Dictionary<string, object> Hist(IEnumerable<double> xs, double bin, int top = 40)
        {
            var h = new Dictionary<double, int>();
            foreach (var x in xs) { double k = Math.Round(Math.Round(x / bin) * bin, 6); h[k] = h.ContainsKey(k) ? h[k] + 1 : 1; }
            var keep = h.OrderByDescending(kv => kv.Value).Take(top).OrderBy(kv => kv.Key);
            var d = new Dictionary<string, object>();
            foreach (var kv in keep) d[kv.Key.ToString("0.######")] = kv.Value;
            return d;
        }
        public static Dictionary<string, object> HistInt(IEnumerable<int> xs, int top = 40)
        {
            var d = new Dictionary<string, object>();
            foreach (var g in xs.GroupBy(x => x).OrderByDescending(g => g.Count()).Take(top).OrderBy(g => g.Key)) d[g.Key.ToString()] = g.Count();
            return d;
        }
    }
}
