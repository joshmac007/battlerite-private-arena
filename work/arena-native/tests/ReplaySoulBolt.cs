using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplaySoulBolt
{
    public sealed class State { public float x,y; public double Health,Energy; }
    public sealed class Cast {
        public int release,end;
        public float[] origin,direction;
        public State ownerBefore,ownerAfter,targetBefore,targetAfter;
    }
    public sealed class Recording { public string map;public Cast[] cases; }
    public static void Run(string game,string recording,string output){
        var json=new JavaScriptSerializer();
        var evidence=json.Deserialize<Recording>(File.ReadAllText(recording));
        var r=TeamArenaWorld.SoulRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var mirror=TeamArenaWorld.MirrorRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var results=new List<object>();
        foreach(var cast in evidence.cases.Where(c=>c.release==2410 || c.release==2464)){
            bool ally=cast.release==2464;int target=ally?2:1;
            var dir=new Vector2(cast.direction[0],cast.direction[1]).Normalized;
            var source=new Vector2(cast.origin[0],cast.origin[1])-dir*(float)r.Offset;
            var starts=new[]{source,new Vector2(32,32),new Vector2(34,32),new Vector2(36,32)};
            starts[target]=new Vector2(cast.targetBefore.x,cast.targetBefore.y);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),evidence.map,
                new Vector2(),bakko,260,.6,0,new[]{ArenaChampion.Poloma,ArenaChampion.Zander,ArenaChampion.Bakko,ArenaChampion.Bakko},
                mirrorRules:mirror,soulRules:r);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            room.Vitals.Hit(0,tick,room.Vitals.HealthForPeer(0)-cast.ownerBefore.Health,true,target);
            room.Vitals.Hit(target,tick,room.Vitals.HealthForPeer(target)-cast.targetBefore.Health,true,0);
            room.Vitals.GainEnergy(0,(int)cast.ownerBefore.Energy);
            int release=-1,impact=-1;var marks=new List<int>();int? seen=null;
            room.BoltCreated+=s=>{release=room.Match.LastTick;if(s.Type!=r.Projectile || Math.Abs(s.Range-6.8)>.00001)throw new InvalidDataException("Soul Bolt launch");};
            room.BoltRemoved+=(s,seconds)=>{impact=room.Match.LastTick;seen=s.Target;};
            room.AshkaStatus+=(owner,peer,type,ability,duration,position)=>{
                if(type!=(ally?r.Link:r.Bind) || duration!=6 || ability!=r.Ability)throw new InvalidDataException("Soul Bolt status");
                marks.Add(peer);
            };
            Action<InputFlags> press=button=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=dir,Pressed=button}))
                    throw new InvalidDataException("Poloma input refused");
            };
            press(InputFlags.Ability1);room.Advance(tick++);
            press(InputFlags.Interrupt);room.Advance(tick++);
            if(room.Souls[0].Winding || room.Souls[0].Ready!=0 || release>=0)throw new InvalidDataException("Interrupted bolt released");
            int start=tick;press(InputFlags.Ability1);
            while(tick<start+30 && impact<0)room.Advance(tick++);
            if(release!=start+8 || impact<=release || seen!=target ||
               Math.Abs(cast.targetAfter.Health-room.Vitals.HealthForPeer(target))>.01 || Math.Abs(cast.ownerAfter.Health-room.Vitals.HealthForPeer(0))>.01 ||
               room.Vitals.EnergyForPeer(0)!=cast.ownerAfter.Energy || !marks.SequenceEqual(ally?new[]{0,2}:new[]{1}))
                throw new InvalidDataException("Original impact differs at "+cast.end+"; target="+seen+" HP="+room.Vitals.HealthForPeer(target)+" ownerHP="+room.Vitals.HealthForPeer(0));
            results.Add(new{retailRelease=cast.release,expectedFlightTicks=cast.end-cast.release,privateFlightTicks=impact-release,
                targetHealth=room.Vitals.HealthForPeer(target),ownerHealth=room.Vitals.HealthForPeer(0),energy=room.Vitals.EnergyForPeer(0),marks});
        }
        if(results.Count!=2)throw new InvalidDataException("Two original Soul Bolt contacts are required");
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,cases=results,
            scope="Stationary targets at their original pre-hit poses and health. Bakko stands in for allied Shifu. Checks primary health, energy and six-second mark applications. Secondary sharing is outside this comparison."}));
        Console.WriteLine("Poloma reproduced the original enemy and allied contact vitals, energy and mark targets.");
    }
}
