using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayIntervene
{
    public sealed class Fixture
    {
        public string Map {get;set;}
        public float[] Origin {get;set;}
        public float[] Endpoint {get;set;}
        public float[][][] Others {get;set;}
        public bool Penitence {get;set;}
        public int PreviousAllyFavorTicks {get;set;}
        public int? CounterStart {get;set;}
        public float[] CounterDestination {get;set;}
    }
    static Vector2 Vec(float[] p){return new Vector2(p[0],p[1]);}
    public static void Run(string game,string file){
        var json=new JavaScriptSerializer();
        var bakko=StockBakkoRules.Load(game);var ashka=StockAshkaRules.Load(game);
        var ulric=TeamArenaWorld.UlricRules.Load(game);var sunrise=TeamArenaWorld.SunriseRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var f in json.Deserialize<Fixture[]>(File.ReadAllText(file))){
            var origin=Vec(f.Origin);var delta=Vec(f.Endpoint)-origin;
            var spawns=new Vector2[4];spawns[0]=origin;
            for(int j=0;j<3;j++)spawns[j+1]=f.Others[j]==null?origin+new Vector2(40,40):Vec(f.Others[j][0]);
            var room=new TeamArenaWorld(new[]{2,2,1,1},ids,spawns,Path.Combine(game,@"Battlerite\Maps"),f.Map,
                new Vector2(),bakko,260,.6,0,new[]{ArenaChampion.Ulric,ArenaChampion.Ashka,ArenaChampion.Ashka,ArenaChampion.Sirius},
                null,new[]{f.Penitence?new[]{TeamArenaWorld.InterveneRules.PenitenceRite}:null,null,null,null},ashka,ulric,sunrise);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            int press=tick+30,originalZero=press+3;
            if(f.PreviousAllyFavorTicks>0)room.FavorUntil[1]=originalZero+f.PreviousAllyFavorTicks;
            var effects=new List<object>();var poses=new List<float[]>();int release=-1;
            int? counterTick=null,stopped=null;
            room.InterveneStopped+=(seat,remaining)=>stopped=room.Match.LastTick+remaining;
            room.LeapStatus+=(seat,target,type,ability,duration,seconds,end,dir)=>{
                if(type==ulric.Intervene.Dash.Object)release=room.Match.LastTick;
                if(type==sunrise.Flight)counterTick=room.Match.LastTick;
            };
            room.AshkaStatus+=(seat,target,type,ability,seconds,point)=>{
                if(ability==ulric.Intervene.Dash.Ability)effects.Add(new{age=room.Match.LastTick-release,target,type,seconds});
            };
            double initialSiriusHealth=room.Vitals.HealthForPeer(3);
            while(tick<press+30 && (release<0 || tick<=release+16)){
                int age=Math.Max(0,tick-originalZero);
                for(int j=0;j<3;j++)if(f.Others[j]!=null && (j!=2 || !counterTick.HasValue))room.Movement.DisplaceTo(j+1,Vec(f.Others[j][age]));
                if(tick==press){
                    var input=new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=delta.Normalized,
                        HasAimLength=true,AimLength=delta.Length(),Pressed=InputFlags.Ability3};
                    if(!room.Submit(0,tick,input))throw new InvalidDataException("Space input refused");
                }
                if(f.CounterStart.HasValue && tick==originalZero+f.CounterStart.Value-(int)Math.Ceiling(sunrise.Windup*30)){
                    var aim=Vec(f.CounterDestination)-room.Movement.OriginForPeer(3);
                    var input=new NativeTrainingInput{Actor=ids[3],Ack=room.Match.LastTick,Direction=aim.Normalized,
                        HasAimLength=true,AimLength=aim.Length(),Pressed=InputFlags.Ability4};
                    if(!room.Submit(3,tick,input))throw new InvalidDataException("Sirius Q input refused");
                }
                room.Advance(tick);
                if(release>=0){var p=room.Movement.OriginForPeer(0);poses.Add(new[]{p.X,p.Y});}
                tick++;
            }
            if(poses.Count!=17)throw new InvalidDataException("Missing Intervene trajectory");
            Console.WriteLine(json.Serialize(new{poses,effects,windup=release-press,counterAge=counterTick-release,
                stoppedAge=stopped-release,damageToSirius=initialSiriusHealth-room.Vitals.HealthForPeer(3),counterEnergy=room.Vitals.EnergyForPeer(3)}));
        }
    }
}
