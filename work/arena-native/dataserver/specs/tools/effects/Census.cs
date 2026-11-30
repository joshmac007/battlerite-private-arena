// Census.exe <replay-substring> : entity type census (spawns per type) + field list of types matching regex
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.RegularExpressions;
using Gameplay;
namespace DataHost{static class Census{
 static readonly TextWriter Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
 static int Main(string[] a){RetailBoot.Install();return Run(a);}
 static int Run(string[] a){
  var schema=NetworkSchema.Default;
  if(a.Length>1&&a[0]=="--schema"){var re=new Regex(a[1]);foreach(var t in schema.Types)if(t!=null&&t.Name!=null&&re.IsMatch(t.Name)){Out.WriteLine("## "+t+" row "+t.Row);foreach(var f in t.Fields)Out.WriteLine("   "+f.Label+" "+f.ValueType+(f.ElementType!=GameValueType.None?"<"+f.ElementType+">":"")+" "+f.Sync+" def="+f.Default);}return 0;}
  var files=Directory.GetFiles(RetailPaths.Replays,"*.clientreplay").Where(f=>Path.GetFileName(f).Contains(a[0])).ToArray();
  foreach(var f in files){var w=new ReplayWorld(f,schema);var c=new Dictionary<string,int>();int ticks=0;
   foreach(var t in w.Ticks()){ticks++;foreach(var s in t.Spawned){var n=s.TypeName??("#"+s.TypeId);c[n]=c.ContainsKey(n)?c[n]+1:1;}}
   Out.WriteLine(Path.GetFileName(f)+" ticks "+ticks);foreach(var kv in c.OrderByDescending(k=>k.Value))Out.WriteLine("  "+kv.Value+"\t"+kv.Key);}
  return 0;}
}}
