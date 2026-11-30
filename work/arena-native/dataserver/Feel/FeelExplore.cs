// FeelExplore: structural look at a client replay for the feel audit (specs/feel.md).
//   FeelExplore.exe <replay> [--data <dir>] [--frames N --from S]   input frames (kind 3) decoded
//   FeelExplore.exe <replay> --fields <substr,...>                  Character-family fields matching
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DataHost.Feel
{
    static class FeelExplore
    {
        static readonly TextWriter Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        static int Main(string[] args)
        {
            RetailBoot.Install();
            try { return Run(args); } catch (Exception ex) { Out.WriteLine(ex); return 2; }
        }

        static int Run(string[] args)
        {
            string replay = args[0];
            var schema = FeelCommon.SchemaFor(replay, Arg(args, "--data"));
            var h = ReplayReader.ReadHeader(replay);
            Out.WriteLine("header v" + h.GameplayVersion + " " + h.MatchType + " map " + h.Map + " err " + h.Error);
            foreach (var hash in new[] { -488852566, -1908980970, -137956872, 56448284 }) Out.WriteLine("hash " + hash + " = " + schema.NameOfHash(hash));
            var recs = FeelRecords.Read(replay);
            Out.WriteLine("records " + recs.Count + " kinds " + string.Join(",", recs.GroupBy(r => r.Kind).Select(g => g.Key + "=" + g.Count())));
            if (Arg(args, "--frames") != null)
            {
                int n = int.Parse(Arg(args, "--frames")); float from = float.Parse(Arg(args, "--from") ?? "0");
                foreach (var r in recs.Where(r => r.Kind == 3 && r.Time >= from).Take(n))
                {
                    var f = FeelRecords.DecodeInput(r);
                    Out.WriteLine(r.Time.ToString("0.0000") + " bits " + r.Bits + " start " + f.Start.ToString("0.0000") + " ack " + f.Ack + " b " + f.IntB + " dur " + f.Duration.ToString("0.00000") +
                        " move " + f.Move + " flags " + f.Flags + " F[" + string.Join(",", f.Floats.Select(x => x.ToString("0.###"))) + "] B[" + string.Join(",", f.Bools) + "] I[" + string.Join(",", f.Ints) + "] tail " + f.TailFlag + " " + f.TailA.ToString("0.##") + " " + f.TailB.ToString("0.##") + " " + f.Error);
                }
            }
            if (Arg(args, "--fields") != null)
            {
                var filt = Arg(args, "--fields").Split(',');
                foreach (var s in schema.Types.Where(t => t != null && t.Name == "Character"))
                    foreach (var f in s.Fields) if (filt.Any(q => f.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)) Out.WriteLine("  " + s.Name + " " + f + " prec " + f.Precision + " min " + f.Min + " max " + f.Max);
            }
            return 0;
        }
    }
}
