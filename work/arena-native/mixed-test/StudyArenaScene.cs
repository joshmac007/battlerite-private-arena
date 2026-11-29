using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
public static class StudyArenaScene {
 public static void Main(string[] args) {
  using(var a=AssemblyDefinition.ReadAssembly(args[0]))
   foreach(var t in a.MainModule.Types) foreach(var m in t.Methods) {
    if(!m.HasBody) continue;
    if(t.FullName==args[1] && m.Name==args[2]){ foreach(var op in m.Body.Instructions) Console.WriteLine(op); break; }
    foreach(var op in m.Body.Instructions) {
      if(op.OpCode!=OpCodes.Ldc_I4)continue;
      if(op.Operand.ToString()==args[1] || op.Operand.ToString()==args[2]) { Console.WriteLine(t.FullName+" "+m.Name+" "+op);break; }
    }
   }
 }
}
