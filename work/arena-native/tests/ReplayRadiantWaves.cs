using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayRadiantWaves
{
    public sealed class Fixture
    {
        public string Map {get;set;}
        public int Duration {get;set;}
        public int[] Gains {get;set;}
        public float[] Origin {get;set;}
        public float[] Aim {get;set;}
        public float[][] Ashka {get;set;}
        public float[][] Sirius {get;set;}
        public bool[] AshkaTravelling {get;set;}
        public int[] ElapsedMillis {get;set;}
    }
    static Vector2 Vec(float[] v){return new Vector2(v[0],v[1]);}
    public static void Run(string game,string path){
        var json=new JavaScriptSerializer();
        var bakko=StockBakkoRules.Load(game);var fire=StockAshkaRules.Load(game);
        var ulric=TeamArenaWorld.UlricRules.Load(game);
        var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
        double siriusRadius=double.Parse(StockBakkoRules.Find(rows,259914044,"States","SpellCollisionRadius"),CultureInfo.InvariantCulture);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var f in json.Deserialize<Fixture[]>(File.ReadAllText(path))){
            var origin=Vec(f.Origin);var aim=Vec(f.Aim).Normalized;
            var distant=new Vector2(19,8);
            // Seat 2 supplies Sirius's measured body path and installed spell radius.
            var room=new TeamArenaWorld(new[]{2,1,1,2},ids,new[]{origin,f.Ashka==null?distant:Vec(f.Ashka[0]),
                f.Sirius==null?distant:Vec(f.Sirius[0]),distant},Path.Combine(game,@"Battlerite\Maps"),f.Map,new Vector2(),
                bakko,260,siriusRadius,0,new[]{ArenaChampion.Ulric,ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Bakko},null,null,fire,ulric);
            int tick=0;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            int shieldStart=tick+ulric.CastTicks,end=shieldStart+f.Duration;
            var shots=new List<object>();var hits=new List<object>();
            room.RadiantRayLaunched+=(owner,t,o,h)=>shots.Add(new{age=t-end,origin=new[]{o.X,o.Y},angle=Math.Atan2(h.Y,h.X)*180/Math.PI});
            room.AshkaStatus+=(owner,target,type,ability,seconds,point)=>{
                if(ability==ulric.Ability && type==ulric.HitMarker)hits.Add(new{age=room.Match.LastTick-end,seat=target});
            };
            for(int age=-ulric.CastTicks;tick<=end+14;age++,tick++){
                var input=new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=aim,
                    Pressed=age==-ulric.CastTicks?InputFlags.Ability4:tick==end && f.Duration<ulric.DurationTicks?InputFlags.Interrupt:0};
                if(!room.Submit(0,tick,input))throw new InvalidDataException("Ulric input refused");
                int frame=Math.Min(14,Math.Max(0,tick-end));
                if(f.Ashka!=null)room.Movement.DisplaceTo(1,Vec(f.Ashka[frame]));
                if(f.Sirius!=null)room.Movement.DisplaceTo(2,Vec(f.Sirius[frame]));
                if(tick>=end && f.Ashka!=null){
                    // Drive the recorded travel state and transform. Ulric's wave still resolves contacts in the room.
                    var travel=room.Leaps[1];travel.Skill=fire.Fist;travel.Flying=f.AshkaTravelling[frame];
                    travel.Release=tick;travel.Finish=tick;
                }
                double seconds=tick<end?tick/30.0:end/30.0+f.ElapsedMillis[frame]/1000.0;
                room.Advance(tick,seconds);
                foreach(int gain in f.Gains)if(gain==age && !room.RadiantShields[0].AbsorbMelee(aim))
                    throw new InvalidDataException("Original shield charge fell outside the configured active period");
            }
            Console.WriteLine(json.Serialize(new{shots,hits,energy=room.Vitals.EnergyForPeer(0)}));
        }
    }
}
