// KitDump.exe <pathPrefix> [gameRoot]: prints every retail type under a Characters path prefix with its own constants,
// inherited constants (owner), own states and template chain. Research aid for kit scripts (no game launch).
using System;
using System.IO;
using System.Linq;
using DataHost;

static class KitDump
{
    static int Main(string[] args)
    {
        string root = args.Length > 1 ? args[1] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(root, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new System.Reflection.AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null; };
        return Run(args[0], root);
    }
    static int Run(string prefix, string root)
    {
        var o = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var cat = RetailCatalog.Load(root);
        foreach (var t in cat.Types.Where(x => x.Path != null && x.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Path))
        {
            o.WriteLine("=== " + t.Name + " (" + t.Id + ") " + t.Path + "  bases: " + string.Join(" > ", t.Ancestors.Skip(1).Select(a => a.Name)));
            foreach (var c in t.Consts.Values.OrderBy(c => c.Name))
                o.WriteLine("  C " + c.Name + " [" + c.ValueType + "] = " + c.Value + (c.Owner != t ? "   <" + c.Owner.Name : ""));
            foreach (var s in t.States.Values.Where(s => s.Owner == t || s.SyncType != null && s.SyncType != "None").OrderBy(s => s.Name))
                o.WriteLine("  S " + s.Name + " [" + s.ValueType + "] sync=" + s.SyncType + " def=" + s.Value + (s.Owner != t ? "   <" + s.Owner.Name : ""));
            foreach (var co in t.CreateObjects)
                o.WriteLine("  O " + co.ConstantDataName + " default=" + co.DefaultTypeId + " values=" + string.Join(",", co.Values.Select(v => v.Name + ":" + v.SetType + ":" + (v.Value ?? v.ReferenceName))));
        }
        return 0;
    }
}
