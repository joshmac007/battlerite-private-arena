using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using Point=StockBakkoCombat.Point;

// The solver and cast lifecycle here are the ones bound to the private room.
internal static class ReplayFireball
{
    public sealed class Case
    {
        public int tick,ability;
        public double[] caster,direction,dummy;
    }
    public sealed class StormFrame
    {
        public int tick;
        public bool wildfire;
        public int[] targetTypes;
        public double[] caster,aim;
        public double[][] targets;
    }
    public sealed class ChannelCase
    {
        public int ability,cutoff;
        public bool interruptAfterAdvance;
    }
    internal static void RunChannels(string game,string path)
    {
        var rules=StockAshkaRules.Load(game);
        var codec=new JavaScriptSerializer();
        var bodies=new List<StockThornCombat.Body>();
        foreach(var scenario in codec.Deserialize<ChannelCase[]>(File.ReadAllText(path))){
            bool wildfire=scenario.ability==rules.Wildfire.Ability || scenario.ability==rules.HeatWildfire.Ability;
            bool heat=scenario.ability==rules.Heat.Ability || scenario.ability==rules.HeatWildfire.Ability;
            var fire=new StockAshkaCombat(rules,0,1,wildfire,heat);
            if(fire.Storm.Ability!=scenario.ability)throw new InvalidDataException("Unknown Fire Storm variant");
            var shots=new List<int>();
            int now=0,release=-1,end=-1;
            fire.Terrain=(p,h,d)=>double.PositiveInfinity;
            fire.Launched=f=>shots.Add(f.StartTick-release);
            fire.ChannelChanged=on=>{if(on)release=now;else end=now;};
            for(now=0;now<110;now++){
                bool cutoff=release>=0 && scenario.cutoff>=0 && now-release==scenario.cutoff;
                fire.Input(now,new Point(1,0),cutoff && !scenario.interruptAfterAdvance,false,now==0);
                fire.Advance(now,new Point(0,0),bodies);
                if(cutoff && scenario.interruptAfterAdvance)fire.Cancel();
            }
            if(release<0 || end<release)throw new InvalidDataException("Missing private channel edge");
            Console.WriteLine(codec.Serialize(new{ability=fire.Storm.Ability,windup=release,duration=end-release,shots}));
        }
    }
    internal static void RunStorm(string game,string path)
    {
        var rules=StockAshkaRules.Load(game);
        var codec=new JavaScriptSerializer();
        var definitions=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
        var frames=codec.Deserialize<StormFrame[]>(File.ReadAllText(path));
        if(Array.IndexOf(frames[0].targetTypes,1626604741)>=0 &&
           (StockBakkoRules.Find(definitions,1626604741,"Constants","Spawner")!="1033884664" ||
            StockBakkoRules.Find(definitions,1033884664,"Constants","Rune")!="1626604741"))
            throw new InvalidDataException("The original orb and its map spawner must reference each other.");
        var radii=Array.ConvertAll(frames[0].targetTypes,id=>double.Parse(
            StockBakkoRules.Find(definitions,id,"States","SpellCollisionRadius"),System.Globalization.CultureInfo.InvariantCulture));
        var fire=new StockAshkaCombat(rules,0,1,frames[0].wildfire);
        fire.Terrain=(p,h,d)=>double.PositiveInfinity;
        Console.WriteLine(codec.Serialize(new{kind="geometry",radii,speed=fire.Storm.Speed,radius=fire.Storm.Radius,range=fire.Storm.Range}));
        int now=0;
        fire.ChannelChanged=on=>Console.WriteLine(codec.Serialize(new{tick=now,kind=on?"channel":"end"}));
        fire.Launched=f=>Console.WriteLine(codec.Serialize(new{tick=now,kind="bolt",x=f.Start.X,y=f.Start.Y}));
        fire.Stopped=(f,target,s)=>Console.WriteLine(codec.Serialize(new{tick=now,kind="stop",launch=f.StartTick,target,seconds=s}));
        fire.Impact=(source,target,skill)=>Console.WriteLine(codec.Serialize(new{tick=now,kind="impact",target,damage=skill.Damage,energy=skill.Gain}));
        foreach(var frame in frames){
            var bodies=new List<StockThornCombat.Body>();
            for(int j=0;j<frame.targets.Length;j++){
                var xy=frame.targets[j];if(xy==null)continue;
                bodies.Add(new StockThornCombat.Body{Peer=j+1,Team=2,Alive=true,Radius=radii[j],Position=new Point(xy[0],xy[1])});
            }
            var origin=new Point(frame.caster[0],frame.caster[1]);
            fire.Input(frame.tick,new Point(frame.aim[0],frame.aim[1]),false,false,frame.tick==0);
            now=frame.tick;fire.Advance(now,origin,bodies);
        }
    }
    internal static void Run(string game,string path)
    {
        var rules=StockAshkaRules.Load(game);
        var codec=new JavaScriptSerializer();
        var definitions=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
        double dummyRadius=double.Parse(StockBakkoRules.Find(definitions,402645651,"States","SpellCollisionRadius"),
            System.Globalization.CultureInfo.InvariantCulture);
        foreach(var c in codec.Deserialize<Case[]>(File.ReadAllText(path))){
            var fire=new StockAshkaCombat(rules,0,1);
            fire.Terrain=(p,h,d)=>double.PositiveInfinity;
            var origin=new Point(c.caster[0],c.caster[1]);
            var aim=new Point(c.direction[0],c.direction[1]);
            var bodies=new List<StockThornCombat.Body>();
            if(c.ability==rules.Chain[1].Ability){
                fire.Input(0,aim,false,true);
                for(int t=0;t<30;t++)fire.Advance(t,origin,bodies);
            }
            bodies.Add(new StockThornCombat.Body{Peer=1,Team=2,Alive=true,Radius=dummyRadius,Position=new Point(c.dummy[0],c.dummy[1])});
            int start=30,release=-1,impact=-1,damage=0,gain=0;
            double contactSeconds=0;
            Point launch=new Point();
            fire.Launched=shot=>{release=shot.StartTick;launch=shot.Start;};
            fire.Impact=(source,target,skill)=>{damage=skill.Damage;gain=skill.Gain;};
            fire.Input(start,aim,false,true);
            if(fire.Skill.Ability!=c.ability)throw new InvalidDataException("Wrong chain member.");
            for(int t=start;t<=start+60;t++){
                int now=t;fire.Stopped=(shot,target,seconds)=>{if(target==1){impact=now;contactSeconds=seconds;}};
                fire.Advance(t,origin,bodies);
            }
            Console.WriteLine(codec.Serialize(new{c.tick,c.ability,start,release,impact,contactSeconds,launch=new[]{launch.X,launch.Y},damage,gain}));
        }
    }
}
