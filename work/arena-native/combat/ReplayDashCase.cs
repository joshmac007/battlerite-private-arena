using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay.GameObjects;
using MathCore;
using Point = StockBakkoCombat.Point;

// Exercises the private host's actual displacement and collision methods using
// the release transform and terrain of one original recording.
internal static class ReplayDashCase
{
    public sealed class Scenario
    {
        public string map {get;set;}
        public double[] caster {get;set;}
        public double[] target {get;set;}
        public double[] endpoint {get;set;}
        public float targetMapRadius {get;set;}
        public double targetSpellRadius {get;set;}
        public bool? spawnGatesOpen {get;set;}
        public bool dizzyingDash {get;set;}
        public bool ragingRam {get;set;}
        public int originalRelease {get;set;}
        public Dictionary<string,double[]> targetBeforeCarry {get;set;}
    }
    static Vector2 Native(Point p) {return new Vector2((float)p.X,(float)p.Y);}
    static Point Position(Vector2 p) {return new Point(p.X,p.Y);}
    static Point PointOf(double[] xy) {return new Point(xy[0],xy[1]);}
    static double[] XY(Vector2 p) {return new double[]{p.X,p.Y};}
    static void Main(string[] args)
    {
        RunCases(args);
    }
    internal static void RunCases(string[] args)
    {
        var json=new JavaScriptSerializer();
        var source=File.ReadAllText(args[2]);
        var scenarios=source.TrimStart().StartsWith("[")?json.Deserialize<Scenario[]>(source):new[]{json.Deserialize<Scenario>(source)};
        var baseRules=StockBakkoRules.Load(args[0],Path.Combine(args[1],"Gameplay.go.bin"));
        foreach(var scenario in scenarios)Run(json,args[1],scenario,scenario.ragingRam?baseRules.WithRagingRam():baseRules);
    }
    static void Run(JavaScriptSerializer json,string archive,Scenario scenario,StockBakkoRules rules)
    {
        var caster=PointOf(scenario.caster);
        bool hasTarget=scenario.target!=null;
        var target=hasTarget?PointOf(scenario.target):caster;
        var spawns=new[]{Native(caster),Native(target),Native(caster),Native(caster)};
        var ids=Enumerable.Range(1,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var players=new NativeVesperPlayers(ids,spawns);
        players.LoadArenaMap(Path.Combine(archive,"Maps"),scenario.map);
        players.SetArenaRadii(new[]{(float)rules.MapRadius,hasTarget?scenario.targetMapRadius:.5f,.5f,.5f});
        if(scenario.spawnGatesOpen!=false)players.OpenArenaGates();
        var dash=new StockBakkoDefense(rules,0,1,scenario.dizzyingDash);
        dash.Terrain=(start,heading,range)=>players.WallDistance(Native(start),Native(heading),(float)range);
        dash.Move=(seat,where)=>Position(players.DisplaceTo(seat,Native(where)));
        var bodies=new List<StockBakkoDefense.Body>();
        int damage=0, stunnedUntil=0,snareStart=-1,firstCarry=-1;
        dash.SnareOnRelease=(when,seat)=>snareStart=when;
        dash.SpawnStatus=effect=>{if(effect.Type==rules.CarryObject)firstCarry=effect.Tick;};
        dash.Damage=(seat,n)=>damage+=n;
        dash.Stun=(seat,until)=>stunnedUntil=until;
        var aim=PointOf(scenario.endpoint)-caster;
        if(!dash.Press(0,StockBakkoDefense.Slot.ShieldDash,aim))throw new InvalidDataException("Invalid release heading");
        for(int tick=0;tick<=40;tick++) {
            double[] observed;
            if(firstCarry<0 && dash.Dashing && scenario.targetBeforeCarry!=null &&
               scenario.targetBeforeCarry.TryGetValue((tick-dash.ReleaseTick).ToString(),out observed))
                players.DisplaceTo(1,Native(PointOf(observed)));
            bodies.Clear();
            if(hasTarget)bodies.Add(new StockBakkoDefense.Body{Peer=1,Team=2,Alive=true,Radius=scenario.targetSpellRadius,
                                                               Position=Position(players.OriginForPeer(1))});
            dash.Advance(tick,Position(players.OriginForPeer(0)),bodies);
            Console.WriteLine(json.Serialize(new {scenario.originalRelease,tick,release=dash.ReleaseTick,caster=XY(players.OriginForPeer(0)),
                target=hasTarget?XY(players.OriginForPeer(1)):null,carried=dash.Companion==1,damage,stunned=tick<stunnedUntil,
                firstCarry,snareStart,
                casterCanCast=!dash.BlocksOtherCasts(tick),targetCanCast=hasTarget?(bool?)(dash.Companion!=1&&tick>=stunnedUntil):null}));
        }
    }
}
