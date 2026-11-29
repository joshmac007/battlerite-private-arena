using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayUlricHammer
{
    public sealed class Fixture
    {
        public string Map { get; set; }
        public int Ability { get; set; }
        public float[] Origin { get; set; }
        public float[] Aim { get; set; }
        public float[] Sirius { get; set; }
        public float[] Ashka { get; set; }
        public bool AshkaAvoiding { get; set; }
        public bool Enchanted { get; set; }
        public bool Favor { get; set; }
    }
    static Vector2 Vec(float[] xy){return new Vector2(xy[0],xy[1]);}
    public static void Run(string game,string path)
    {
        var json=new JavaScriptSerializer();
        var bakko=StockBakkoRules.Load(game);
        var fire=StockAshkaRules.Load(game);
        var ulric=TeamArenaWorld.UlricRules.Load(game);
        var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
        var siriusRadius=double.Parse(StockBakkoRules.Find(rows,259914044,"States","SpellCollisionRadius"),CultureInfo.InvariantCulture);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var f in json.Deserialize<Fixture[]>(File.ReadAllText(path))){
            var origin=Vec(f.Origin);
            var distant=origin+new Vector2(40,40);
            var room=new TeamArenaWorld(new[]{2,1,1,2},ids,new[]{origin,f.Sirius==null?distant:Vec(f.Sirius),
                f.Ashka==null?distant:Vec(f.Ashka),distant},
                Path.Combine(game,@"Battlerite\Maps"),f.Map,new Vector2(),bakko,260,siriusRadius,0,
                new[]{ArenaChampion.Ulric,ArenaChampion.Bakko,ArenaChampion.Ashka,ArenaChampion.Bakko},null,
                new[]{f.Enchanted?new[]{TeamArenaWorld.HammerKit.EnchantedWeapon}:null,null,null,null},fire,ulric);
            int tick=0;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            // Use the normal cast chain. Sample health and energy only around the requested swing.
            Action<bool> swing=observed=>{
                var input=new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,
                    Direction=Vec(f.Aim).Normalized,Pressed=InputFlags.Ability1};
                if(!room.Submit(0,tick,input))throw new InvalidDataException("Hammer input refused");
                int end=tick+22;
                while(tick<end){
                    if(observed && f.AshkaAvoiding){
                        var travel=room.Leaps[2];
                        travel.Skill=fire.Fist;travel.Flying=true;travel.Release=tick;travel.Finish=tick;
                    }
                    room.Advance(tick++);
                }
            };
            if(f.Ability!=ulric.Hammer.Charged.Ability)swing(false);
            if(f.Ability==ulric.Hammer.Second.Ability)swing(false);
            int press=tick,release=-1;
            var hits=new List<int>();
            var stuns=new List<object>();
            room.HammerReleased+=(owner,skill,targets)=>{
                if(owner!=0 || skill.Ability!=f.Ability || release>=0)throw new InvalidDataException("Wrong hammer release");
                release=room.Match.LastTick;
                hits.AddRange(targets);
            };
            room.AshkaStatus+=(source,target,type,ability,seconds,point)=>{
                if(source==0 && type==ulric.Hammer.Charged.Stun)stuns.Add(new{target,seconds});
            };
            var energy=room.Vitals.EnergyForPeer(0);
            var sirius=room.Vitals.HealthForPeer(1);
            var ashka=room.Vitals.HealthForPeer(2);
            if(f.Favor)room.FavorUntil[0]=tick+22;
            swing(true);
            if(release<0)throw new InvalidDataException("Missing hammer release");
            Console.WriteLine(json.Serialize(new{hits,stuns,windup=release-press,energy=room.Vitals.EnergyForPeer(0)-energy,
                damage=new[]{sirius-room.Vitals.HealthForPeer(1),ashka-room.Vitals.HealthForPeer(2)}}));
        }
    }
}
