// DumpIL.exe <assembly> <regex TypeFullName> [<regex MethodName>]  -> IL listing (obfuscated names kept)
using System;using System.Linq;using System.Collections.Generic;using System.Text.RegularExpressions;using Mono.Cecil;using Mono.Cecil.Cil;
class P{static IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
static string Op(Instruction i){var o=i.Operand;if(o==null)return"";if(o is Instruction)return"IL_"+((Instruction)o).Offset.ToString("x4");if(o is Instruction[])return"switch";
 var mr=o as MemberReference;if(mr!=null)return (mr.DeclaringType!=null?mr.DeclaringType.FullName+"::":"")+mr.Name;if(o is string)return"\""+o+"\"";return o.ToString();}
static void Main(string[] a){var m=AssemblyDefinition.ReadAssembly(a[0]).MainModule;var re=new Regex(a[1]);var mre=a.Length>2?new Regex(a[2]):null;
foreach(var t in m.Types.SelectMany(All).Where(t=>re.IsMatch(t.FullName)))foreach(var me in t.Methods.Where(x=>x.HasBody&&(mre==null||mre.IsMatch(x.Name)))){
 Console.WriteLine("== "+t.FullName+"::"+me.Name+"("+string.Join(", ",me.Parameters.Select(p=>p.ParameterType.FullName))+") : "+me.ReturnType.FullName);
 foreach(var i in me.Body.Instructions)Console.WriteLine("  "+i.Offset.ToString("x4")+" "+i.OpCode.Name+" "+Op(i));}}}
