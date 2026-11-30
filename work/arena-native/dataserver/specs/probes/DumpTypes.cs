// DumpTypes.exe <assembly> <regex on FullName> [-u]   prints public/all members and external (non-System) assembly refs per method body
using System;using System.Linq;using System.Collections.Generic;using System.Text.RegularExpressions;using Mono.Cecil;using Mono.Cecil.Cil;
class P{static IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
static void Main(string[] a){var m=AssemblyDefinition.ReadAssembly(a[0]).MainModule;var re=new Regex(a[1]);bool u=a.Contains("-u");
foreach(var t in m.Types.SelectMany(All).Where(t=>re.IsMatch(t.FullName))){
 Console.WriteLine("TYPE "+t.FullName+" : "+(t.BaseType==null?"":t.BaseType.FullName)+(t.IsValueType?" [struct]":""));
 foreach(var f in t.Fields)Console.WriteLine("   F "+(f.IsStatic?"static ":"")+f.FieldType.Name+" "+f.Name);
 foreach(var me in t.Methods){string deps="";
  if(u&&me.HasBody){var s=new SortedSet<string>();foreach(var i in me.Body.Instructions){var r=i.Operand as MemberReference;if(r!=null&&r.DeclaringType!=null){var sc=r.DeclaringType.Scope.Name;string n=r.DeclaringType.FullName;if(n.StartsWith("UnityEngine"))s.Add(n+"::"+r.Name);}}
   deps=s.Count>0?"   !UNITY "+string.Join(",",s):"";}
  Console.WriteLine("   M "+(me.IsStatic?"static ":"")+me.ReturnType.Name+" "+me.Name+"("+string.Join(", ",me.Parameters.Select(p=>p.ParameterType.Name+" "+p.Name))+")"+deps);}
}}}
