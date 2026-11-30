using System; using System.Linq; using DataHost;
static class P { static int Main(string[] a){
  var cat = RetailCatalog.Load(@"D:\Steam\steamapps\common\Battlerite");
  var o = new System.IO.StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
  foreach (var pat in a) foreach (var t in cat.Types.Where(x => x.Name.Contains(pat) && x.IsCharacterPath)) {
    o.WriteLine("== " + t.Name + " " + t.Id + " " + t.Path + " bases: " + string.Join(",", t.Ancestors.Skip(1).Select(b=>b.Name)));
    foreach (var c in t.Consts.Values.OrderBy(c=>c.Name)) { if (c.ValueType.Contains("Asset")||c.ValueType=="LocalizationAsset") continue; if (c.Owner.IsCharacterPath || c.Name.Contains("Recast")||c.Name.Contains("Charge")||c.Name.Contains("Channel")||c.Name.Contains("Duration")) { string v=c.Value; if (c.ValueType=="GameObjectTypeId"){ RetailType r; int id; if(int.TryParse(v.Trim(),out id)&&cat.TryGet(id,out r)) v += " ("+r.Name+")"; } o.WriteLine("   " + c.Owner.Name + "." + c.Name + " " + c.ValueType + " = " + v); } }
  }
  return 0; } }
