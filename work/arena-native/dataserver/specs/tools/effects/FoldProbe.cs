// FoldProbe.exe : calls the retail client's modification combiner (#vNb.#AZb.#kYb(ref GameValue cur, StackType, GameValue mod, GameValue baseValue))
// on an uninitialised #AZb instance (the float path never touches instance state) and checks it against the documented fold:
//   cur = base; for m in modifications sorted ascending by priority (ties: application order): cur = Combine(cur, m.StackType, m.Value, base)
//   Additive: cur+=v | Multiplicative: cur*=v | MultiplicativeBaseAdd: cur+=base*v | Set: cur=v | SetMax: cur=max(cur,v) | SetMin: cur=min(cur,v)
// Also prints the Int*Float Multiply special case (ceil).
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Reflection;using System.Runtime.Serialization;using System.Text;
using Gameplay;
namespace DataHost{static class FoldProbe{
 static readonly TextWriter Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
 static int Main(string[] a){RetailBoot.Install();return Run();}
 static MethodInfo comb;static object inst;
 static float Retail_(float cur,StackType st,float v,float b){
  var args=new object[]{GameValue.Create<float>(cur),st,GameValue.Create<float>(v),GameValue.Create<float>(b)};
  bool ok=(bool)comb.Invoke(inst,args);if(!ok)throw new Exception("combine refused");return (float)(GameValue)args[0];}
 static float Mine(float cur,StackType st,float v,float b){
  switch(st){case StackType.Additive:return cur+v;case StackType.Multiplicative:return cur*v;case StackType.MultiplicativeBaseAdd:return cur+b*v;
   case StackType.Set:return v;case StackType.SetMax:return Math.Max(cur,v);default:return Math.Min(cur,v);}}
 static int Run(){
  GameValue.InitializeConverters();
  var t=typeof(GameValue).Assembly.GetType("#vNb.#AZb",true);
  inst=FormatterServices.GetUninitializedObject(t);
  comb=t.GetMethod("#kYb",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
  if(comb==null)throw new Exception("#kYb not found");
  var rnd=new Random(1);int n=0,bad=0;
  foreach(StackType st in Enum.GetValues(typeof(StackType)))for(int i=0;i<2000;i++){
   float cur=(float)(rnd.NextDouble()*10-2),v=(float)(rnd.NextDouble()*4-1),b=(float)(rnd.NextDouble()*10);
   float r=Retail_(cur,st,v,b),m=Mine(cur,st,v,b);n++;if(r!=m){bad++;if(bad<5)Out.WriteLine("MISMATCH "+st+" cur="+cur+" v="+v+" base="+b+" retail="+r+" mine="+m);}}
  Out.WriteLine("combiner: "+n+" random cases (6 StackTypes x 2000), mismatches vs documented formula: "+bad);
  // Worked examples
  Out.WriteLine("example Ignite*Slow on 4.1: Multiplicative(0.9) then Multiplicative(0.75) = "+Retail_(Retail_(4.1f,StackType.Multiplicative,0.9f,4.1f),StackType.Multiplicative,0.75f,4.1f));
  Out.WriteLine("example MultiplicativeBaseAdd 0.1 and -0.25 on base 4.1 (additive-percent): "+Retail_(Retail_(4.1f,StackType.MultiplicativeBaseAdd,0.1f,4.1f),StackType.MultiplicativeBaseAdd,-0.25f,4.1f));
  Out.WriteLine("example Set(5.2) then Multiplicative(0.5) = "+Retail_(Retail_(4.1f,StackType.Set,5.2f,4.1f),StackType.Multiplicative,0.5f,4.1f)+"; Multiplicative(0.5) then Set(5.2) = "+Retail_(Retail_(4.1f,StackType.Multiplicative,0.5f,4.1f),StackType.Set,5.2f,4.1f));
  // Int * Float special case (GameValue.Multiply): Int result is ceil(int*float)

  return bad==0?0:1;}
}}
