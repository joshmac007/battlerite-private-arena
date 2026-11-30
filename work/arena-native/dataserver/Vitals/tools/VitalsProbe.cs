// VitalsProbe.exe <replay-substring> <tick,tick,...> [window]: lists spawned/removed entity types (all types) near the given ticks,
// with positions, plus champion positions. Investigation tool for specs/vitals.md.
using System;using System.Collections.Generic;using System.IO;using System.Linq;using Gameplay;
namespace DataHost{static class VitalsProbe{
 static TextWriter Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
 static int Main(string[] a){RetailBoot.Install();return Run(a);}
 static int Run(string[] a){
  var f=Directory.GetFiles(RetailPaths.Replays,"*.clientreplay").First(x=>Path.GetFileName(x).Contains(a[0]));
  var ticks=new HashSet<int>(a[1].Split(',').Select(int.Parse));int w=a.Length>2?int.Parse(a[2]):2;
  var world=new ReplayWorld(f,NetworkSchema.Default);
  foreach(var t in world.Ticks()){
   bool near=ticks.Any(x=>t.Number>=x-w&&t.Number<=x);if(!near)continue;
   foreach(var s in t.Spawned){string ex="";if(s.TypeName=="EffectEventSpell")ex=" eff="+s.Get("Effect")+" tgt="+s.Get("Target")+" own="+s.Get("Owner");Out.WriteLine(t.Number+" S "+s.Index+"/"+s.Generation+" "+s.TypeName+" "+s.Position+ex);}
   foreach(var r in t.Removed)if(r.Final!=null)Out.WriteLine(t.Number+" R "+r.Index+"/"+r.Final.Generation+" "+r.Final.TypeName+" "+r.Final.Position+" "+string.Join(";",r.Record.Fields.Select(x=>(x.Name??x.Hash.ToString())+"="+x.Value))+(r.Final.Has("EnergyAmount")?" EnergyAmount="+r.Final.Get("EnergyAmount"):""));
  }
  return 0;}
}}
