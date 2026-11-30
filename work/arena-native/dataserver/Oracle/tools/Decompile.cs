// Decompile.exe <game root> <assembly file name> <query>...   query = "<type regex>[::<method regex>]" (regex on reflection full name, nested = Outer+Inner)
// Prints C# (ICSharpCode.Decompiler 7.2) with every int literal that is a MurMur hash of a Gameplay.go.bin name annotated /*Name*/.
// Build (decompiler + deps from NuGet: icsharpcode.decompiler 7.2.1.6856, system.collections.immutable 5.0.0, system.reflection.metadata 5.0.0,
// system.memory 4.5.4, system.buffers 4.5.1, system.numerics.vectors 4.5.0, system.runtime.compilerservices.unsafe 5.0.0, net461/netstandard2.0 libs in one folder <dir>):
//   csc -out:<dir>\Decompile.exe -r:<dir>\ICSharpCode.Decompiler.dll -r:<Facades>\netstandard.dll -r:bin\DataHost.Data.dll Oracle\tools\Decompile.cs
using System; using System.IO; using System.Linq; using System.Reflection; using System.Collections.Generic; using System.Text.RegularExpressions;
using ICSharpCode.Decompiler; using ICSharpCode.Decompiler.CSharp; using ICSharpCode.Decompiler.Metadata; using ICSharpCode.Decompiler.TypeSystem;
class Decompile {
  static void Main(string[] a) {
    string here = Path.GetDirectoryName(typeof(Decompile).Assembly.Location);
    AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var n = new AssemblyName(e.Name).Name; foreach (var d in new[] { here, Path.Combine(a[0], @"Battlerite_Data\Managed"), @"C:\Users\joshm\Documents\battlerite-private-arena\work\arena-native\dataserver\bin" }) { var f = Path.Combine(d, n + ".dll"); if (File.Exists(f)) return Assembly.LoadFrom(f); } return null; };
    Run(a);
  }
  static void Run(string[] a) {
    var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
    var names = new Dictionary<int, string>();
    var cat = DataHost.RetailCatalog.Load(a[0]);
    foreach (var t in cat.Types) { foreach (var c in t.OwnConsts) names[c.Hash] = c.Name; foreach (var s in t.OwnStates) names[s.Hash] = s.Name; }
    string managed = Path.Combine(a[0], @"Battlerite_Data\Managed"), file = Path.Combine(managed, a[1]);
    var settings = new DecompilerSettings(LanguageVersion.CSharp7_3) { ThrowOnAssemblyResolveErrors = false };
    var res = new UniversalAssemblyResolver(file, false, ".NETFramework,Version=v4.7.2"); res.AddSearchDirectory(managed);
    var dec = new CSharpDecompiler(file, res, settings);
    var lit = new Regex(@"(?<![\w#.])-?\d{5,10}(?![\w.])");
    foreach (var q in a.Skip(2)) {
      var parts = q.Split(new[] { "::" }, 2, StringSplitOptions.None);
      var tre = new Regex(parts[0]); var mre = parts.Length > 1 ? new Regex(parts[1]) : null;
      foreach (var td in dec.TypeSystem.MainModule.TypeDefinitions.Where(t => tre.IsMatch(t.ReflectionName))) {
        string code;
        try {
          if (mre == null) code = dec.DecompileTypeAsString(new FullTypeName(td.ReflectionName));
          else { var hs = td.Methods.Where(m => mre.IsMatch(m.Name)).Select(m => (System.Reflection.Metadata.EntityHandle)m.MetadataToken).ToArray(); if (hs.Length == 0) continue; code = "// type " + td.ReflectionName + "\n" + dec.DecompileAsString(hs); }
        } catch (Exception ex) { code = "// FAILED " + td.ReflectionName + ": " + ex.Message; }
        code = lit.Replace(code, m => { int v; return int.TryParse(m.Value, out v) && names.ContainsKey(v) ? m.Value + "/*" + names[v] + "*/" : m.Value; });
        output.WriteLine(code);
      }
    }
  }
}
