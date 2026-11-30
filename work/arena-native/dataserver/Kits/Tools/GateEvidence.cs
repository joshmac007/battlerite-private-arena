// GateEvidence: shared replay selection and per-version tallies for the champion kit gates (compiled into every <Champion>Gate.exe by
// build_common.ps1 Build-Kit; never into a kit DLL).
//
// Replay sets: v409 recordings (installed ClientReplays + Old\409\ClientReplays) decode with the v409 schema (dataserver/data/v409); v410
// recordings decode with the retail schema (NetworkSchema.Default). Extra folders (`--replays-dir <dir>[,<dir>]`, repeatable; e.g. a friend's
// recordings of the same matches) are scanned too and sorted into a set by their header GameplayVersion. Recordings with the same file name in
// two folders are kept once (installed wins), except files from --replays-dir: a friend's copy shares the timestamp name but is another client's
// view, so it is always kept.
//
// Tallies: a gate's Tally.Add calls GateEvidence.Record(key, pass); Record files the check under the current recording's version
// (GateEvidence.Version, set per recording). Kit-table totals per version come from Row(keys) calls in the gate's kit-table loop.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DataHost;
using Gameplay;

namespace DataHost.KitGates
{
    public static class GateEvidence
    {
        /// <summary>GameplayVersion of the recording being replayed (409 or 410).</summary>
        public static int Version = 409;
        public static readonly int[] Versions = { 409, 410 };
        static readonly Dictionary<int, SortedDictionary<string, int[]>> ByVer = new Dictionary<int, SortedDictionary<string, int[]>>();
        static readonly Dictionary<int, int[]> Kit = new Dictionary<int, int[]>();
        static readonly Dictionary<int, HashSet<string>> Recs = new Dictionary<int, HashSet<string>>();
        public static readonly List<string> ExtraDirs = new List<string>();

        public static void Record(string key, bool pass)
        {
            SortedDictionary<string, int[]> d; if (!ByVer.TryGetValue(Version, out d)) ByVer[Version] = d = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            int[] c; if (!d.TryGetValue(key, out c)) d[key] = c = new int[2]; c[0]++; if (pass) c[1]++;
        }

