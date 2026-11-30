using System;using System.Linq;using System.Collections.Generic;using Mono.Cecil;
class P{static IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
static void Main(string[] a){foreach(var f in a){var m=AssemblyDefinition.ReadAssembly(f).MainModule;Console.WriteLine("== "+f);
foreach(var g in m.Types.GroupBy(t=>t.Namespace).OrderBy(g=>g.Key))Console.WriteLine("  ["+g.Key+"] "+g.Count()+" "+string.Join(",",g.Where(t=>!t.Name.StartsWith("#")&&!t.Name.StartsWith("<")).Take(25).Select(t=>t.Name)));}}}
