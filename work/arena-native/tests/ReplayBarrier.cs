using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayBarrier {
    public sealed class Pose {public float x,y;}
    public sealed class Vitals {public int tick;public double? shield;}
    public sealed class Contact {public int tick,projectile;public Vitals before,after;}
    public sealed class Cast {
        public int release,end;public int[] owner,target,millis;
        public Contact[] projectileContacts;public Pose before,targetAtCast;public Vitals[] shieldAndHealth;
        public Dictionary<string,object> removal;
    }
    public sealed class Recording {public string recording,map;public Cast[] applications;}
    public sealed class Evidence {public Recording[] recordings;}
    static void Check(bool pass,string message){if(!pass)throw new InvalidDataException(message);}
    static void Press(TeamArenaWorld room,GameObjectId[] ids,int tick,int target,bool self){
        var press=InputFlags.Ability3;
        if(self)press|=InputFlags.SelfCast;
        room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,
            Pressed=press,Hover=target<0?new GameObjectId():ids[target]});
    }
    internal static void Run(string game,string original,string originalClaps,string output){
        var codec=new JavaScriptSerializer{MaxJsonLength=16000000};
        var data=codec.Deserialize<Evidence>(File.ReadAllText(original));
        var claps=codec.Deserialize<ReplayThunderclap.Evidence>(File.ReadAllText(originalClaps));
        var electric=TeamArenaWorld.ElectricRules.Load(game);var ashka=StockAshkaRules.Load(game);
        var bakko=StockBakkoRules.Load(game);var lucie=TeamArenaWorld.PotionRules.Load(game);
        var ids=Enumerable.Range(0,4).Select(i=>new GameObjectId((uint)(200+2*i),1)).ToArray();
        var spawn=new[]{new Vector2(0,1),new Vector2(20,-3),new Vector2(1,1),new Vector2(-20,-3)};
        var picks=new[]{ArenaChampion.Lucie,ArenaChampion.Bakko,ArenaChampion.Freya,ArenaChampion.Ashka};
        Func<string,int[],TeamArenaWorld> create=(map,rites)=>new TeamArenaWorld(new[]{1,2,1,2},ids,spawn,
            Path.Combine(game,@"Battlerite\Maps"),map,new Vector2(),bakko,240,.55,0,picks,
            equippedRites:new[]{rites,new int[0],new[]{TeamArenaWorld.LightningRod},new int[0]},ashkaRules:ashka,electricRules:electric,potionRules:lucie);
        var rows=new List<object>();int targets=0,knownIncreases=0,amounts=0,natural=0,ends=0,contactsMatched=0;
        foreach(var rec in data.recordings)foreach(var cast in rec.applications){
            var room=create(rec.map,new[]{TeamArenaWorld.Alacrity});
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            bool self=cast.owner.SequenceEqual(cast.target);
            int target=self?0:2,observed=-1,reason=0,removed=-1,now=cast.release;
            var origin=new Vector2(cast.before.x,cast.before.y);
            var at=new Vector2(cast.targetAtCast.x,cast.targetAtCast.y);
            room.Movement.AdvanceFlight(0,origin,origin,1);
            if(!self)room.Movement.AdvanceFlight(target,at,at,1);
            room.AshkaStatus+=(src,peer,type,ability,seconds,pos)=>{if(type==lucie.Barrier.Buff)observed=peer;};
            room.BarrierEnded+=(peer,why)=>{reason=why;removed=now;};
            Press(room,ids,tick,target,self);
            double offset=tick/30.0-cast.millis[0]/1000.0;
            room.Advance(tick++,offset+cast.millis[0]/1000.0);
            double shield=room.BarrierShield(target);
            if(observed==target)targets++;
            var first=cast.shieldAndHealth[0];var next=cast.shieldAndHealth[1];
            if(next.shield.HasValue && first.shield.HasValue){
                knownIncreases++;if(Math.Abs(next.shield.Value-first.shield.Value-shield)<.051)amounts++;
            }
            var contacts=new List<object>();
            var overlap=claps.recordings.Where(r=>r.recording==rec.recording).SelectMany(r=>r.casts)
                .SingleOrDefault(c=>c.onset>=cast.release && cast.projectileContacts.Any(p=>p.tick==c.impact) &&
                    c.effects.Any(e=>e.type==electric.Shield && e.target.SequenceEqual(cast.target)));
            for(int i=1;i<cast.millis.Length;i++){
                now=cast.release+i;
                if(overlap!=null && now==overlap.onset){
                    var pos=new Vector2(overlap.origin[0],overlap.origin[1]);room.Movement.AdvanceFlight(2,pos,pos,1);
                    for(int n=0;n<overlap.enemies.Length;n++){
                        int seat=2*n+1;var enemy=overlap.enemies[n].pose.XY;room.Movement.AdvanceFlight(seat,enemy,enemy,1);
                    }
                    room.Submit(2,tick,new NativeTrainingInput{Actor=ids[2],Ack=room.Match.LastTick,Pressed=InputFlags.Ability5,
                        Direction=new Vector2(overlap.aim[0],overlap.aim[1])});
                }
                double before=room.BarrierShield(target)+(room.Electric[target]==null?0:room.Electric[target].Shield);
                room.Advance(tick++,offset+cast.millis[i]/1000.0);
                foreach(var hit in cast.projectileContacts.Where(h=>h.tick==now)){
                    Check(hit.projectile==ashka.Storm.Projectile,"Unmodeled contact");
                    double hp=room.Vitals.HealthForPeer(target);
                    room.Vitals.Hit(target,tick-1,ashka.Storm.Damage,true,3);
                    double delta=room.BarrierShield(target)+(room.Electric[target]==null?0:room.Electric[target].Shield)-before;
                    double? observedDelta=hit.after.shield-hit.before.shield;
                    if(observedDelta.HasValue && Math.Abs(delta-observedDelta.Value)<.051 && room.Vitals.HealthForPeer(target)==hp)contactsMatched++;
                    contacts.Add(new{hit.tick,originalShieldChange=observedDelta,privateShieldChange=delta,
                        privateHealthLost=hp-room.Vitals.HealthForPeer(target),lightningRod=overlap!=null && overlap.impact==now});
                }
            }
            bool expired=cast.removal.ContainsKey("-1194366619");
            if(expired){natural++;if(reason==-1194366619 && removed==cast.end)ends++;}
            rows.Add(new{rec.recording,cast.release,self,shield,originalIncrease=next.shield-first.shield,
                shieldObservedTick=next.tick,recipientMatched=target==observed,originalEnd=cast.end,
                naturalExpiry=expired,privateEnd=removed,contacts});
        }
        var trial=create(data.recordings[0].map,new[]{TeamArenaWorld.Alacrity,TeamArenaWorld.SiegeBarrier,TeamArenaWorld.BlastShield});
        int t=0;while(trial.Match.Phase!=ArenaMatchPhase.Fighting)trial.Advance(t++);
        var center=new Vector2(0,1);var foe=new Vector2(1.1f,1);
        trial.Movement.AdvanceFlight(0,center,center,1);trial.Movement.AdvanceFlight(1,foe,foe,1);
        int breakReason=0;trial.BarrierEnded+=(peer,why)=>breakReason=why;
        Press(trial,ids,t,1,false);trial.Advance(t++);
        Check(trial.BarrierShield(1)==0 && trial.Potions[0].BarrierReady==t-1+15,"Enemy target miss cooldown");
        while(t<trial.Potions[0].BarrierReady)trial.Advance(t++);
        double startHp=trial.Vitals.HealthForPeer(0),enemyHp=trial.Vitals.HealthForPeer(1);
        Press(trial,ids,t,1,true);trial.Advance(t++);
        Check(trial.BarrierShield(0)==58 && Math.Abs(trial.BarrierSpeed(0)-1.33)<.001,"Siege or Alacrity");
        Check(enemyHp-trial.Vitals.HealthForPeer(1)==10,"Blast Shield contact");
        trial.Vitals.PeriodicHit(0,t,4.5,1);
        Check(trial.BarrierShield(0)==53.5 && trial.Vitals.HealthForPeer(0)==startHp,"Periodic absorption");
        trial.Vitals.Hit(0,t,57.5,true,1);
        Check(trial.BarrierShield(0)==0 && trial.BarrierSpeed(0)==1 && startHp-trial.Vitals.HealthForPeer(0)==4 && breakReason==-194620140,"Barrier break and overflow");
        File.WriteAllText(output,codec.Serialize(new{applications=rows.Count,targets,amounts,knownIncreases,contactsMatched,naturalExpiries=natural,matchedExpiryTicks=ends,
            controlled=new{siegeCapacity=58,alacritySpeed=1.33,blastDamage=10,absorbedPeriodic=4.5,overflow=4,breakReason},rows,
            scope="Private input at observed shield application, using recorded positions and the observed recipient as the cursor target. Shield increase compared to first visible actor update. Natural expiration uses original clocks. Confirmed projectile contacts replay installed hit damage without simulating enemy aim. When Freya landed Thunderclap on the contact tick, her seat casts E on the original clock. Other damage and pre-existing shields are omitted. Shield depletion and rite effects use a separate controlled encounter."}));
        Console.WriteLine("Barrier: {0} recipients, {1} shield increases, {2}/{3} natural expiry ticks.",targets,amounts,ends,natural);
        Check(rows.Count==26 && targets==26 && knownIncreases==24 && amounts==knownIncreases && contactsMatched==4 && natural==25 && ends==natural,"Retail Barrier comparison");
    }
}
