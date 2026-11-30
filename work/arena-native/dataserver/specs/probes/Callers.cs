// Callers.exe <assembly> <member-ref regex "Type::Method"> [max]  -> every method body that calls/loads a matching member
using System;using System.Linq;using System.Collections.Generic;using System.Text.RegularExpressions;using Mono.Cecil;using Mono.Cecil.Cil;
class P{static IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
static void Main(string[] a){var m=AssemblyDefinition.ReadAssembly(a[0]).MainModule;var re=new Regex(a[1]);int max=a.Length>2?int.Parse(a[2]):200,n=0;
foreach(var t in m.Types.SelectMany(All))foreach(var me in t.Methods.Where(x=>x.HasBody)){var hit=new SortedSet<string>();
 foreach(var i in me.Body.Instructions){var r=i.Operand as MemberReference;if(r==null)continue;var s=(r.DeclaringType!=null?r.DeclaringType.FullName+"::":"")+r.Name;if(re.IsMatch(s))hit.Add(s);}
 if(hit.Count>0&&n++<max)Console.WriteLine(t.FullName+"::"+me.Name+"  -> "+string.Join(" | ",hit));}}}
