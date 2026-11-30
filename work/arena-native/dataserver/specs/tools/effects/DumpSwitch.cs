// DumpSwitch.exe <assembly> <regex TypeFullName> <regex MethodName> -> every `switch` instruction with its target offsets
using System;using System.Linq;using System.Collections.Generic;using System.Text.RegularExpressions;using Mono.Cecil;using Mono.Cecil.Cil;
class P{static IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
static void Main(string[] a){var m=AssemblyDefinition.ReadAssembly(a[0]).MainModule;var re=new Regex(a[1]);var mre=new Regex(a[2]);
foreach(var t in m.Types.SelectMany(All).Where(t=>re.IsMatch(t.FullName)))foreach(var me in t.Methods.Where(x=>x.HasBody&&mre.IsMatch(x.Name)))foreach(var i in me.Body.Instructions)
 if(i.Operand is Instruction[]){var ts=(Instruction[])i.Operand;Console.WriteLine(t.FullName+"::"+me.Name+" IL_"+i.Offset.ToString("x4")+" switch: "+string.Join(", ",ts.Select((x,k)=>k+"->IL_"+x.Offset.ToString("x4"))));}}}
