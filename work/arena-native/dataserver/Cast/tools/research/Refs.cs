using System; using System.Linq; using DataHost;
static class P { static int Main(string[] a){
  var cat = RetailCatalog.Load(@"D:\Steam\steamapps\common\Battlerite");
  var o = new System.IO.StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
  foreach (var name in a) {
    var targets = cat.Types.Where(x => x.Name==name).ToList();
    foreach (var tg in targets) {
      o.WriteLine("### refs to "+tg.Name+" "+tg.Id+" "+tg.Path);
      foreach (var t in cat.Types) foreach (var c in t.OwnConsts) if (c.ValueType=="GameObjectTypeId" && c.Value.Trim()==tg.Id.ToString()) o.WriteLine("   "+t.Name+" ("+t.Path+")."+c.Name);
      foreach (var t in cat.Types) if (t.OwnCreateObjects!=null) foreach (var co in t.OwnCreateObjects) if (co.ToString().Contains(tg.Id.ToString())) o.WriteLine("   create "+t.Name+": "+co);
    }
  }
  return 0; } }
