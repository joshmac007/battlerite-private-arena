// ScanRegistered.exe <Managed dir> <gameplay.json> <out.tsv>
// Lists every type carrying GameObjectTypeIdAttribute (all assemblies) with the Cecil-visible callbacks,
// and resolves the numeric id to the retail game-object name using the decoded Gameplay.go.bin dump.
using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text;using System.Text.RegularExpressions;using Mono.Cecil;
class P{static IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
static void Main(string[] a){
 var names=new Dictionary<int,string>();
 // crude parse of {"Id":N,... "Name":"X"} rows is fragile; the dump rows have Id then Name keys at the top level of each GameObjects element
 var txt=File.ReadAllText(a[1]);
foreach(Match m in Regex.Matches(txt,@"""Id"":(-?\d+),""Name"":""([^""]*)""")){int id=int.Parse(m.Groups[1].Value);if(!names.ContainsKey(id))names[id]=m.Groups[2].Value;}
 var rows=new List<string>();var perAsm=new Dictionary<string,int>();
 foreach(var f in Directory.GetFiles(a[0],"*.dll")){ModuleDefinition mod;try{mod=AssemblyDefinition.ReadAssembly(f).MainModule;}catch{continue;}
  foreach(var t in mod.Types.SelectMany(All)){
   foreach(var at in t.CustomAttributes){ if(at.AttributeType.Name!="GameObjectTypeIdAttribute")continue;
    int id;try{id=(int)at.ConstructorArguments[0].Value;}catch{continue;}
    string nm;if(!names.TryGetValue(id,out nm))nm="?";
    var ms=t.Methods.Where(x=>!x.IsConstructor).Select(x=>x.Name).Distinct().OrderBy(x=>x).ToArray();
    // signature of first callback to show first param type (GameClient / host)
    var cb=t.Methods.Where(x=>x.Name=="Spawn"||x.Name=="Update"||x.Name=="Destroy").Select(x=>x.Name+"("+string.Join(",",x.Parameters.Select(p=>p.ParameterType.Name))+")").ToArray();
    rows.Add(id+"\t"+nm+"\t"+t.FullName+"\t"+(t.BaseType==null?"":t.BaseType.FullName)+"\t"+Path.GetFileName(f)+"\t"+string.Join(" ",cb)+"\t"+string.Join(",",ms.Where(x=>!x.StartsWith("#"))));
    int c;perAsm.TryGetValue(Path.GetFileName(f),out c);perAsm[Path.GetFileName(f)]=c+1;
   }}}
 rows.Sort(StringComparer.Ordinal);
 File.WriteAllText(a[2],"typeId\tobjectName\tscriptClass\tbaseType\tassembly\tcallbacks\tnamedMethods\r\n"+string.Join("\r\n",rows)+"\r\n",new UTF8Encoding(false));
 Console.WriteLine("rows="+rows.Count+" distinctIds="+rows.Select(r=>r.Split('\t')[0]).Distinct().Count()+" unresolved="+rows.Count(r=>r.Split('\t')[1]=="?"));
 foreach(var kv in perAsm)Console.WriteLine(kv.Key+" "+kv.Value);
}}
