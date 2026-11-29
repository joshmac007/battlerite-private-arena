using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayHusk {
    public sealed class Sample {public int tick;public double Health,Energy,Shield;public float x,y;}
    public sealed class Contact {public int champion;public double distance,healthBefore,healthAfter,shieldBefore,shieldAfter;}
    public sealed class Impact {public int tick;public Contact[] nearby;}
    public sealed class Cast {
        public int start,end;public int[] owner,target,equippedRites;
        public Sample ownerBefore,ownerAtRelease,targetBefore;public Sample[] targetChanges;
        public Dictionary<string,int[]> removal;public Impact[] impactEffects;
    }
    public sealed class Recording {public string recording,map;public Cast[] cases;}
    static void Check(bool ok,string field,int tick){if(!ok)throw new InvalidDataException("Barbed Husk "+field+" at "+tick);}
    static void CheckContacts(TeamArenaWorld room,GameObjectId[] ids,StockThornRules rules,TeamArenaWorld.ElectricRules electric,int tick){
        // A fresh second cast after recovery: select an enemy, then an ally, and challenge the shield
        // with periodic damage, an area, and two consecutive projectile contacts.
        while(tick<room.Thorn[0].HuskReady)room.Advance(tick++);
        room.Vitals.GainEnergy(0,25);
        int energy=room.Vitals.EnergyForPeer(0);
        Action<int> select=target=>room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,
            Pressed=InputFlags.Ability6,Hover=ids[target],Direction=new Vector2(1,0)});
        select(1);room.Advance(tick++);
        Check(room.HuskShield(1)==0 && room.Vitals.EnergyForPeer(0)==energy && room.Thorn[0].HuskReady==tick-1+15,"invalid target",tick);
        while(tick<room.Thorn[0].HuskReady)room.Advance(tick++);
        var center=room.Movement.OriginForPeer(0)+new Vector2(2,0);
        room.Movement.AdvanceFlight(2,center,center,1);
        select(2);room.Advance(tick++);
        Check(room.HuskShield(2)==50,"ally cast",tick);
        int pulses=0;room.HuskImpact+=(src,dst)=>{if(src==0 && dst==2)pulses++;};
        room.Vitals.PeriodicHit(2,tick,2,1);
        room.ApplyHit(1,2,3,true,electric.Clap.Cast.Object);
        Check(pulses==0 && room.HuskShield(2)==45,"periodic and area absorption",tick);
        room.ApplyHit(1,2,5,true,electric.Mace.Cast.Object);
        room.ApplyHit(1,2,5,true,electric.Mace.Cast.Object);
        Check(pulses==1 && room.HuskShield(2)==35,"projectile trigger interval",tick);
        while(room.HuskShield(2)>0)room.Advance(tick++);
        Check(room.HuskShield(0)==0 && room.Vitals.EnergyForPeer(0)==energy-rules.Husk.Cost,"ally cost and expiry",tick);
    }
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer();
        var recordings=json.Deserialize<Recording[]>(File.ReadAllText(original));
        var bakko=StockBakkoRules.Load(game);var thorn=StockThornRules.Load(game);
        var electric=TeamArenaWorld.ElectricRules.Load(game);var potions=TeamArenaWorld.PotionRules.Load(game);
        var ashka=StockAshkaRules.Load(game);
        var picks=new[]{ArenaChampion.Thorn,ArenaChampion.Freya,ArenaChampion.Ashka,ArenaChampion.Lucie};
        var ids=Enumerable.Range(200,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var rows=new List<object>();int volleys=0,contacts=0;
        foreach(var rec in recordings)foreach(var c in rec.cases){
            Check(c.owner.SequenceEqual(c.target),"self-cast fixture",c.start);
            var center=new Vector2(c.targetBefore.x,c.targetBefore.y);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{center,center+new Vector2(2,0),center+new Vector2(-4,1),center+new Vector2(-2,0)},
                Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),bakko,240,bakko.SpellRadius,0,picks,thorn,
                new[]{c.equippedRites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Thorn,id)).ToArray(),new int[0],new int[0],new int[0]},
                ashkaRules:ashka,electricRules:electric,potionRules:potions);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            int now=c.start,applied=-1,ended=-1,reason=0;
            var triggers=new List<int>();
            room.AshkaStatus+=(s,t,kind,a,sec,pos)=>{if(s==0 && t==0 && kind==thorn.Husk.Buff && a==thorn.Husk.Ability)applied=now;};
            room.HuskImpact+=(s,t)=>{if(s==0 && t==0)triggers.Add(now);};
            room.HuskEnded+=(t,r)=>{if(t==0){ended=now;reason=r;}};
            room.Vitals.GainEnergy(0,(int)c.ownerBefore.Energy);
            room.Vitals.Hit(0,tick,room.Vitals.HealthForPeer(0)-c.targetBefore.Health,true,-1);
            room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability6,Held=InputFlags.SelfCast});
            var hits=new List<object>();
            for(now=c.start;now<=c.end;now++){
                room.Advance(tick++);
                if(now==c.start)Check(applied==now && room.Vitals.EnergyForPeer(0)==c.ownerAtRelease.Energy,"application and cost",now);
                var impact=c.impactEffects.SingleOrDefault(e=>e.tick==now);
                var sample=c.targetChanges.SingleOrDefault(s=>s.tick==now);
                if(impact!=null){
                    var before=room.HuskShield(0);
                    foreach(var actor in impact.nearby){
                        int seat=Array.IndexOf(picks,(ArenaChampion)actor.champion);Check(seat>0,"nearby champion",now);
                        var pos=center+new Vector2((float)actor.distance*(seat==3?-1:1),0);
                        room.Movement.AdvanceFlight(seat,pos,pos,1);
                        if(seat==1){
                            room.Electric[seat].Shield=actor.shieldBefore;room.Electric[seat].ShieldEnd=tick+100;
                        }
                    }
                    var prior=picks.Select((p,i)=>room.Vitals.HealthForPeer(i)).ToArray();
                    // Other buffs can modify incoming damage. Supply the observed absorbed amount.
                    room.ApplyHit(1,0,before-sample.Shield,true,electric.Bash.First.Object);
                    foreach(var actor in impact.nearby){
                        int seat=Array.IndexOf(picks,(ArenaChampion)actor.champion);
                        double loss=prior[seat]-room.Vitals.HealthForPeer(seat);
                        Check(Math.Abs(loss-(actor.healthBefore-actor.healthAfter))<.101,"volley health for "+picks[seat],now);
                        if(actor.shieldBefore>0)Check(Math.Abs(room.Electric[seat].Shield-actor.shieldAfter)<.101,"volley against shield",now);
                        contacts++;
                    }
                    hits.Add(new{tick=now,shieldBefore=before,shieldAfter=room.HuskShield(0),nearby=impact.nearby.Length});
                }else if(sample!=null && now==c.end && c.removal.ContainsKey("-194620140")){
                    // The break had no retail volley. Its source is unknown.
                    room.Vitals.PeriodicHit(0,tick,room.HuskShield(0)+room.Vitals.HealthForPeer(0)-sample.Health,-1);
                }
                if(sample!=null)Check(Math.Abs(room.HuskShield(0)-sample.Shield)<.101 &&
                    Math.Abs(room.Vitals.HealthForPeer(0)-sample.Health)<.101,"protected health and shield",now);
            }
            Check(triggers.SequenceEqual(c.impactEffects.Select(e=>e.tick)) && ended==c.end &&
                c.removal.ContainsKey(reason.ToString()),"trigger or removal timing",c.end);
            volleys+=triggers.Count;
            rows.Add(new{rec.recording,rec.map,c.start,applied,ended,reason,hits});
            CheckContacts(room,ids,thorn,electric,tick);
        }
        Check(rows.Count==2 && volleys==5 && contacts==13,"original case coverage",0);
        File.WriteAllText(output,json.Serialize(new{rows,volleys,contacts,scope="Self casts through the native input path. Incoming amounts and nearby center distances are supplied from retail. Retaliation, health, energy, shield and removal reasons are produced by private combat."}));
        Console.WriteLine("Barbed Husk: {0} retail casts, {1} volleys, {2} nearby actor observations.",rows.Count,volleys,contacts);
    }
}
