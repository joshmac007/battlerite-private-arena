// Live drill observations from a client recording (what the caster's client actually received).
//
// LiveDrillObserve.exe <run dir> [--client client-1] [--out <json>]
// Reads the host's drill-start events (shadow.ndjson: drill id, start tick, window) and decodes the client's
// recording with the client's private schema. Per drill window it writes per-tick hero samples for the caster (200)
// and the drill targets (210 enemy seat, 212 ally seat): cast count / casting flags / casting ability, energy, health,
// shield, position; plus every spawn (tick, index, type) and removal (tick, index, type) inside the window and the
// envelope ms of each tick. mixed-test/score_live_drills.py evaluates the drill expectations on this.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;

namespace DataHost.Host
{
    static class LiveDrillObserve
    {
        static readonly TextWriter Out=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
        static int Main(string[] args)
        {
            RetailBoot.Install();
            try{return Run(args);}catch(Exception ex){Out.WriteLine(ex);return 2;}
        }
        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}

        sealed class Win{public int K,Start,Window;public string Id;public List<object[]> Ticks=new List<object[]>();public List<object[]> Spawns=new List<object[]>(),Removes=new List<object[]>(),Hits=new List<object[]>(),Releases=new List<object[]>();}

        static int Run(string[] args)
        {
            string run=args[0];string client=Arg(args,"--client")??"client-1";
            string outPath=Arg(args,"--out")??Path.Combine(run,"live-drills-"+client+".json");
            var wins=new List<Win>();
            var rx=new Regex("\"event\":\"drill-start\",\"k\":(\\d+),\"drill\":\"([^\"]+)\",\"tick\":(\\d+),\"window\":(\\d+)");
            foreach(var line in File.ReadLines(Path.Combine(run,"shadow.ndjson"))){
                var m=rx.Match(line);if(!m.Success)continue;
                wins.Add(new Win{K=int.Parse(m.Groups[1].Value),Id=m.Groups[2].Value,Start=int.Parse(m.Groups[3].Value),Window=int.Parse(m.Groups[4].Value)});
            }
            // Server-side hits of each window (host log, sim events "T Hit Type sA->sB amount (note)"): the scorer separates DoT
            // ticks and other sources from the tested cast object's impact damage, as the offline damage check does.
            var hx=new Regex(@"""event"":""sim"",""tick"":(\d+),""e"":""\d+ Hit (\S+) s(\d+)->s(\d+)(?: (-?[0-9.]+))?(?: \(([^)]*)\))?""");
            foreach(var line in File.ReadLines(Path.Combine(run,"shadow.ndjson"))){
                var m=hx.Match(line);if(!m.Success)continue;
                int t=int.Parse(m.Groups[1].Value);
                var w=wins.FirstOrDefault(x=>t>=x.Start && t<x.Start+x.Window);if(w==null)continue;
                double amt=m.Groups[5].Success?double.Parse(m.Groups[5].Value,System.Globalization.CultureInfo.InvariantCulture):0;
                w.Hits.Add(new object[]{t-w.Start,m.Groups[2].Value,int.Parse(m.Groups[3].Value),int.Parse(m.Groups[4].Value),amt,m.Groups[6].Success?m.Groups[6].Value:""});
            }
            // Server Released events (host log "T Released Ability sA [cost]"): offline energy.release is that event's cost
            var rx2=new Regex(@"""event"":""sim"",""tick"":(\d+),""e"":""\d+ Released (\S+) s0(?: (-?[0-9.]+))?");
            foreach(var line in File.ReadLines(Path.Combine(run,"shadow.ndjson"))){
                var m=rx2.Match(line);if(!m.Success)continue;
                int t=int.Parse(m.Groups[1].Value);
                var w=wins.FirstOrDefault(x=>t>=x.Start && t<x.Start+x.Window);if(w==null)continue;
                w.Releases.Add(new object[]{t-w.Start,m.Groups[2].Value,m.Groups[3].Success?double.Parse(m.Groups[3].Value,System.Globalization.CultureInfo.InvariantCulture):0.0});
            }
            var replay=Directory.GetFiles(Path.Combine(run,client,@"Battlerite\ClientReplays"),"*.clientreplay").OrderBy(f=>f).Last();
            var schema=NetworkSchema.LoadClient(Path.Combine(run,client));
            var rw=new ReplayWorld(replay,schema);rw.Codec.DecodeComponents=true;
            var typeOf=new Dictionary<int,string>();
            string[] heroFields={"AbilityCastCount","IsCasting","IsPostCasting","CastingAbilityType","Energy","Health","Shield","Rage"};
            int[] heroes={200,210,212,214};
            int wi=0;
            foreach(var t in rw.Ticks()){
                while(wi<wins.Count && t.Number>=wins[wi].Start+wins[wi].Window)wi++;
                if(wi>=wins.Count)break;
                foreach(var e in t.Spawned)typeOf[e.Index]=e.Schema.Name;
                var w=wins[wi];
                if(t.Number<w.Start)continue;
                int rel=t.Number-w.Start;
                var row=new List<object>{rel,t.Ms};
                foreach(int h in heroes){
                    var st=rw.Entity(h);
                    if(st==null){row.Add(null);continue;}
                    var vals=new List<object>();
                    foreach(var f in heroFields){GameValue v;vals.Add(st.TryGet(f,out v)?Num(v,schema):(object)null);}
                    var p=st.Position;vals.Add(p.HasValue?(object)Math.Round(p.Value.X,3):null);vals.Add(p.HasValue?(object)Math.Round(p.Value.Y,3):null);
                    row.Add(vals.ToArray());
                }
                w.Ticks.Add(row.ToArray());
                // 4th element: the spawn's Target hero index (buffs and statuses carry it), so the scorer can count a hit that
                // changes no health / shield / position (e.g. a Petrify) like the offline Hit event; -1 when absent.
                foreach(var e in t.Spawned){
                    int target=-1;GameValue tv;
                    try{if(e.TryGet("Target",out tv) && tv.Type==GameValueType.GameObjectId)target=(int)((GameObjectId)tv).Index;}catch{}
                    w.Spawns.Add(new object[]{rel,e.Index,e.Schema.Name,target});
                }
                foreach(var r in t.Removed){string n;typeOf.TryGetValue(r.Index,out n);w.Removes.Add(new object[]{rel,r.Index,r.Final!=null?r.Final.Schema.Name:n});}
            }
            var report=new Dictionary<string,object>{{"run",Path.GetFileName(run)},{"client",client},{"replay",Path.GetFileName(replay)},
                {"heroFields",heroFields.Concat(new[]{"X","Y"}).ToArray()},{"heroes",heroes},
                {"drills",wins.Select(w=>new Dictionary<string,object>{{"k",w.K},{"id",w.Id},{"start",w.Start},{"window",w.Window},{"ticks",w.Ticks},{"spawns",w.Spawns},{"removes",w.Removes},{"hits",w.Hits},{"releases",w.Releases}}).ToList()}};
            File.WriteAllText(outPath,new JavaScriptSerializer{MaxJsonLength=int.MaxValue}.Serialize(report));
            Out.WriteLine("drill windows "+wins.Count+", wrote "+outPath);
            return 0;
        }

        static object Num(GameValue v,NetworkSchema schema)
        {
            switch(v.Type){
                case GameValueType.Float:return Math.Round((float)v,3);
                case GameValueType.Int:return (int)v;
                case GameValueType.Bool:return (bool)v?1:0;
                case GameValueType.GameObjectTypeId:{int id=((GameObjectTypeId)v).Id;return id==0?"":(schema.TypeName(id)??id.ToString());}
                default:return v.ToString();
            }
        }
    }
}
