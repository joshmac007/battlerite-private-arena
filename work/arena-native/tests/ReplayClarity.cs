using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayClarity {
    public sealed class Pose {public float x,y,Health,unhittable; public float? moveX,moveY;}
    public sealed class Actor {public int[] entity;public int champion;public Pose before,after;}
    public sealed class Dispel {public int type,mode,level;public int[] target;}
    public sealed class Push {public int[] target;public float[] endpoint;}
    public sealed class Cast {
        public int onset,release,impact;public int[] clock,rites;public float[] origin,center;
        public Actor[] actors;public Push[] pushes;public Dispel[] dispels;
    }
    public sealed class Evidence {public string map,recording;public Cast[] cases;}
    static void Place(TeamArenaWorld room,int seat,Vector2 position){
        room.Movement.AdvanceFlight(seat,position,position,1);
    }
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer();
        var evidence=json.Deserialize<Evidence>(File.ReadAllText(original));
        var bakko=StockBakkoRules.Load(game);var ashka=StockAshkaRules.Load(game);
        var thorn=StockThornRules.Load(game);var potion=TeamArenaWorld.PotionRules.Load(game);
        var electric=TeamArenaWorld.ElectricRules.Load(game);
        var picks=new[]{ArenaChampion.Lucie,ArenaChampion.Ashka,ArenaChampion.Freya,ArenaChampion.Thorn};
        var spawn=new[]{new Vector2(-9,5),new Vector2(-5,0),new Vector2(9,5),new Vector2(9,-5)};
        var ids=Enumerable.Range(200,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var rows=new List<object>();int throws=0,landings=0,recipientSets=0,blaze=0;double maxEndpointError=0;
        foreach(var c in evidence.cases){
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,spawn,Path.Combine(game,@"Battlerite\Maps"),evidence.map,
                new Vector2(),bakko,bakko.MaxHealth,bakko.SpellRadius,0,picks,thorn,
                new[]{c.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Lucie,id)).ToArray(),
                      new[]{StockAshkaRules.MoltenCoreRite},new int[0],new int[0]},ashka,electricRules:electric,potionRules:potion);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            Action<int,InputFlags,Vector2> press=(seat,key,aim)=>room.Submit(seat,tick,new NativeTrainingInput{
                Actor=ids[seat],Ack=room.Match.LastTick,Pressed=key,Direction=aim.LengthSquared()>0?aim.Normalized:new Vector2(1,0),
                HasAimLength=true,AimLength=aim.Length()});
            var purge=c.dispels.SingleOrDefault(e=>e.type==ashka.BlazeBuff);
            if(purge!=null){
                press(1,InputFlags.Ability5,new Vector2(1,0));
                for(int i=0;i<40 && room.Ashka[1].SelectedPrimary(tick)!=ashka.Blaze;i++)room.Advance(tick++);
                if(room.Ashka[1].SelectedPrimary(tick)!=ashka.Blaze)throw new InvalidDataException("Missing Molten Core setup");
            }
            var origin=ReplayBlaze.Vec(c.origin);var center=ReplayBlaze.Vec(c.center);
            Place(room,0,origin);
            var expected=new List<int>();var actual=new Dictionary<int,Vector2>();
            for(int seat=1;seat<picks.Length;seat++){
                var a=c.actors.SingleOrDefault(x=>x.champion==(int)picks[seat]);
                var pos=a==null || a.before.Health<=0 || a.before.unhittable!=0?new Vector2(30,0):new Vector2(a.before.x,a.before.y);
                Place(room,seat,pos);
                if(a!=null && c.pushes.Any(p=>p.target.SequenceEqual(a.entity)))expected.Add(seat);
            }
            int now=c.onset-1,release=-1,impact=-1,dispel=-1;double damage=0,priorHp=0;
            double offset=tick/30.0-c.clock[0]/1000.0;
            room.PotionThrown+=f=>{if(f.Clarity){
                release=now;if((f.Endpoint-center).Length()>.015f)throw new InvalidDataException("Throw center at "+c.release);
            }};
            room.PotionLanded+=f=>{if(f.Clarity){impact=now;damage=priorHp-room.Vitals.HealthForPeer(1);}};
            room.AshkaStatus+=(src,dst,type,ability,seconds,pos)=>{if(ability==potion.Clarity.Ability && type==potion.Clarity.Push)actual.Add(dst,pos);};
            room.ClarityDispelled+=(f,type,target,owner)=>{if(type==ashka.BlazeBuff && target==1)dispel=now;};
            for(int i=0;i<c.clock.Length;i++,now++){
                if(now==c.onset)press(0,InputFlags.Ability4,center-origin);
                if(now==c.impact){
                    for(int seat=1;seat<picks.Length;seat++){
                        var actor=c.actors.SingleOrDefault(a=>a.champion==(int)picks[seat]);
                        if(actor==null || actor.before.Health<=0 || actor.before.unhittable!=0 || !actor.after.moveX.HasValue)continue;
                        room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Held=InputFlags.Move,
                            Movement=new Vector2(actor.after.moveX.Value,actor.after.moveY.Value)});
                    }
                }
                priorHp=room.Vitals.HealthForPeer(1);
                room.Advance(tick++,offset+c.clock[i]/1000.0);
            }
            if(release==c.release)throws++;
            if(impact==c.impact)landings++;
            if(expected.OrderBy(s=>s).SequenceEqual(actual.Keys.OrderBy(s=>s)))recipientSets++;
            var endpointErrors=new List<double>();
            foreach(int seat in expected.Where(actual.ContainsKey)){
                var actor=c.actors.Single(a=>a.champion==(int)picks[seat]);
                var push=c.pushes.Single(p=>p.target.SequenceEqual(actor.entity));
                endpointErrors.Add((actual[seat]-ReplayBlaze.Vec(push.endpoint)).Length());
            }
            if(endpointErrors.Count>0)maxEndpointError=Math.Max(maxEndpointError,endpointErrors.Max());
            if(purge!=null){
                var actor=c.actors.Single(a=>a.entity.SequenceEqual(purge.target));
                if(dispel!=c.impact || room.Ashka[1].SelectedPrimary(tick)==ashka.Blaze ||
                   Math.Abs(damage-(actor.before.Health-actor.after.Health))>.02)throw new InvalidDataException("Blaze dispel or Potency damage at "+c.impact);
                blaze++;
            }
            rows.Add(new{c.release,privateRelease=release,c.impact,privateImpact=impact,expected,privatePushes=actual.Keys,endpointErrors,blazeDispel=dispel,potencyDamage=damage});
        }
        File.WriteAllText(output,json.Serialize(new{evidence.recording,throws,landings,recipientSets,blaze,maxEndpointError,rows,
            scope="Uses retail world clocks, ground aim, pre-impact champion positions and targetability, and recorded movement input at impact. Compares champion push recipients and proposed endpoints. Two encounters recreate Molten Core with an Ashka input. Other dispels, non-champion targets, movement during displacement and private cooldown observations are outside this comparison."}));
        Console.WriteLine("Clarity: {0}/{3} exact releases, {1}/{3} exact impacts, {2}/{3} champion push sets; {4} Blaze removals; maximum push endpoint difference {5:F2}.",throws,landings,recipientSets,rows.Count,blaze,maxEndpointError);
        if(throws!=27 || landings!=27 || recipientSets!=27 || blaze!=2 || maxEndpointError>.35)throw new InvalidDataException("Clarity encounter mismatch");
    }
}
