using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
class Audit {
 static Regex names=new Regex(@"WarAxe|BloodAxe|RootClaw|MeleeHit|SpellHit|DamageEvent|ApplyDamage|DealDamage|GameScript|RegisterScripts|Server(Only|Script|Game|World)|CastAbility|AbilitySystem|DamageTaken",RegexOptions.IgnoreCase);
 static HashSet<int> ids=new HashSet<int>{577419044,1460516254,-937345219,-1285709735,1664284122,-24554779};
 static IEnumerable<TypeDefinition> All(TypeDefinition t){ yield return t;foreach(var sub in t.NestedTypes) foreach(var child in All(sub)) yield return child;}
 static void Main(string[] args){foreach(var p in args){
  using(var asm=AssemblyDefinition.ReadAssembly(p)){int n=0,lit=0,attrs=0;
  foreach(var t in asm.MainModule.Types.SelectMany(All)){
   bool has=names.IsMatch(t.FullName) && !t.FullName.Contains("Glue");
   if(has)Console.WriteLine("type "+t.FullName);
   foreach(var a in t.CustomAttributes)try{foreach(var c in a.ConstructorArguments)if(c.Value is int && ids.Contains((int)c.Value)){Console.WriteLine("attribute "+t.FullName+" "+a.AttributeType+" "+c.Value);attrs++;}}catch{}
   foreach(var f in t.Fields)if(f.HasConstant && f.Constant is int && ids.Contains((int)f.Constant))Console.WriteLine("field "+f+" "+f.Constant);
   foreach(var m in t.Methods){
    if(names.IsMatch(m.Name)&&!t.FullName.Contains("Glue"))Console.WriteLine("method "+m.FullName);
    if(!m.HasBody)continue;n++;
    foreach(var i in m.Body.Instructions){
     if(i.OpCode.Code==Code.Ldc_I4 && ids.Contains((int)i.Operand)){Console.WriteLine("literal "+i.Operand+" in "+m.FullName);lit++;}
     if(i.OpCode.Code==Code.Ldstr && names.IsMatch((string)i.Operand) && ((string)i.Operand).Length<200)Console.WriteLine("string "+i.Operand+" in "+m.FullName);
    }
   }
  }
  Console.WriteLine("RESULT "+p+" methods="+n+" literals="+lit+" attrs="+attrs);
 } } }
}

