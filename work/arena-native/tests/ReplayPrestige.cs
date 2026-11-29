using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayPrestige
{
    public sealed class Cast {
        public int release {get;set;}
        public float[] throwOrigin {get;set;}
        public float[] destination {get;set;}
        public float[] heading {get;set;}
    }
    public sealed class Recording {
        public string map {get;set;}
        public Cast[] cases {get;set;}
    }
    static Vector2 Vec(float[] point){return new Vector2(point[0],point[1]);}
    public static void Run(string game,string recording,string output){
        var json=new JavaScriptSerializer();
        var evidence=json.Deserialize<Recording>(File.ReadAllText(recording));
        var rules=TeamArenaWorld.MirrorRules.Load(game);var r=rules.Prestige;
        var bakko=StockBakkoRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var results=new List<object>();
        foreach(var cast in evidence.cases){
            var origin=Vec(cast.throwOrigin);var endpoint=Vec(cast.destination);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,new Vector2(20,20),new Vector2(24,20),new Vector2(26,20)},
                Path.Combine(game,@"Battlerite\Maps"),evidence.map,new Vector2(),bakko,260,.6,0,
                new[]{ArenaChampion.Zander,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},mirrorRules:rules);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            var p=room.Mirrors[0].Prestige;
            int release=-1,spawn=-1,expiry=-1,label=-1,labelEnd=-1;
            var cards=new List<int>();var grand=new List<int>();
            room.BoltCreated+=s=>cards.Add(s.Type);
            room.GrandCreated+=s=>grand.Add(s.Type);
            room.MirrorCreated+=(seat,type)=>{
                if(type==r.Throw)release=room.Match.LastTick;
                if(type==r.Image)spawn=room.Match.LastTick;
                if(type==r.Text)label=room.Match.LastTick;
            };
            room.MirrorRemoved+=(seat,type)=>{
                if(type==r.Image)expiry=room.Match.LastTick;
                if(type==r.Text)labelEnd=room.Match.LastTick;
            };
            Action<InputFlags,Vector2,float> press=(button,aim,distance)=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=aim,
                    HasAimLength=true,AimLength=distance,Pressed=button}))throw new InvalidDataException("Input refused");
            };
            // Cursor distance is inferred from the transmitted throw. Heading is independently recorded on the summon.
            var dir=Vec(cast.heading).Normalized;float range=(endpoint-origin).Length();
            press(InputFlags.Ability7,dir,range);room.Advance(tick++);
            if(p.Winding || release>=0)throw new InvalidDataException("Unfunded ultimate");
            room.Vitals.GainEnergy(0,100);
            press(InputFlags.Ability7,dir,range);room.Advance(tick++);
            press(InputFlags.Interrupt,dir,range);room.Advance(tick++);
            if(p.Winding || p.Ready!=0 || room.Vitals.EnergyForPeer(0)!=100)throw new InvalidDataException("Interrupted ultimate spent resources");
            int start=tick;press(InputFlags.Ability7,dir,range);
            bool testSelfHeal=cast.release==10400;
            bool testLateCast=cast.release==9482;
            double healthBeforeReturn=0,healthAfterReturn=0;
            while(tick<=start+245){
                if(spawn>=0 && tick==spawn+15)press(InputFlags.Ability1,new Vector2(1,0),5);
                if(spawn>=0 && tick==spawn+48)press(InputFlags.Ability2,new Vector2(1,0),5);
                if(spawn>=0 && testSelfHeal && tick==spawn+110){
                    room.Vitals.Hit(0,tick,30,true,1);healthBeforeReturn=room.Vitals.HealthForPeer(0);
                    press(InputFlags.Ability1,new Vector2(1,0),0);
                }
                if(spawn>=0 && testSelfHeal && tick==spawn+145)healthAfterReturn=room.Vitals.HealthForPeer(0);
                if(spawn>=0 && testLateCast && tick==spawn+176)press(InputFlags.Ability1,new Vector2(1,0),5);
                room.Advance(tick++);
            }
            double error=(endpoint-p.Position).Length();
            int energy=room.Vitals.EnergyForPeer(0);
            if(testSelfHeal && (healthAfterReturn-healthBeforeReturn!=14 || energy!=6))
                throw new InvalidDataException("Prestige cards did not heal their injured owner");
            if(release!=start+11 || spawn!=release+1 || label!=spawn || labelEnd!=spawn+180 ||
               (testLateCast?expiry<=labelEnd:expiry!=labelEnd) || error>.04 ||
               !testSelfHeal && energy!=0 || p.Ready!=release+30 || cards.Count!=(testLateCast || testSelfHeal?8:4) ||
               !cards.Contains(r.Left) || !cards.Contains(r.Right) || !grand.SequenceEqual(new[]{rules.Grand.Projectile,rules.Grand.ImageProjectile}))
                throw new InvalidDataException("Prestige cast, energy, copies or expiry failed at retail cast "+cast.release);
            results.Add(new{retailRelease=cast.release,windupSteps=release-start+1,spawnDelay=spawn-release,health=r.Health,
                lifetimeSteps=expiry-spawn,textLifetimeSteps=labelEnd-spawn,lateCast=testLateCast,
                selfHeal=healthAfterReturn-healthBeforeReturn,energyAfter=energy,
                position=new[]{p.Position.X,p.Position.Y},positionError=error,cards,grand});
        }
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,map=evidence.map,cases=results,
            scope="Private 30 Hz cast with an inferred cursor distance and recorded summon heading. Includes follow-up casts, a late cast crossing expiry, and two copied cards aimed back at an injured owner."}));
        Console.WriteLine(results.Count+" original Prestige placements tested with interruption, payment, copies, self-healing and expiry during a cast.");
    }
}
