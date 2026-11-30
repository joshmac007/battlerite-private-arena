// OracleData.exe <game root> <type-name regex> [const/state-name regex]   resolved (inherited) constants and states of matching types
using System; using System.IO; using System.Linq; using System.Text.RegularExpressions; using DataHost;
class OracleData { static void Main(string[] a) {
  var o = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
  var cat = RetailCatalog.Load(a[0]); var tr = new Regex(a[1]); var nr = a.Length > 2 ? new Regex(a[2]) : null;
  foreach (var t in cat.Types.Where(t => tr.IsMatch(t.Name))) {
    o.WriteLine("== " + t.Name + " (" + t.Id + ") bases=" + string.Join(",", t.Bases.Select(b => b.Name)));
    foreach (var c in t.Consts.Values.Where(c => nr == null || nr.IsMatch(c.Name)).OrderBy(c => c.Name)) o.WriteLine("  C " + c.Name + " = " + c.Value + "   [" + c.Owner.Name + "]");
    foreach (var s in t.States.Values.Where(s => nr == null || nr.IsMatch(s.Name)).OrderBy(s => s.Name)) o.WriteLine("  S " + s.Name + " = " + s.Value + " sync=" + s.SyncType + "   [" + s.Owner.Name + "]");
  } } }
