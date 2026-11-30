// FeelScan: reflection listing of retail types whose name matches a pattern (feel audit helper).
//   FeelScan.exe <substring> [assembly: MergedUnity|MergedShared]
using System;
using System.IO;
using System.Linq;
using System.Reflection;
namespace DataHost.Feel
{
    static class FeelScan
    {
        static int Main(string[] args)
        {
            RetailBoot.Install();
            var Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var an in args.Length > 1 ? new[] { args[1] } : new[] { "MergedUnity", "MergedShared" })
            {
                var asm = Assembly.LoadFrom(Path.Combine(RetailPaths.Managed, an + ".dll"));
                Type[] ts; try { ts = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { ts = e.Types.Where(t => t != null).ToArray(); }
                foreach (var t in ts.Where(t => t.FullName.IndexOf(args[0], StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    Out.WriteLine(an + " " + t.FullName + " : " + t.BaseType);
                    try
                    {
                        foreach (var f in t.GetFields(all)) Out.WriteLine("   F " + f.FieldType.Name + " " + f.Name);
                        foreach (var m in t.GetMethods(all)) Out.WriteLine("   M " + m.ReturnType.Name + " " + m.Name + "(" + string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name)) + ")");
                    }
                    catch (Exception ex) { Out.WriteLine("   ! " + ex.Message); }
                }
            }
            return 0;
        }
    }
}
