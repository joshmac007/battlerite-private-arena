using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplaySunrise
{
    public sealed class Fixture{
        public string Map {get;set;}
        public float[] Origin {get;set;}
        public float[] FirstDestination {get;set;}
        public float[] Destination {get;set;}
        public int[] Millis {get;set;}
        public float[][][] Bodies {get;set;}
        public float[] MirrorOrigin {get;set;}
        public float[] MirrorAim {get;set;}
        public int[] BodyTypes {get;set;}
    }
    static Vector2 Vec(float[] coords){return new Vector2(coords[0],coords[1]);}
    public static void Projectiles(string game){
        var bakko=StockBakkoRules.Load(game);var ashka=StockAshkaRules.Load(game);
        var thorn=StockThornRules.Load(game);var sunrise=TeamArenaWorld.SunriseRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var attacker in new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Thorn}){
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-3,0),new Vector2(1,0),new Vector2(10,5),new Vector2(12,5)},
                Path.Combine(game,@"Battlerite\Maps"),"0f4882342aed82c4aa7da471c1990591",new Vector2(),bakko,260,.6,0,
                new[]{attacker,ArenaChampion.Sirius,ArenaChampion.Bakko,ArenaChampion.Bakko},thorn,null,ashka,null,sunrise);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            Action<int,InputFlags> press=(seat,button)=>{
                var input=new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Direction=new Vector2(1,0),
                    HasAimLength=true,AimLength=2,Pressed=button};
                if(!room.Submit(seat,tick,input))throw new InvalidDataException("Projectile test input refused");
            };
            var c=room.Sunrise[1];
            press(1,InputFlags.Ability4);room.Advance(tick++);
            press(1,InputFlags.Interrupt);room.Advance(tick++);
            if(c.Winding || c.Active || c.Ready!=0)throw new InvalidDataException("Interrupted Q spent cooldown");
            press(1,InputFlags.Ability4);room.Advance(tick++);
            while(!c.Active && tick<c.Start+10)room.Advance(tick++);
            if(!c.Active)throw new InvalidDataException("Missing counter window");
            int begin=c.Release;
            while(tick<=begin+36){
                room.Advance(tick++);
                if(c.Active!=(tick-1<begin+36))throw new InvalidDataException("Wrong natural counter duration");
            }
            int cd=c.Ready;press(1,InputFlags.Ability4);room.Advance(tick++);
            if(c.Ready!=cd || c.Winding || c.Trigger!=0)throw new InvalidDataException("Whiff did not retain cooldown");
            while(tick<c.Ready)room.Advance(tick++);
            int start=tick;press(1,InputFlags.Ability4);
            press(0,attacker==ArenaChampion.Ashka?InputFlags.Ability1:InputFlags.Ability2);
            int firstDamage=-1;
            while(tick<start+75){
                room.Advance(tick++);
                if(room.Vitals.HealthForPeer(1)==sunrise.Health)continue;
                if(firstDamage<0)firstDamage=tick-1;
                // Thorn fires twice. Sirius lands in the path of the second shot.
                if(attacker!=ArenaChampion.Thorn || !c.Departed || room.Leaps[1].Flying)
                    throw new InvalidDataException(attacker+" projectile damaged Sirius at tick "+(tick-1)+
                        " (cast "+start+", counter "+c.Trigger+", landing "+c.Land+")");
            }
            if(c.Trigger<=start || room.Vitals.EnergyForPeer(1)!=sunrise.Energy)throw new InvalidDataException(attacker+" did not trigger Sunrise");
            if(attacker==ArenaChampion.Thorn && firstDamage!=c.Land)
                throw new InvalidDataException("Expected the second Thorn shot on landing "+c.Land+", first damage "+firstDamage);
            Console.WriteLine("PASS "+attacker+" projectile absorbed, Q cancel, whiff duration, cooldown and energy");
        }
    }
    public static void Run(string game,string file){
        var json=new JavaScriptSerializer();var rules=StockBakkoRules.Load(game);
        var sunrise=TeamArenaWorld.SunriseRules.Load(game);var ulric=TeamArenaWorld.UlricRules.Load(game);
        var ashka=StockAshkaRules.Load(game);
        var mirror=TeamArenaWorld.MirrorRules.Load(game);
        var definitions=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
        var seats=new[]{ArenaChampion.Sirius,ArenaChampion.Ulric,ArenaChampion.Ashka,ArenaChampion.Bakko};
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var f in json.Deserialize<Fixture[]>(File.ReadAllText(file))){
            int zander=Array.IndexOf(f.BodyTypes,(int)ArenaChampion.Zander)+1;
            seats[2]=zander==2?ArenaChampion.Zander:ArenaChampion.Ashka;
            for(int j=0;j<f.BodyTypes.Length;j++)
                sunrise.PhysicsRadius[seats[j+1]]=float.Parse(StockBakkoRules.Find(definitions,f.BodyTypes[j],"States","PhysicsCollisionRadius"),CultureInfo.InvariantCulture);
            double isolatedAllyHeal=0;
            foreach(bool originalBodies in new[]{false,true}){
                var origin=Vec(f.Origin);var destination=Vec(f.Destination);
                var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,origin+new Vector2(.3f,0),destination,origin+new Vector2(4,4)},
                    Path.Combine(game,@"Battlerite\Maps"),f.Map,new Vector2(),rules,260,.6,0,
                    seats,null,null,ashka,ulric,sunrise,mirror);
                int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
                if(originalBodies && f.MirrorOrigin!=null){
                    var start=Vec(f.MirrorOrigin);var aim=Vec(f.MirrorAim)-start;
                    room.Movement.AdvanceFlight(zander,start,start,1);
                    if(!room.Submit(zander,tick,new NativeTrainingInput{Actor=ids[zander],Ack=room.Match.LastTick,
                        Direction=aim.Normalized,HasAimLength=true,AimLength=aim.Length(),Pressed=InputFlags.Ability3}))
                        throw new InvalidDataException("Zander Space input refused");
                    int timeout=tick+40;
                    while(!room.Mirrors[zander].HasImage && tick<timeout)room.Advance(tick++);
                    if(!room.Mirrors[zander].HasImage)throw new InvalidDataException("Missing Mirror Image");
                }
                int press=tick,trigger=-1,land=-1,heal=-1;
                room.Vitals.Hit(0,tick,30,true,1);room.Vitals.Hit(2,tick,30,true,1);
                double health=room.Vitals.HealthForPeer(0),allyHealth=room.Vitals.HealthForPeer(2);
                room.LeapStatus+=(source,target,type,ability,duration,seconds,end,dir)=>{if(type==sunrise.Flight)trigger=room.Match.LastTick;};
                var poses=new List<float[]>();
                while(tick<press+58 && (trigger<0 || tick-trigger<39)){
                    int age=trigger<0?0:tick-trigger;
                    if(originalBodies && trigger>=0){
                        for(int j=0;j<f.Bodies.Length;j++){
                            var position=f.Bodies[j][age];
                            var center=position==null?origin+new Vector2(50+j*4,50):Vec(position);
                            room.Movement.AdvanceFlight(j+1,center,center,1);
                        }
                    }
                    var aim=(age>=1?destination:Vec(f.FirstDestination))-room.Movement.OriginForPeer(0);
                    var q=new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=aim.Length()>.00001f?aim.Normalized:new Vector2(1,0),
                        AimLength=aim.Length(),HasAimLength=true,Pressed=tick==press?InputFlags.Ability4:0};
                    if(!room.Submit(0,tick,q))throw new InvalidDataException("Sunrise input refused");
                    if(tick==press+4){
                        var m1=new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Direction=new Vector2(-1,0),Pressed=InputFlags.Ability1};
                        if(!room.Submit(1,tick,m1))throw new InvalidDataException("Melee input refused");
                    }
                    room.Advance(tick,trigger<0?tick/30.0:trigger/30.0+f.Millis[age]/1000.0);
                    if(trigger>=0){
                        var p=room.Movement.OriginForPeer(0);poses.Add(new[]{p.X,p.Y});
                        if(land<0 && !room.Leaps[0].Flying)land=tick-trigger;
                        if(heal<0 && room.Vitals.HealthForPeer(0)>health)heal=tick-trigger;
                    }
                    tick++;
                }
                if(trigger<0)throw new InvalidDataException("Counter did not trigger");
                if(!originalBodies)isolatedAllyHeal=room.Vitals.HealthForPeer(2)-allyHealth;
                else Console.WriteLine(json.Serialize(new{poses,land,heal,selfHealing=room.Vitals.HealthForPeer(0)-health,
                    allyHealing=isolatedAllyHeal,energy=room.Vitals.EnergyForPeer(0)}));
            }
        }
    }
}
