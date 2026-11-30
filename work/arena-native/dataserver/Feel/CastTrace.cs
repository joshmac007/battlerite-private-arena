// CastTrace: per-tick hero state around every cast of the named abilities in retail replays (live-fidelity evidence).
//   CastTrace.exe <ability[,ability...]> <replay|dir>[;<replay|dir>...] [--before N] [--after N] [--max N] [--fields a,b]
// Prints, for each character whose CastingAbilityType switches to one of the abilities: tick, ms, position, Velocity,
// LastCommandTime, InputDirection, IsCasting/IsPostCasting, IsTravelling, IsMovementImpaired, IsMovementControlled,
// LastClientCastCounter, ServerInterruptCounter (owner rows only carry the last two), plus any extra --fields.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gameplay;
using MathCore;

namespace DataHost.Feel
{
    static class CastTrace
    {
        static readonly TextWriter Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        static string Fmt(EntityState e, string n)
        {
            GameValue v; if (!e.TryGet(n, out v)) return "-";
            try
            {
                switch (v.Type)
                {
                    case GameValueType.Float: return ((float)v).ToString("0.###");
                    case GameValueType.Bool: return (bool)v ? "1" : "0";
                    case GameValueType.Int: return ((int)v).ToString();
                    case GameValueType.Vector2: { var x = (Vector2)v; return x.X.ToString("0.###") + "/" + x.Y.ToString("0.###"); }
                    default: return v.ToString();
                }
            }
            catch { return "?"; }
        }
        static int TypeVal(EntityState e, string n)
        {
            GameValue v; if (!e.TryGet(n, out v)) return 0;
            try { return ((Gameplay.GameObjects.GameObjectTypeId)v).Id; } catch { try { return (int)v; } catch { return 0; } }
        }

        static int Main(string[] args)
        {
            RetailBoot.Install();
            try { return Run(args); } catch (Exception ex) { Out.WriteLine(ex); return 2; }
        }

        static int Run(string[] args)
        {
            var names = new HashSet<string>(args[0].Split(','));
            var files = new List<string>();
            foreach (var p in args[1].Split(';'))
                if (Directory.Exists(p)) files.AddRange(Directory.GetFiles(p, "*.clientreplay").OrderBy(x => x));
                else if (File.Exists(p)) files.Add(p);
            int before = int.Parse(Arg(args, "--before") ?? "3"), after = int.Parse(Arg(args, "--after") ?? "40"), max = int.Parse(Arg(args, "--max") ?? "20");
            var extra = (Arg(args, "--fields") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            string[] cols = { "Velocity", "LastCommandTime", "InputDirection", "IsCasting", "IsPostCasting", "IsTravelling", "IsMovementImpaired", "IsMovementControlled", "LastClientCastCounter", "ServerInterruptCounter", "AbilityCastCount" };
            cols = cols.Concat(extra).ToArray();
            int found = 0;
            foreach (var path in files)
            {
                if (found >= max) break;
                NetworkSchema schema; try { schema = FeelCommon.SchemaFor(path); } catch (Exception ex) { Out.WriteLine("# skip " + path + ": " + ex.Message); continue; }
                var world = new ReplayWorld(path, schema);
                var prevAb = new Dictionary<int, int>();
                var open = new Dictionary<int, int>();      // entity -> rows left to print
                var hist = new Dictionary<int, Queue<string>>();
                try
                {
                    foreach (var t in world.Ticks())
                    {
                        foreach (var e in world.Live)
                        {
                            if (!e.Has("CastingAbilityType") || !e.Has("LastCommandTime")) continue;
                            int ab = TypeVal(e, "CastingAbilityType"); int pa; prevAb.TryGetValue(e.Index, out pa); prevAb[e.Index] = ab;
                            var pos = e.Position;
                            string abName = ab == 0 ? "-" : (schema.TypeName(ab) ?? ab.ToString());
                            string row = t.Number + " " + t.Ms + " " + e.Index + (e.Local ? "L" : "") + " " + (pos.HasValue ? pos.Value.X.ToString("0.###") + "," + pos.Value.Y.ToString("0.###") : "?") + " " + abName + " " + string.Join(" ", cols.Select(c => c + "=" + Fmt(e, c)));
                            Queue<string> q; if (!hist.TryGetValue(e.Index, out q)) hist[e.Index] = q = new Queue<string>();
                            int left;
                            if (ab != pa && ab != 0 && names.Contains(abName) && !open.ContainsKey(e.Index) && found < max)
                            {
                                found++;
                                Out.WriteLine("## " + Path.GetFileName(path) + " entity " + e.Index + " " + (schema.Types.FirstOrDefault(s => s != null && s.TypeId == e.TypeId) ?? (object)e.TypeId) + " cast " + abName + " at tick " + t.Number);
                                foreach (var h in q) Out.WriteLine("  " + h);
                                open[e.Index] = after + 1;
                            }
                            if (open.TryGetValue(e.Index, out left))
                            {
                                Out.WriteLine("  " + row);
                                if (--left <= 0) open.Remove(e.Index); else open[e.Index] = left;
                            }
                            q.Enqueue(row); while (q.Count > before) q.Dequeue();
                        }
                    }
                }
                catch (Exception ex) { Out.WriteLine("# error " + Path.GetFileName(path) + ": " + ex.Message); }
            }
            Out.WriteLine("# casts printed: " + found);
            return 0;
        }
    }
}
