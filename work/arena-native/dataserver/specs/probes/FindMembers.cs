using System;using System.Linq;using System.Collections.Generic;using System.Text.RegularExpressions;using Mono.Cecil;
class P{static IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
static void Main(string[] a){var re=new Regex(a[1],RegexOptions.IgnoreCase);foreach(var m0 in a[0].Split(';')){var m=AssemblyDefinition.ReadAssembly(m0).MainModule;
foreach(var t in m.Types.SelectMany(All)){bool tn=re.IsMatch(t.FullName);var fm=t.Fields.Where(f=>re.IsMatch(f.Name)).Select(f=>"F:"+f.Name).Concat(t.Methods.Where(x=>re.IsMatch(x.Name)).Select(x=>"M:"+x.Name)).Take(8);
 if(tn||fm.Any())Console.WriteLine(System.IO.Path.GetFileName(m0)+" "+t.FullName+" "+string.Join(",",fm));}}}}
