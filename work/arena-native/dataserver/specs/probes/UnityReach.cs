// UnityReach.exe <Managed dir> <assembly file name> <regex on "Type::Method"> [depth]
// For each matching method, walks the static call graph (direct call/callvirt/newobj targets that resolve
// inside MergedShared/MergedUnity/mscorlib-free retail assemblies) and reports reachable UnityEngine members,
// ignoring pure-managed value helpers (Mathf, Vector2/3/4, Quaternion, Color, Rect, Bounds, Matrix4x4).
using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text.RegularExpressions;using Mono.Cecil;
class P{
 static HashSet<string> benign=new HashSet<string>{"UnityEngine.Mathf","UnityEngine.Vector2","UnityEngine.Vector3","UnityEngine.Vector4","UnityEngine.Quaternion","UnityEngine.Color","UnityEngine.Color32","UnityEngine.Rect","UnityEngine.Bounds","UnityEngine.Matrix4x4","UnityEngine.Random"};
 static void Main(string[] a){
  var res=new DefaultAssemblyResolver();res.AddSearchDirectory(a[0]);
  var rp=new ReaderParameters{AssemblyResolver=res};
  var asm=AssemblyDefinition.ReadAssembly(Path.Combine(a[0],a[1]),rp);
  var re=new Regex(a[2]);int depth=a.Length>3?int.Parse(a[3]):12;
  IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
  var roots=asm.MainModule.Types.SelectMany(All).SelectMany(t=>t.Methods.Where(m=>m.HasBody&&re.IsMatch(t.FullName+"::"+m.Name))).ToList();
  foreach(var root in roots){
   var seen=new HashSet<string>();var uni=new SortedDictionary<string,string>();var q=new Queue<Tuple<MethodDefinition,int,string>>();q.Enqueue(Tuple.Create(root,0,root.DeclaringType.Name+"::"+root.Name));
   int visited=0;
   while(q.Count>0){var cur=q.Dequeue();var m=cur.Item1;if(!seen.Add(m.FullName))continue;visited++;
    foreach(var i in m.Body.Instructions){var r=i.Operand as MethodReference;if(r==null){var fr=i.Operand as FieldReference;if(fr!=null&&fr.DeclaringType.FullName.StartsWith("UnityEngine")&&!benign.Contains(fr.DeclaringType.FullName)){var k=fr.DeclaringType.FullName+"::"+fr.Name;if(!uni.ContainsKey(k))uni[k]=cur.Item3;}continue;}
     var dt=r.DeclaringType.GetElementType();string tn=dt.FullName;
     if(tn.StartsWith("UnityEngine")){if(!benign.Contains(tn)){var k=tn+"::"+r.Name;if(!uni.ContainsKey(k))uni[k]=cur.Item3;}continue;}
     if(cur.Item2>=depth)continue;
     MethodDefinition d=null;try{d=r.Resolve();}catch{}
     if(d!=null&&d.HasBody){var sn=d.Module.Assembly.Name.Name;if(sn=="MergedUnity"||sn=="MergedShared"||sn=="Assembly-CSharp")q.Enqueue(Tuple.Create(d,cur.Item2+1,cur.Item3+" > "+d.DeclaringType.Name+"::"+d.Name));}
    }}
   Console.WriteLine((uni.Count==0?"PURE   ":"UNITY  ")+root.DeclaringType.FullName+"::"+root.Name+" reached="+visited+" unityRefs="+uni.Count);
   foreach(var kv in uni.Take(6))Console.WriteLine("     "+kv.Key+"   via "+kv.Value);
  }}}
