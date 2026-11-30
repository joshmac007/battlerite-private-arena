using System; using System.Collections.Generic; using System.IO; using System.Linq; using DataHost; using Gameplay;
static class CastIntScan{
 static int Main(string[] a){ RetailBoot.Install(); return Run(a);}
 static double N(EntityState e,string f){GameValue v;if(!e.TryGet(f,out v))return double.NaN;try{switch(v.Type){case GameValueType.Float:{float x=v;return x;}case GameValueType.Int:{int x=v;return x;}case GameValueType.Bool:{bool x=v;return x?1:0;}}}catch{}return double.NaN;}
 static int Tid(EntityState e,string f){GameValue v;if(!e.TryGet(f,out v))return 0;if(v.Type==GameValueType.GameObjectTypeId){try{return ((Gameplay.GameObjects.GameObjectTypeId)v).Id;}catch{}}return 0;}
 class S{public int TravOn=-99999,TravOff=-99999,IntOn=-99999,IntOff=-99999;public bool Int,Trav,Imp,Ctrl,Cast;public int Ab;public double Cnt=double.NaN;}
 static TextWriter O=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
 static int Run(string[] a){
  var cat=RetailCatalog.Load(@"D:\Steam\steamapps\common\Battlerite");
  var jobs=new List<Tuple<string,NetworkSchema>>();
  foreach(var f in Directory.GetFiles(RetailPaths.Replays,"*.clientreplay")) if(ReplayReader.ReadHeader(f).GameplayVersion==410) jobs.Add(Tuple.Create(f,(NetworkSchema)null));
  var s409=NetworkSchema.LoadClient(@"C:\Users\joshm\AppData\Local\Temp\claude\2e47f53e005704c4\daa15bf4-aec6-4e65-a477-86c4c49c9729\scratchpad\v409",new NetworkSchemaOptions{GameplayVersion=409});
  var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var dir in new[]{RetailPaths.Replays,@"D:\Steam\steamapps\common\Battlerite\Old\409\ClientReplays"}) foreach(var f in Directory.GetFiles(dir,"*.clientreplay")) if(seen.Add(Path.GetFileName(f))&&ReplayReader.ReadHeader(f).GameplayVersion==409) jobs.Add(Tuple.Create(f,s409));
  var cnt=new Dictionary<string,int[]>(); // ability -> [starts, startsWhileInt, startsWhileIntTrav, startsWhileIntNotImp]
  Func<int,string> nm=id=>{RetailType t;return cat.TryGet(id,out t)?t.Name:id.ToString();};
  foreach(var j in jobs){
   var w=new ReplayWorld(j.Item1,j.Item2); var st=new Dictionary<EntityState,S>();
   foreach(var t in w.Ticks()){
    foreach(var e in t.Updated){
     if(!e.Has("IsInterrupted")||!e.Has("CastingAbilityType")) continue;
     S p; bool had=st.TryGetValue(e,out p);
     var n=new S{Int=N(e,"IsInterrupted")==1,Trav=N(e,"IsTravelling")==1,Imp=N(e,"IsMovementImpaired")==1,Ctrl=N(e,"IsMovementControlled")==1,Cast=N(e,"IsCasting")==1,Ab=Tid(e,"CastingAbilityType"),Cnt=N(e,"AbilityCastCount")};
     if(had){n.TravOn=p.TravOn;n.TravOff=p.TravOff;n.IntOn=p.IntOn;n.IntOff=p.IntOff;if(n.Trav&&!p.Trav)n.TravOn=t.Number;if(!n.Trav&&p.Trav)n.TravOff=t.Number;if(n.Int&&!p.Int)n.IntOn=t.Number;if(!n.Int&&p.Int)n.IntOff=t.Number;}
     st[e]=n; if(!had) continue;
     bool start=(n.Ab!=0&&n.Ab!=p.Ab)||(n.Cast&&!p.Cast)||(!double.IsNaN(n.Cnt)&&!double.IsNaN(p.Cnt)&&n.Cnt>p.Cnt&&n.Ab!=0);
     if(!start) continue;
     string k=nm(n.Ab); int[] c; if(!cnt.TryGetValue(k,out c)) cnt[k]=c=new int[5];
     c[0]++; if(System.Text.RegularExpressions.Regex.IsMatch(k,"FrogLeapRecast|UTurn|LastMinute|InstinctRecast|DisplaceRecast|BounceAbility|GrandArrival|DragonPalmRecast|QuickStrike")) O.WriteLine("EV "+k+" sinceTravOn="+(t.Number-n.TravOn)+" sinceTravOff="+(t.Number-n.TravOff)+" sinceIntOn="+(t.Number-n.IntOn)+" sinceIntOff="+(t.Number-n.IntOff)+" trav="+n.Trav+" int="+n.Int); if(p.Int){c[1]++; if(p.Trav)c[2]++; if(!p.Imp)c[3]++; if(p.Ctrl)c[4]++;}
    }
   }
  }
  foreach(var kv in cnt.Where(x=>x.Value[1]>0||System.Text.RegularExpressions.Regex.IsMatch(x.Key,"Recast|LastMinute|UTurn|Bounce|QuickStrike|GrandArrival|Leap|Hop|Relocate")).OrderByDescending(x=>x.Value[1])) O.WriteLine(kv.Key+"\tstarts="+kv.Value[0]+"\twhileInterrupted="+kv.Value[1]+"\t+travelling="+kv.Value[2]+"\tnotImpaired="+kv.Value[3]+"\tcontrolled="+kv.Value[4]);
  O.WriteLine("abilities with starts: "+cnt.Count+", total starts "+cnt.Values.Sum(x=>x[0])+", while interrupted "+cnt.Values.Sum(x=>x[1]));
  return 0;}}
