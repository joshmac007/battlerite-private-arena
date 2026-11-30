// EffectsDump.exe <replay-substring> <out.jsonl>
// One JSON line per entity entry of the "interesting" kinds, carrying only the fields present in that entry:
//   {"t":tick,"ms":ms,"k":"s|u","e":index,"g":gen,"ty":typeName,"f":{field:value,...},"x":..,"y":..}
//   {"t":tick,"ms":ms,"k":"r","e":index,"g":gen,"ty":typeName}
// Interesting = Character-like (has MovementSpeed+Health), buff-like (Duration+Stacks+Target), or has Health.
// x/y come from the transform component after the state table (flag, hasPosition, float x, float y).
using System;using System.Collections.Generic;using System.Globalization;using System.IO;using System.Linq;using System.Text;
using Gameplay;using StunNetwork;
namespace DataHost{static class EffectsDump{
 static int Main(string[] a){RetailBoot.Install();return Run(a);}
 static bool Interesting(ObjectSchema s){return s.SlotOf("MovementSpeed")>=0&&s.SlotOf("Health")>=0 || s.SlotOf("Duration")>=0&&s.SlotOf("Stacks")>=0&&s.SlotOf("Target")>=0 || s.SlotOf("Health")>=0;}
 static string J(string s){var b=new StringBuilder("\"");foreach(var c in s){if(c==(char)34||c==(char)92)b.Append((char)92).Append(c);else if(c<32)b.Append(' ');else b.Append(c);}return b.Append((char)34).ToString();}
 static int Run(string[] a){
  System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
  var schema=NetworkSchema.Default;var cache=new Dictionary<int,bool>();
  var f=Directory.GetFiles(RetailPaths.Replays,"*.clientreplay").First(x=>Path.GetFileName(x).Contains(a[0]));
  var w=new ReplayWorld(f,schema);
  using(var o=new StreamWriter(a[1],false,new UTF8Encoding(false))){
   foreach(var t in w.Ticks()){
    foreach(var r in t.Removed){var fin=r.Final;if(fin==null||!Chk(cache,fin.Schema))continue;o.WriteLine("{\"t\":"+t.Number+",\"ms\":"+t.Ms+",\"k\":\"r\",\"e\":"+fin.Index+",\"g\":"+fin.Generation+",\"ty\":"+J(fin.TypeName??"?")+"}");}
    foreach(var e in t.Entries){
     if(!Chk(cache,e.Schema))continue;
     var sb=new StringBuilder();bool first=true;
     for(int i=0;i<e.Present.Length;i++){if(!e.Present[i])continue;var fd=e.Schema.Fields[i];if(fd.ValueType==GameValueType.StateList||fd.ValueType==GameValueType.GameValueList)continue;
      if(!first)sb.Append(',');first=false;sb.Append(J(fd.Label)).Append(':').Append(J(Fmt(fd.ValueType,e.Values[i])));}
     string xy="";
     if(e.TailBits>=3){try{var nb=new NetBufferIn(e.Tail,e.TailBits,0);nb.ReadBoolean();if(nb.ReadBoolean()){var x=nb.ReadFloat();var y=nb.ReadFloat();xy=",\"x\":"+x.ToString("R")+",\"y\":"+y.ToString("R");}}catch{}}
     o.WriteLine("{\"t\":"+t.Number+",\"ms\":"+t.Ms+",\"k\":\""+(e.Spawn?"s":"u")+"\",\"e\":"+e.Index+",\"g\":"+(e.Spawn?e.Generation:-1)+",\"ty\":"+J(e.Schema.Name??"?")+",\"f\":{"+sb+"}"+xy+"}");
    }}}
  return 0;}
  static string Fmt(GameValueType ty,GameValue v){switch(ty){case GameValueType.Bool:{bool b=v;return b?"1":"0";}case GameValueType.Float:{float x=v;return x.ToString("R");}case GameValueType.Int:{int n=v;return n.ToString();}default:return v.ToString();}}
 static bool Chk(Dictionary<int,bool> c,ObjectSchema s){bool b;if(!c.TryGetValue(s.Wire,out b))c[s.Wire]=b=Interesting(s);return b;}
}}
