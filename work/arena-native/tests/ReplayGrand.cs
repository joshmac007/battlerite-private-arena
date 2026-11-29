using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayGrand
{
    public sealed class Fixture{
        public string Map {get;set;}
        public float[][] Bodies {get;set;}
        public float[] Heading {get;set;}
        public bool Bounce {get;set;}
        public bool Guard {get;set;}
        public float[][][] OpponentPaths {get;set;}
        public int[] Millis {get;set;}
    }
    public static void Run(string game,string path){
        var json=new JavaScriptSerializer();
        var rules=TeamArenaWorld.MirrorRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var f in json.Deserialize<Fixture[]>(File.ReadAllText(path))){
            var bodies=f.Bodies.Select(p=>new Vector2(p[0],p[1])).ToArray();
            var dir=new Vector2(f.Heading[0],f.Heading[1]).Normalized;
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,bodies,Path.Combine(game,@"Battlerite\Maps"),f.Map,
                new Vector2(),bakko,260,.6,0,new[]{ArenaChampion.Zander,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},
                equippedRites:new[]{f.Bounce?new[]{TeamArenaWorld.ArcaneShenanigans}:new int[0],null,null,null},mirrorRules:rules);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            int start=tick,release=-1,removed=-1,source=-1;
            double range=0;
            var hits=new List<object>();var turns=new List<object>();
            var prior=ids.Select((_,i)=>room.Vitals.HealthForPeer(i)).ToArray();
            room.GrandCreated+=s=>{release=room.Match.LastTick;range=s.Range;};
            room.GrandTurned+=(s,g,seconds)=>turns.Add(new{age=room.Match.LastTick-release,owner=s.Source,
                position=new[]{s.Origin.X,s.Origin.Y},heading=new[]{s.Heading.X,s.Heading.Y}});
            room.GrandTargets+=s=>{
                for(int i=0;i<ids.Length;i++){
                    double health=room.Vitals.HealthForPeer(i);
                    if(health!=prior[i])hits.Add(new{age=room.Match.LastTick-release,target=i,damage=prior[i]-health,owner=s.Source});
                    prior[i]=health;
                }
            };
            room.GrandRemoved+=(s,seconds)=>{removed=room.Match.LastTick;source=s.Source;};
            Action<int,InputFlags,Vector2> press=(seat,button,aim)=>{
                if(!room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Direction=aim,
                    HasAimLength=true,AimLength=8,Pressed=button}))throw new InvalidDataException("Grand Conjuration input refused");
            };
            press(0,InputFlags.Ability2,dir);room.Advance(tick++);
            press(0,InputFlags.Interrupt,dir);room.Advance(tick++);
            if(room.Mirrors[0].CardWinding || room.Mirrors[0].GrandReady!=0)throw new InvalidDataException("Interrupted M2 spent cooldown");
            start=tick;press(0,InputFlags.Ability2,dir);
            while(tick<=start+90 && removed<0){
                if(f.Guard && tick==start+18)press(1,InputFlags.Ability4,dir*(-1f));
                int age=tick-(start+29);
                if(f.OpponentPaths!=null && age>=0){
                    for(int opponent=0;opponent<f.OpponentPaths.Length;opponent++){
                        var pathFrames=f.OpponentPaths[opponent];
                        var frame=pathFrames[Math.Min(age,pathFrames.Length-1)];
                        var position=frame==null?new Vector2(40,40):new Vector2(frame[0],frame[1]);
                        room.Movement.AdvanceFlight(1+2*opponent,position,position,1);
                    }
                }
                double clock=tick/30.0;
                if(f.Millis!=null && age>=0){
                    int last=Math.Min(age,f.Millis.Length-1);
                    clock=(start+29)/30.0+f.Millis[last]/1000.0+(age-last)/30.0;
                }
                room.Advance(tick++,clock);
            }
            if(release!=start+29 || removed<=release || room.Mirrors[0].GrandReady!=release+180)
                throw new InvalidDataException("M2 windup, lifetime or cooldown changed");
            Console.WriteLine(json.Serialize(new{range,hits,turns,ownerAtEnd=source,endAge=removed-release,
                energy=ids.Select((_,i)=>room.Vitals.EnergyForPeer(i)).ToArray()}));
        }
    }
}
