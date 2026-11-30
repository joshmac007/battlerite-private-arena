// ReplayScan.exe <typeRegex> [--v409] [--v410] [--max N] [--ctx]
// Prints every spawn of an entity whose type name matches, with its seen fields and nearby spawns/removals of the same owner.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DataHost;
using Gameplay;

static class ReplayScan
{
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)");
    static string Ref(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = IdRx.Match(v.ToString()); return m.Success && m.Groups[1].Value != "0" ? m.Groups[1].Value : null; }
    static int Main(string[] a) { RetailBoot.Install(); return Run(a); }
    static int Run(string[] a)
    {
        var rx = new Regex(a[0]);
        bool v409 = a.Contains("--v409"), v410 = a.Contains("--v410") || !v409; bool ctx = a.Contains("--ctx");
        int max = 400; int mi = Array.IndexOf(a, "--max"); if (mi >= 0) max = int.Parse(a[mi + 1]);
        var o = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        string game = RetailPaths.GameRoot;
        var jobs = new List<Tuple<string, NetworkSchema>>();
        if (v410) foreach (var f in Directory.GetFiles(RetailPaths.Replays, "*.clientreplay")) if (ReplayReader.ReadHeader(f).GameplayVersion == 410) jobs.Add(Tuple.Create(f, (NetworkSchema)null));
        if (v409)
        {
            string data = @"C:\Users\joshm\AppData\Local\Temp\claude\2e47f53e005704c4\daa15bf4-aec6-4e65-a477-86c4c49c9729\scratchpad\v409";
            var s = NetworkSchema.LoadClient(data, new NetworkSchemaOptions { GameplayVersion = 409 });
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in new[] { RetailPaths.Replays, Path.Combine(game, @"Old\409\ClientReplays") })
                if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "*.clientreplay")) if (seen.Add(Path.GetFileName(f)) && ReplayReader.ReadHeader(f).GameplayVersion == 409) jobs.Add(Tuple.Create(f, s));
        }
        int n = 0;
        foreach (var j in jobs)
        {
            var w = new ReplayWorld(j.Item1, j.Item2);
            var recent = new List<Tuple<int, string, string>>(); // tick, ownerIdx, desc
            var names = new Dictionary<int, string>();
            foreach (var t in w.Ticks())
            {
                foreach (var e in t.Spawned) { names[e.Index] = e.TypeName; recent.Add(Tuple.Create(t.Number, Ref(e, "Owner"), "+" + e.TypeName)); }
                foreach (var r in t.Removed) if (r.Final != null) recent.Add(Tuple.Create(t.Number, Ref(r.Final, "Owner"), "-" + r.Final.TypeName));
                recent.RemoveAll(x => x.Item1 < t.Number - 3);
                foreach (var e in t.Spawned)
                {
                    if (!rx.IsMatch(e.TypeName)) continue;
                    if (++n > max) return 0;
                    var fs = new List<string>();
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) fs.Add(e.Schema.Fields[i].Name + "=" + e.Values[i]);
                    string ow = Ref(e, "Owner"), tg = Ref(e, "Target");
                    string on = ow != null && names.ContainsKey(int.Parse(ow)) ? names[int.Parse(ow)] : "?";
                    string tn = tg != null && names.ContainsKey(int.Parse(tg)) ? names[int.Parse(tg)] : "?";
                    o.WriteLine(Path.GetFileNameWithoutExtension(j.Item1) + " t" + t.Number + " " + e.TypeName + " owner=" + on + " target=" + tn + " | " + string.Join("; ", fs));
                    if (ctx) o.WriteLine("    ctx: " + string.Join(" ", recent.Where(x => x.Item2 == ow).Select(x => "t" + x.Item1 + x.Item3)));
                }
            }
        }
        return 0;
    }
}
