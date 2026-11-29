using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
class Hosts {
 static readonly int[] objectIds={713928362,1640974659,71616007,23,375275413,143096614};
 static IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var s in t.NestedTypes)foreach(var c in All(s))yield return c;}
 static void Main(string[] files){foreach(var file in files){try{
  using(var a=AssemblyDefinition.ReadAssembly(file)){var types=a.MainModule.Types.SelectMany(All).ToArray(); Console.WriteLine("ASSEMBLY "+file+" types="+types.Length);
  foreach(var t in types){
   foreach(var attr in t.CustomAttributes) if(attr.AttributeType.Name=="GameObjectTypeIdAttribute"){
    try{int id=(int)attr.ConstructorArguments[0].Value;if(objectIds.Contains(id))Console.WriteLine("REGISTER "+id+" "+t.FullName+" "+string.Join(" / ",t.Methods.Select(m=>m.FullName)));}catch{}
   }
   foreach(var m in t.Methods)if(m.HasBody){
    foreach(var i in m.Body.Instructions)if(i.OpCode.Code==Code.Ldc_I4 && (int)i.Operand==1783889892){
     var next=i.Next;var calls=new List<string>();for(int j=0;j<12 && next!=null;j++,next=next.Next)if(next.Operand is MethodReference)calls.Add(((MethodReference)next.Operand).Name);
     Console.WriteLine("TARGETSHIT "+m.FullName+" "+i.Offset+" "+string.Join(" -> ",calls));
    }
   }
  }
  var gc=types.SingleOrDefault(t=>t.Name=="DebugGameController");
  if(gc!=null){var d=gc.Methods.SingleOrDefault(m=>m.Name=="DebugHost");var fac=d==null?null:d.Body.Instructions.Select(i=>i.Operand as MethodReference).FirstOrDefault(m=>m!=null && m.Name=="Create");
   if(fac!=null)foreach(var m in fac.Resolve().DeclaringType.Methods)Console.WriteLine("FACTORY "+m.FullName+" = "+string.Join(" ",m.Body.Instructions.Select(i=>i.OpCode.Name)));
  } else {
   var helper=types.SingleOrDefault(t=>t.FullName=="UnityMain.UnityGameServerHelper");
   if(helper!=null)foreach(var m in helper.Methods)Console.WriteLine("FACTORY "+m.FullName+" = "+string.Join(" ",m.Body.Instructions.Select(i=>i.OpCode.Name)));
  }
  }
 }catch(Exception e){Console.WriteLine("ERROR "+file+" "+e.GetType()+" "+e.Message);}}}
}
