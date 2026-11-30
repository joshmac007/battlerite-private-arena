// ScriptDetail.exe <Managed dir> <gameplay.json> <out.tsv>
// For every client-registered game-object script (GameObjectTypeIdAttribute) report what it actually does, from IL:
//  - IL size of its own callbacks (Spawn/Update/Destroy and nested/lambda helpers)
//  - data names it reads/writes (int literals resolved through StunShared.MurMurHash3.Hash of every name in Gameplay.go.bin)
//  - whether it samples curves, writes state (Set), calls shared helpers (#f.#4b UpdatePosition), uses collision / aim helpers
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

class ScriptDetail
{
    static IEnumerable<TypeDefinition> All(TypeDefinition t) { yield return t; foreach (var s in t.NestedTypes) foreach (var c in All(s)) yield return c; }
    static void Main(string[] a)
    {
        string managed = a[0];
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? Assembly.LoadFrom(f) : null; };
        var hash = Assembly.LoadFrom(Path.Combine(managed, "MergedShared.dll")).GetType("StunShared.MurMurHash3").GetMethod("Hash", new[] { typeof(string) });
        var txt = File.ReadAllText(a[1]);
        var ids = new Dictionary<int, string>();
        foreach (Match m in Regex.Matches(txt, @"""Id"":(-?\d+),""Name"":""([^""]*)""")) { int id = int.Parse(m.Groups[1].Value); if (!ids.ContainsKey(id)) ids[id] = m.Groups[2].Value; }
        var byHash = new Dictionary<int, string>();
        foreach (Match m in Regex.Matches(txt, @"""Name"":""([^""]+)"""))
        {
            string n = m.Groups[1].Value;
            int h = (int)hash.Invoke(null, new object[] { n });
            if (!byHash.ContainsKey(h)) byHash[h] = n;
        }
        var mod = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "MergedUnity.dll")).MainModule;
        var rows = new List<string>();
        var allTypes = mod.Types.SelectMany(All).ToList();
        foreach (var t in allTypes)
        {
            var att = t.CustomAttributes.FirstOrDefault(c => c.AttributeType.Name == "GameObjectTypeIdAttribute");
            if (att == null) continue;
            int id = (int)att.ConstructorArguments[0].Value;
            var own = new List<MethodDefinition>();
            foreach (var x in All(t)) own.AddRange(x.Methods.Where(m => m.HasBody));
            int il = 0; var names = new SortedSet<string>(); var flags = new SortedSet<string>();
            foreach (var m in own)
            {
                foreach (var i in m.Body.Instructions)
                {
                    il++;
                    if (i.OpCode.Code == Code.Ldc_I4 && i.Operand is int)
                    {
                        string n; if (byHash.TryGetValue((int)i.Operand, out n)) names.Add(n);
                    }
                    var r = i.Operand as MethodReference; if (r == null) continue;
                    string full = r.DeclaringType.Name + "::" + r.Name;
                    if (r.Name == "TrySampleCurve" || r.Name == "SampleCurve") flags.Add("curve");
                    if (full == "#4b::UpdatePosition") flags.Add("projectilePos");
                    if (r.DeclaringType.Namespace == "CollisionLibrary" || r.DeclaringType.Name == "GeometryMath") flags.Add("collision");
                    if (r.DeclaringType.Name == "Pathfinder" || r.DeclaringType.Name.StartsWith("AimAssistance")) flags.Add("aim/path");
                    if (r.Name == "Set" && r.DeclaringType.Namespace == "#pcc" || r.DeclaringType.Name == "#of" && r.Name == "Set") flags.Add("writesState");
                    if (r.Name == "ChangeState") flags.Add("changeState");
                    if (r.DeclaringType.Name == "#Jcc" && r.Name == "Apply") flags.Add("modification");
                }
            }
            string nm; ids.TryGetValue(id, out nm);
            rows.Add(id + "\t" + nm + "\t" + t.FullName + "\t" + il + "\t" + string.Join(",", flags) + "\t" + string.Join(",", names.Take(60)));
        }
        rows.Sort(StringComparer.Ordinal);
        File.WriteAllText(a[2], "typeId\tobjectName\tscriptClass\tilInstructions\tflags\tdataNamesReferenced\r\n" + string.Join("\r\n", rows) + "\r\n", new UTF8Encoding(false));
        Console.WriteLine("scripts=" + rows.Count + " hashNames=" + byHash.Count);
        Console.WriteLine("curve=" + rows.Count(r => r.Contains("curve")) + " writesState=" + rows.Count(r => r.Contains("writesState")) + " projectilePos=" + rows.Count(r => r.Contains("projectilePos")) +
            " collision=" + rows.Count(r => r.Split('\t')[4].Contains("collision")) + " aim/path=" + rows.Count(r => r.Contains("aim/path")) + " changeState=" + rows.Count(r => r.Contains("changeState")) + " modification=" + rows.Count(r => r.Contains("modification")));
    }
}
