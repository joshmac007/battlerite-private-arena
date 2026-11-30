// KitCensus.exe <championTypeName> [gameRoot] [replay,...]: research aid. Lists every entity in the v410 replays that a champion
// of the given type owns (Owner / OriginalOwner / Caster chain) or whose type lives in that champion's folder, with spawn fields,
// lifetime in ticks and removal payload. Prints counts per type plus a few examples.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DataHost;
using Gameplay;

static class KitCensus
{
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)");
    static int Main(string[] args)
    {
        string root = args.Length > 1 ? args[1] : @"D:\Steam\steamapps\common\Battlerite";
        RetailPaths.GameRoot = root; RetailBoot.Install();
        return Run(args);
    }
    static string Ref(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = IdRx.Match(v.ToString()); return m.Success && m.Groups[1].Value != "0" ? m.Groups[1].Value + "/" + m.Groups[2].Value : null; }
    static int Run(string[] args)
    {
        var o = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        string champ = args[0];
        var replays = args.Length > 2 ? args[2].Split(',') : V410;
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var examples = new Dictionary<string, List<string>>();
        foreach (var rn in replays)
        {
            var file = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (file == null) continue;
            var w = new ReplayWorld(file, NetworkSchema.Default);
            var champs = new HashSet<string>(); var owned = new Dictionary<string, string>(); // key -> desc
            var spawnInfo = new Dictionary<EntityState, string>();
            foreach (var t in w.Ticks())
            {
                foreach (var e in t.Spawned)
                {
                    string k = e.Index + "/" + e.Generation;
                    if (e.TypeName == champ) { champs.Add(k); continue; }
                    string own = Ref(e, "Owner") ?? Ref(e, "OriginalOwner") ?? Ref(e, "Caster");
                    if (own == null || !(champs.Contains(own) || owned.ContainsKey(own))) continue;
                    string tgt = Ref(e, "Target");
                    var fields = new List<string>();
                    for (int i = 0; i < e.Schema.Fields.Length; i++)
                        if (e.Seen[i]) { var f = e.Schema.Fields[i]; if (f.Name == "Owner" || f.Name == "Team") continue; fields.Add(f.Name + "=" + e.Values[i]); }
                    owned[k] = e.TypeName;
                    spawnInfo[e] = "t" + t.Number + " ms" + t.Ms + (champs.Contains(own) ? "" : " ownerObj=" + owned[own]) + (tgt != null ? " tgt=" + (champs.Contains(tgt) ? "ASHKA" : tgt) : "") + " {" + string.Join("; ", fields) + "}";
                    string key = e.TypeName + (champs.Contains(own) ? "" : " (via " + owned[own] + ")");
                    int c; counts.TryGetValue(key, out c); counts[key] = c + 1;
                }
                foreach (var r in t.Removed)
                {
                    if (r.Final == null || !spawnInfo.ContainsKey(r.Final)) continue;
                    var e = r.Final; string key = e.TypeName;
                    List<string> l; if (!examples.TryGetValue(key, out l)) examples[key] = l = new List<string>();
                    if (l.Count < 4)
                        l.Add(spawnInfo[e] + " -> removed t" + t.Number + " (+" + (t.Number - e.SpawnTick) + ") payload[" + string.Join(", ", r.Record.Fields.Select(f => (f.Name ?? f.Hash.ToString()) + "=" + f.Value)) + "]");
                }
            }
            o.WriteLine(rn + ": champions " + string.Join(",", champs));
        }
        foreach (var kv in counts) o.WriteLine(kv.Value.ToString().PadLeft(6) + "  " + kv.Key);
        foreach (var kv in examples) { o.WriteLine("== " + kv.Key); foreach (var s in kv.Value) o.WriteLine("   " + s); }
        return 0;
    }
}
