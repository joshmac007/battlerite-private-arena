using System; using System.Linq; using DataHost;
static class P { static int Main(string[] a){
  var cat = RetailCatalog.Load(@"D:\Steam\steamapps\common\Battlerite");
  var o = new System.IO.StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
  foreach (var name in a) foreach (var t in cat.Types.Where(x => x.Name==name)) {
    o.WriteLine("== " + t.Name + " " + t.Id + " " + t.Path + " bases: " + string.Join(",", t.Ancestors.Skip(1).Select(b=>b.Name)));
    foreach (var c in t.Consts.Values.OrderBy(c=>c.Name)) { if (c.ValueType.Contains("Asset")) continue; string v=c.Value; if (c.ValueType=="GameObjectTypeId"){ RetailType r; int id; if(int.TryParse(v.Trim(),out id)&&cat.TryGet(id,out r)) v += " ("+r.Name+")"; } o.WriteLine("   " + c.Owner.Name + "." + c.Name + " " + c.ValueType + " = " + v); }
    foreach (var s in t.States.Values.OrderBy(s=>s.Name)) o.WriteLine("   state " + s.Name + " " + s.SyncType + " = " + s.Value);
    if (t.OwnCreateObjects!=null) foreach (var co in t.OwnCreateObjects) o.WriteLine("   create " + co);
  }
  return 0; } }
