// KitProbe.exe <replay> <index|tFROM-TO> [gameRoot]: research aid. Index: type and selected fields of an entity index's first spawns.
// tFROM-TO: every spawn/removal in that tick range with Owner/Target/Team.
using System; using System.IO; using System.Linq; using System.Text.RegularExpressions; using DataHost;
static class KitProbe {
  static int Main(string[] a){ RetailPaths.GameRoot=a.Length>2?a[2]:@"D:\Steam\steamapps\common\Battlerite"; RetailBoot.Install(); return Run(a);} 
  static string G(EntityState e,string n){ Gameplay.GameValue v; return e.TryGet(n,out v)?v.ToString():"-"; }
  static int Run(string[] a){ var o=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
    var f=Directory.GetFiles(RetailPaths.Replays,"*.clientreplay").First(x=>x.Contains(a[0]));
    var w=new ReplayWorld(f,NetworkSchema.Default);
    if(a[1].StartsWith("t")){ var p=a[1].Substring(1).Split('-'); int t0=int.Parse(p[0]),t1=int.Parse(p[1]);
      foreach(var t in w.Ticks()){ if(t.Number<t0)continue; if(t.Number>t1)break;
        foreach(var e in t.Spawned) o.WriteLine("t"+t.Number+" ms"+t.Ms+" +"+e.TypeName+" "+e.Index+"/"+e.Generation+" own="+G(e,"Owner")+" tgt="+G(e,"Target")+" team="+G(e,"Team")+" pos="+G(e,"StartPosition")+" dir="+G(e,"Direction"));
        foreach(var r in t.Removed) if(r.Final!=null) o.WriteLine("t"+t.Number+" -"+r.Final.TypeName+" "+r.Index+" ["+string.Join(",",r.Record.Fields.Select(x=>(x.Name??x.Hash.ToString())+"="+x.Value))+"]");
        foreach(var e in t.Updated) if(e.TypeName=="Igniter"||e.TypeName=="ArenaDummy") o.WriteLine("t"+t.Number+" ~"+e.TypeName+" "+e.Index+" team="+G(e,"Team")+" hp="+G(e,"Health")+" dmg="+G(e,"Damage")+" en="+G(e,"Energy")+" pos="+(e.Movement!=null?e.Movement.Position.ToString():"-"));
      } return 0; }
    int idx=int.Parse(a[1]); int shown=0;
    foreach(var t in w.Ticks()){ foreach(var e in t.Spawned) if(e.Index==idx && shown<3){ shown++; o.WriteLine("t"+t.Number+" spawn "+e.TypeName+" team="+G(e,"Team")+" fields: "+string.Join(", ",e.Schema.Fields.Select(x=>x.Name))); }
      if(shown>=3) break; }
    return 0; } }