        /// <summary>Marks a recording as evidence of its version (call when the champion was found in it).</summary>
        public static void Used(string file, int version)
        {
            var set = SetOf(file);
            string recording = set.StartsWith("extra") ? Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(file))) + "\\" + Path.GetFileName(file) : Path.GetFileName(file);
            HashSet<string> s; if (!Recs.TryGetValue(version, out s)) Recs[version] = s = new HashSet<string>(StringComparer.OrdinalIgnoreCase); s.Add(recording);
        }

        /// <summary>Kit-table row: adds the per-version counts of these keys (same keys the gate sums for the row).</summary>
        public static void Row(IEnumerable<string> keys)
        {
            foreach (var v in Versions)
            {
                SortedDictionary<string, int[]> d; if (!ByVer.TryGetValue(v, out d)) continue;
                int[] k; if (!Kit.TryGetValue(v, out k)) Kit[v] = k = new int[2];
                foreach (var key in keys) { int[] c; if (d.TryGetValue(key, out c)) { k[0] += c[0]; k[1] += c[1]; } }
            }
        }

        static object Rate(int p, int n) { return n == 0 ? (object)null : Math.Round(100.0 * p / n, 2); }

        /// <summary>Report section: kit-table and all-attributed totals per version and combined (all-attributed skips "(...)" bookkeeping rows).</summary>
        public static Dictionary<string, object> Summary()
        {
            var res = new Dictionary<string, object>();
            int kn = 0, kp = 0, an = 0, ap = 0, rc = 0;
            foreach (var v in Versions)
            {
                int[] k; Kit.TryGetValue(v, out k); k = k ?? new int[2];
                SortedDictionary<string, int[]> d; ByVer.TryGetValue(v, out d);
                int n = 0, p = 0; if (d != null) foreach (var kv in d) if (!kv.Key.StartsWith("(")) { n += kv.Value[0]; p += kv.Value[1]; }
                HashSet<string> rs; Recs.TryGetValue(v, out rs);
                res["v" + v] = new Dictionary<string, object> { { "recordings", rs != null ? rs.OrderBy(x => x).ToList() : new List<string>() }, { "kitTableChecks", k[0] }, { "kitTablePass", k[1] }, { "kitTableRate", Rate(k[1], k[0]) }, { "allAttributedChecks", n }, { "allAttributedPass", p }, { "allAttributedRate", Rate(p, n) }, { "checks", d != null ? d.ToDictionary(kv => kv.Key, kv => (object)(kv.Value[1] + "/" + kv.Value[0])) : new Dictionary<string, object>() } };
                kn += k[0]; kp += k[1]; an += n; ap += p; rc += rs != null ? rs.Count : 0;
            }
            res["replaysDirs"] = ExtraDirs.ToList();
            res["extraRecordings"] = ExtraDecisions.ToList();
            res["combined"] = new Dictionary<string, object> { { "recordings", rc }, { "kitTableChecks", kn }, { "kitTablePass", kp }, { "kitTableRate", Rate(kp, kn) }, { "allAttributedChecks", an }, { "allAttributedPass", ap }, { "allAttributedRate", Rate(ap, an) } };
            return res;
        }

        /// <summary>One line per version for the console: "kit table v409 a/b (r%)  v410 c/d (s%)  combined e/f (t%)".</summary>
        public static string Line()
        {
            var parts = new List<string>(); int kn = 0, kp = 0;
            foreach (var v in Versions) { int[] k; Kit.TryGetValue(v, out k); k = k ?? new int[2]; kn += k[0]; kp += k[1]; parts.Add("v" + v + " " + k[1] + "/" + k[0] + " (" + (Rate(k[1], k[0]) ?? "-") + "%)"); }
            parts.Add("combined " + kp + "/" + kn + " (" + (Rate(kp, kn) ?? "-") + "%)");
            return "kit table by version: " + string.Join("  ", parts);
        }

        /// <summary>Parses `--replays-dir a[,b]` (repeatable) into ExtraDirs. Returns the option names a gate must skip as positional values.</summary>
        public static void ParseArgs(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--replays-dir") foreach (var d in args[i + 1].Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)) if (!ExtraDirs.Contains(d)) ExtraDirs.Add(d);
        }
        public static bool IsOption(string a) { return a == "--replays-dir"; }

        /// <summary>dataserver/data/replays-archive: copies of retail recordings the game has rotated out of ClientReplays (it keeps the 50
        /// newest). Searched right after the installed folder, so a gate keeps its evidence after new matches are recorded.</summary>
        public static string ArchiveDir { get { return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\replays-archive")); } }

        /// <summary>The base folders every gate searches: installed ClientReplays, the archive, Old\409\ClientReplays.</summary>
        public static string[] BaseDirs(string root) { return new[] { RetailPaths.Replays, ArchiveDir, Path.Combine(root, @"Old\409\ClientReplays") }; }
        const int BaseDirCount = 3;

        /// <summary>Recordings of the base folders (installed first, then archive copies of files no longer installed), sorted by name.</summary>
        public static List<string> BaseFiles(string root, bool withOld409)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var res = new List<string>();
            foreach (var d in BaseDirs(root).Take(withOld409 ? 3 : 2)) { if (!Directory.Exists(d)) continue; foreach (var f in Directory.GetFiles(d, "*.clientreplay")) if (seen.Add(Path.GetFileName(f))) res.Add(f); }
            return res.OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The standard folders: the base folders, then every --replays-dir.</summary>
        public static List<string> Dirs(string root)
        {
            var l = new List<string>(BaseDirs(root));
            foreach (var d in ExtraDirs) { if (Directory.Exists(d)) l.Add(d); else Console.Error.WriteLine("--replays-dir " + d + " not found"); }
            return l;
        }

        /// <summary>Header identity of a recording: MatchIdAsArray (hex; same for every client's recording of one match), the recording
        /// client's user (LocalUserId) and its champion type (the user whose id is LocalUserId).</summary>
        public sealed class Meta { public string File, MatchId, Set, MatchType; public int Version, LocalHero; public int[] Heroes = new int[0]; public bool Extra; }
        static readonly Dictionary<string, Meta> metaCache = new Dictionary<string, Meta>(StringComparer.OrdinalIgnoreCase);
        public static Meta MetaOf(string file)
        {
            Meta m; if (metaCache.TryGetValue(file, out m)) return m;
            m = new Meta { File = file, Set = SetOf(file) }; metaCache[file] = m;
            ReplayHeaderInfo h; try { h = ReplayReader.ReadHeader(file); } catch { m.Version = -1; return m; }
            m.Version = h.GameplayVersion; m.Heroes = h.ChampionIds ?? new int[0]; m.MatchType = h.MatchType;
            try
            {
                var raw = h.Raw; var rt = raw.GetType();
                var idf = rt.GetField("MatchIdAsArray"); var bytes = idf != null ? idf.GetValue(raw) as byte[] : null;
                if (bytes != null && bytes.Any(b => b != 0)) m.MatchId = BitConverter.ToString(bytes).Replace("-", "");
                var lf = rt.GetField("LocalUserId"); string local = lf != null ? Convert.ToString(lf.GetValue(raw)) : null;
                var uf = rt.GetField("Users");
                if (local != null && uf != null)
                    foreach (var u in (System.Collections.IEnumerable)uf.GetValue(raw))
                    {
                        if (u == null) continue;
                        var fs = u.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        var idField = fs.FirstOrDefault(f => f.FieldType.Name.Contains("Id") && Convert.ToString(f.GetValue(u)).StartsWith("{ Id:"));
                        var heroField = fs.FirstOrDefault(f => f.FieldType == typeof(Gameplay.GameObjects.GameObjectTypeId));
                        if (idField == null || heroField == null) continue;
                        if (Convert.ToString(idField.GetValue(u)) == local) m.LocalHero = ((Gameplay.GameObjects.GameObjectTypeId)heroField.GetValue(u)).Id;
                    }
            }
            catch { }
            return m;
        }

        /// <summary>Decisions of the last Find about --replays-dir recordings (for the report): kept as a new match, replaced a base recording of
        /// the same match (the extra one is the gate champion's own client: owner-only fields), or dropped as a duplicate perspective.</summary>
        public static readonly List<object> ExtraDecisions = new List<object>();

        /// <summary>Every v409/v410 recording whose header lists the champion (championId; 0 = no header filter), installed folder first,
        /// filtered by name fragments (null = all), versions in `versions` (default 409 and 410). Base folders (installed, Old 9) keep the
        /// file-name dedupe they always had. A --replays-dir recording of a match already in the base set (same MatchIdAsArray) is not
        /// counted twice: it replaces the base recording when its recording client played the gate champion and the base client did not (the
        /// gate then reads that champion's owner-only fields), otherwise it is dropped. Extra recordings of matches not in the base set are added.</summary>
        /// <param name="baseV409">The gate's own v409 selection from the base folders (its historical recording list); when given, base folders
        /// contribute only v410 recordings and the v409 base set is exactly this list (keeps v409 totals identical).</param>
        public static List<string> Find(string root, int championId, string[] filter, int[] versions = null, List<string> baseV409 = null)
        {
            versions = versions ?? Versions;
            ExtraDecisions.Clear();
            var res = new List<string>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var byMatch = new Dictionary<string, int>(); // match id -> index in res
            if (baseV409 != null)
                foreach (var f in baseV409) { var m = MetaOf(f); if (m.MatchId != null && !byMatch.ContainsKey(m.MatchId)) byMatch[m.MatchId] = res.Count; res.Add(f); names.Add(Path.GetFileName(f)); }
            var dirs = Dirs(root);
            for (int di = 0; di < dirs.Count; di++)
            {
                bool extra = di >= BaseDirCount;
                if (!Directory.Exists(dirs[di])) continue;
                foreach (var f in Directory.GetFiles(dirs[di], "*.clientreplay").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (!extra && !names.Add(Path.GetFileName(f))) continue;
                    if (filter != null && !filter.Any(x => Path.GetFileName(f).Contains(x) || f.Equals(x, StringComparison.OrdinalIgnoreCase))) continue;
                    var m = MetaOf(f); m.Extra = extra;
                    if (!versions.Contains(m.Version)) continue;
                    if (!extra && baseV409 != null && m.Version == 409) continue;
                    // the header lists the champions picked at the start; a TRAINING recording can switch champion later (and some headers list none)
                    if (championId != 0 && !m.Heroes.Contains(championId) && m.MatchType != "TRAINING" && m.Heroes.Length > 0) continue;
                    int at;
                    if (extra && m.MatchId != null && byMatch.TryGetValue(m.MatchId, out at))
                    {
                        var b = MetaOf(res[at]);
                        bool swap = championId != 0 && m.LocalHero == championId && b.LocalHero != championId;
                        ExtraDecisions.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(f) }, { "folder", Path.GetDirectoryName(f) }, { "version", m.Version }, { "sameMatchAs", Path.GetFileName(res[at]) },
                            { "decision", swap ? "replaces (its client played the champion: owner-only fields)" : "dropped (duplicate perspective of a counted match)" } });
                        if (swap) res[at] = f;
                        continue;
                    }
                    if (extra) ExtraDecisions.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(f) }, { "folder", Path.GetDirectoryName(f) }, { "version", m.Version }, { "decision", "new match" + (m.MatchId == null ? " (no match id)" : "") } });
                    if (m.MatchId != null && !byMatch.ContainsKey(m.MatchId)) byMatch[m.MatchId] = res.Count;
                    res.Add(f);
                }
            }
            return res;
        }

        /// <summary>Champion type id by retail type name (header ChampionIds hold champion type ids).</summary>
        public static int ChampionId(RetailCatalog cat, string typeName) { var t = cat.Types.FirstOrDefault(x => x.Name == typeName); return t != null ? t.Id : 0; }

        /// <summary>Args to forward to child gate processes (--alternatives): the --replays-dir folders.</summary>
        public static string[] ForwardArgs() { return ExtraDirs.Count == 0 ? new string[0] : new[] { "--replays-dir", string.Join(",", ExtraDirs) }; }

        /// <summary>True when the recording client played this champion type (owner-only fields such as AbilityStateSystem are its own).</summary>
        public static bool RecorderPlays(string file, int championId) { return MetaOf(file).LocalHero == championId; }

        /// <summary>Header GameplayVersion of a recording (-1 unreadable).</summary>
        public static int VersionOf(string file) { try { return ReplayReader.ReadHeader(file).GameplayVersion; } catch { return -1; } }

        /// <summary>Schema for a recording: v410 = retail NetworkSchema.Default; v409 = the gate's v409 schema (loaded lazily by `load409`).</summary>
        public static NetworkSchema SchemaFor(int version, Func<NetworkSchema> load409)
        {
            if (version == 410) return NetworkSchema.Default;
            if (v409 == null) v409 = load409();
            return v409;
        }
        static NetworkSchema v409;

        /// <summary>Label for the report: "installed", "Old\409 extra" or "extra: <dir>".</summary>
        public static string SetOf(string file)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(file));
            if (string.Equals(dir, Path.GetFullPath(RetailPaths.Replays), StringComparison.OrdinalIgnoreCase)) return "installed";
            if (dir.EndsWith(@"Old\409\ClientReplays", StringComparison.OrdinalIgnoreCase)) return "Old\\409 extra";
            if (string.Equals(dir, ArchiveDir, StringComparison.OrdinalIgnoreCase)) return "archive (rotated out of ClientReplays)";
            return "extra: " + dir;
        }
    }
}
