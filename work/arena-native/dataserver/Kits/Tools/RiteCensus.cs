// RiteCensus.exe [gameRoot] [replay-fragment,...] [--replays-dir dir] [--json out.json]: research aid. For every v409/v410 recording that matches
// (default: all v410 recordings), lists each champion entity (type, team, Index/Gen) with its equipped battlerites (BattleriteStateSystem
// EquippedBattlerites of the Owner), and counts the objects it spawned by type (Owner / OriginalOwner / Caster chain). Used to fold new
// recordings into the kit gates (which rites and abilities a recording evidences).
// Build: build_kit_census.ps1 (bin/RiteCensus.exe).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Components;
using DataHost.KitGates;
using Gameplay;

static class RiteCensus
{
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), NumRx = new Regex(@"-?\d+");
    static int Main(string[] args)
    {
        string root = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailPaths.GameRoot = root; RetailBoot.Install(); RetailRuntime.Install(root);
        return Run(args, root);
    }
    static string Ref(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = IdRx.Match(v.ToString()); return m.Success && m.Groups[1].Value != "0" ? m.Groups[1].Value + "/" + m.Groups[2].Value : null; }
    static string HeroName(RetailCatalog cat, int id) { RetailType rt; return id == 0 ? "?" : cat.TryGet(id, out rt) ? rt.Name : id.ToString(); }
    static int Run(string[] args, string root)
    {
        var o = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        System.Threading.Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        GateEvidence.ParseArgs(args);
        string jsonOut = null; for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--json") jsonOut = args[i + 1];
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && args[i - 1].StartsWith("--"))).ToList();
        string[] filter = pos.Count > 1 ? pos[1].Split(',') : null;
        var cat = RetailCatalog.Load(root);
        string data409 = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        bool all = args.Contains("--all");
        var files = GateEvidence.Find(root, 0, all ? null : filter, filter == null && !all ? new[] { 410 } : null);
        if (args.Contains("--list"))
        {
            foreach (var f in files) { var mm = GateEvidence.MetaOf(f); o.WriteLine(Path.GetFileName(f) + " v" + mm.Version + " " + GateEvidence.SetOf(f) + " match " + (mm.MatchId ?? "-") + " recorder " + HeroName(cat, mm.LocalHero) + " heroes " + string.Join(",", mm.Heroes.Select(x => HeroName(cat, x)))); }
            foreach (var d in GateEvidence.ExtraDecisions) { var dd = (Dictionary<string, object>)d; var mm = GateEvidence.MetaOf(Path.Combine((string)dd["folder"], (string)dd["recording"])); o.WriteLine("extra " + dd["recording"] + " v" + dd["version"] + " " + dd["decision"] + (dd.ContainsKey("sameMatchAs") ? " = " + dd["sameMatchAs"] : "") + " recorder " + HeroName(cat, mm.LocalHero) + " heroes " + string.Join(",", mm.Heroes.Select(x => HeroName(cat, x)))); }
            return 0;
        }
        var result = new List<object>();
        foreach (var file in files)
        {
            var hdr = ReplayReader.ReadHeader(file);
            var schema = GateEvidence.SchemaFor(hdr.GameplayVersion, () => NetworkSchema.LoadClient(data409, new NetworkSchemaOptions { GameplayVersion = 409 }));
            var w = new ReplayWorld(file, schema);
            var champs = new Dictionary<string, EntityState>(); var owned = new Dictionary<string, string>(); // object -> champion key
            var rites = new Dictionary<string, List<KeyValuePair<int, string>>>(); var firstPlay = new Dictionary<string, int>(); var spawns = new Dictionary<string, SortedDictionary<string, int>>(); var byWin = new Dictionary<string, Dictionary<string, SortedDictionary<string, int>>>();
            int ticks = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                foreach (var e in t.Spawned)
                {
                    string k = e.Index + "/" + e.Generation;
                    if (e.Has("Health") && e.Has("MaxHealth")) { champs[k] = e; continue; }
                    string own = Ref(e, "Owner") ?? Ref(e, "OriginalOwner") ?? Ref(e, "Caster");
                    if (own == null) continue;
                    string ch = champs.ContainsKey(own) ? own : owned.ContainsKey(own) ? owned[own] : null;
                    if (ch == null) continue;
                    owned[k] = ch;
                    if (!firstPlay.ContainsKey(ch) && !e.TypeName.EndsWith("System") && e.TypeName != "SpawnSummonBuff" && e.TypeName != "MountBuff" && e.TypeName != "HideCharacterBuff" && e.TypeName != "ArenaInventoryManagerBuff") firstPlay[ch] = t.Number;
                    SortedDictionary<string, int> s; if (!spawns.TryGetValue(ch, out s)) spawns[ch] = s = new SortedDictionary<string, int>(StringComparer.Ordinal);
                    int c; s.TryGetValue(e.TypeName, out c); s[e.TypeName] = c + 1;
                    // spawn counts per equipped-rite window (which rites were live when the object was created)
                    List<KeyValuePair<int, string>> wl; string win = rites.TryGetValue(ch, out wl) && wl.Count > 0 ? (wl[wl.Count - 1].Value == "" ? "(none)" : wl[wl.Count - 1].Value) : "(none)";
                    Dictionary<string, SortedDictionary<string, int>> bw; if (!byWin.TryGetValue(ch, out bw)) byWin[ch] = bw = new Dictionary<string, SortedDictionary<string, int>>();
                    SortedDictionary<string, int> ws; if (!bw.TryGetValue(win, out ws)) bw[win] = ws = new SortedDictionary<string, int>(StringComparer.Ordinal);
                    int wc; ws.TryGetValue(e.TypeName, out wc); ws[e.TypeName] = wc + 1;
                }
                foreach (var e in t.Spawned.Concat(t.Updated))
                {
                    if (e.TypeName != "BattleriteStateSystem") continue;
                    var own = Ref(e, "Owner"); if (own == null) continue;
                    var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                    var s = new SortedSet<string>(StringComparer.Ordinal);
                    foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (!m.Success) continue; int id = int.Parse(m.Value); if (id == 0) continue; RetailType rt; s.Add(cat.TryGet(id, out rt) ? rt.Name : id.ToString()); }
                    var str = string.Join(", ", s);
                    List<KeyValuePair<int, string>> tl; if (!rites.TryGetValue(own, out tl)) rites[own] = tl = new List<KeyValuePair<int, string>>();
                    if (tl.Count == 0 || tl[tl.Count - 1].Value != str) tl.Add(new KeyValuePair<int, string>(t.Number, str));
                }
            }
            o.WriteLine("== " + Path.GetFileName(file) + " v" + hdr.GameplayVersion + " " + hdr.MatchType + " map " + hdr.Map + " ticks " + ticks + " (" + GateEvidence.SetOf(file) + ") recorder " + HeroName(cat, GateEvidence.MetaOf(file).LocalHero));
            var recChamps = new List<object>();
            foreach (var kv in champs)
            {
                List<KeyValuePair<int, string>> tl; rites.TryGetValue(kv.Key, out tl);
                int fp; bool played = firstPlay.TryGetValue(kv.Key, out fp);
                // sets live while the champion played: the last set at or before the first gameplay spawn, and every later change
                var live = new List<string>();
                if (tl != null && played) { for (int i = 0; i < tl.Count; i++) if (tl[i].Key > fp || i == tl.Count - 1 || tl[i + 1].Key > fp) live.Add("t" + tl[i].Key + ": " + tl[i].Value); }
                SortedDictionary<string, int> s; spawns.TryGetValue(kv.Key, out s);
                GameValue tv; int team = 0; if (kv.Value.TryGet("Team", out tv)) { try { team = tv; } catch { } }
                o.WriteLine("  " + kv.Value.TypeName + " " + kv.Key + " team " + team + (played ? " first play t" + fp : " never played") + (tl == null ? " rites: (none)" : " rites in play: " + string.Join(" | ", live) + (tl.Count > live.Count ? "  [" + (tl.Count - live.Count) + " earlier draft sets]" : "")));
                if (s != null) o.WriteLine("    spawns: " + string.Join(", ", s.Select(x => x.Key + " " + x.Value)));
                Dictionary<string, SortedDictionary<string, int>> bw2;
                if (byWin.TryGetValue(kv.Key, out bw2) && bw2.Count > 1)
                    foreach (var w2 in bw2) o.WriteLine("    with [" + w2.Key + "]: " + string.Join(", ", w2.Value.Where(x => x.Key != "EffectEventSpell").Select(x => x.Key + " " + x.Value)));
                recChamps.Add(new Dictionary<string, object> { { "champion", kv.Value.TypeName }, { "entity", kv.Key }, { "team", team }, { "firstPlayTick", played ? (object)fp : null }, { "ritesInPlay", live }, { "riteTimeline", tl != null ? tl.Select(x => "t" + x.Key + ": " + x.Value).ToList() : new List<string>() }, { "spawns", s ?? new SortedDictionary<string, int>() }, { "spawnsByRiteWindow", byWin.ContainsKey(kv.Key) ? byWin[kv.Key].ToDictionary(x => x.Key, x => (object)x.Value) : new Dictionary<string, object>() } });
            }
            result.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "set", GateEvidence.SetOf(file) }, { "gameplayVersion", hdr.GameplayVersion }, { "matchType", hdr.MatchType }, { "map", hdr.Map }, { "ticks", ticks }, { "recorderChampion", HeroName(cat, GateEvidence.MetaOf(file).LocalHero) }, { "champions", recChamps } });
        }
        if (jsonOut != null) File.WriteAllText(jsonOut, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(result), new UTF8Encoding(false));
        return 0;
    }
}
