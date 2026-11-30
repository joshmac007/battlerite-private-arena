using System; using System.Linq; using DataHost; using DataHost.Cast;
static class P { static int Main(){
  var cat = RetailCatalog.Load(@"D:\Steam\steamapps\common\Battlerite"); var lib = new AbilityLibrary(cat);
  var o = new System.IO.StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
  var sys = AbilitySystem.ForCharacter(lib, cat.Types.First(t=>t.Name=="Astronomer").Id);
  var spec = RecastSpec.FromRite(cat.Types.First(t=>t.Name=="LunaticUpgrade"), lib); o.WriteLine("lunatic: "+spec);
  o.WriteLine("whiplash: "+RecastSpec.FromRite(cat.Types.First(t=>t.Name=="WhiplashUpgrade"), lib));
  o.WriteLine("spiritguide: "+lib.Get(cat.Types.First(t=>t.Name=="SpiritGuideAbility").Id).Recast);
  o.WriteLine("booster: "+sys.Booster.AbilityType+" "+sys.Booster.Boost+" charged: "+sys.Charged.Ability.Name+" slot "+sys.Charged.SlotIndex);
  sys.GrantRecast(spec);
  sys.Press(1, 5); sys.Press(5, 40); sys.Press(5, 60); sys.Press(1, 80);
  for (int t=1;t<400;t++){ var f=sys.Step(t, new StatusFlags{Energy=double.NaN, WorldMs= t*1000L/30}); if (t==300) sys.Press(1,300); }
  foreach (var e in sys.Events) if (e.Kind!=CastEventKind.Rejected || true) o.WriteLine(e+" buff="+e.BuffType+" dur="+e.Duration);
  var ig = AbilitySystem.ForCharacter(lib, cat.Types.First(t=>t.Name=="Igniter").Id);
  var wf = lib.Get(cat.Types.First(t=>t.Name=="FireStormWildfireAbility").Id); o.WriteLine("wildfire ticks "+wf.ChannelTicks+" firestorm "+lib.Get(cat.Types.First(t=>t.Name=="FireStormAbility").Id).ChannelTicks);
  return 0; } }
