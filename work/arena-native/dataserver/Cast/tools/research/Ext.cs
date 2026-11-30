// Dump all spawns/removals and changed fields of every entity per tick from v410 replays.
using System; using System.IO; using System.IO.Compression; using System.Linq; using System.Collections.Generic; using System.Globalization;
using DataHost; using Gameplay; using Gameplay.GameObjects; using MathCore;
static class P {
  static RetailCatalog cat;
  static string Fmt(GameValue v){
    try { switch(v.Type){
      case GameValueType.Float: { float x=v; return x.ToString("0.####",CultureInfo.InvariantCulture);} 
      case GameValueType.Int: case GameValueType.Byte: case GameValueType.Short: { int x=v; return x.ToString(); }
      case GameValueType.Bool: { bool x=v; return x?"1":"0"; }
      case GameValueType.Vector2: { Vector2 x=v; return x.X.ToString("0.###",CultureInfo.InvariantCulture)+","+x.Y.ToString("0.###",CultureInfo.InvariantCulture); }
      case GameValueType.GameObjectId: { GameObjectId g=v; return "#"+g.Index; }
      case GameValueType.GameObjectTypeId: { int id=((GameObjectTypeId)v).Id; RetailType t; return id==0?"0":cat.TryGet(id,out t)?t.Name:id.ToString(); }
      default: return v.Type.ToString();
    } } catch { return "?"; }
  }
  static int Main(string[] a){
    RetailPaths.GameRoot=@"D:\Steam\steamapps\common\Battlerite"; RetailBoot.Install();
    return Run(a);
  }
  static int Run(string[] a){
    cat = RetailCatalog.Load(RetailPaths.GameRoot);
    using (var o = new StreamWriter(new GZipStream(File.Create(a[0]), CompressionLevel.Optimal))) {
      foreach (var rn in a.Skip(1)) {
        var file = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").First(x => Path.GetFileName(x).Contains(rn));
        o.WriteLine("REC\t"+rn);
        var w = new ReplayWorld(file, NetworkSchema.Default);
        var seen=new HashSet<int>();
        foreach (var t in w.Ticks()) {
          if (!seen.Add(t.Number)) continue;
          o.WriteLine("T\t"+t.Number+"\t"+t.Ms);
          foreach (var r in t.Removed) o.WriteLine("X\t"+t.Number+"\t"+r.Index+"\t"+r.Record.Generation+"\t"+(r.Final==null?"":r.Final.TypeName));
          foreach (var e in t.Entries) {
            var st = w.Entity(e.Index); if (st==null || e.Schema==null) continue;
            var parts=new List<string>();
            for (int i=0;i<e.Schema.Fields.Length;i++){ if(!e.Present[i]) continue; var f=e.Schema.Fields[i]; if (f.Name=="Position"&&!e.Spawn && st.TypeName!=null && false) continue; { string val=Fmt(e.Values[i]); if (e.Items[i]!=null) val="["+string.Join(";",e.Items[i].Select(x=>Fmt(x)))+"]"; parts.Add((f.Name??("h"+f.Hash))+"="+val); } }
            Vector2 pos; if (e.TryGetComponentPosition(out pos)) parts.Add("pos="+pos.X.ToString("0.###",CultureInfo.InvariantCulture)+","+pos.Y.ToString("0.###",CultureInfo.InvariantCulture));
            o.WriteLine((e.Spawn?"S":"U")+"\t"+t.Number+"\t"+e.Index+"\t"+st.Generation+"\t"+st.TypeName+"\t"+string.Join("\x1f",parts));
          }
        }
        Console.Error.WriteLine("done "+rn);
      }
    }
    return 0;
  }
}
