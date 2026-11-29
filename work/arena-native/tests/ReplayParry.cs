using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayParry {
    public sealed class State { public double Health,MaxRecoveryHealth; public float x,y,aimX,aimY,cursorX,cursorY; }
    public sealed class Enemy { public int kind; public int[] id; public State before,after; }
    public sealed class Incoming { public int type; public int[] owner; }
    public sealed class Stun { public int[] target; public double duration; }
    public sealed class Counter { public int tick; public Enemy[] enemies; public State casterAtImpact; public int[][] targets; public Stun[] stuns; public Incoming[] incoming; }
    public sealed class Phase { public int start,end; public State beforeExit,afterExit; }
    public sealed class Cast { public int release,end,elapsedMs; public int[] rites,otherSideCaster; public bool endWeakened; public State beforeEnd,afterEnd; public Enemy[] alliesAtEnd; public Counter[] counters; public Phase otherSide; }
    public sealed class Recording { public string recording,map; public Cast[] cases; }
    public sealed class Evidence { public Recording[] recordings; }

    static object CompareCounters(Recording[] records,string game,StockBakkoRules bakko,TeamArenaWorld.SwordRules sword,
                                  TeamArenaWorld.SunriseRules sirius,GameObjectId[] ids){
        var mirror=TeamArenaWorld.MirrorRules.Load(game);
        var rows=new List<object>();
        int targetMatches=0,stunMatches=0,observedIncoming=0;
        foreach(var recording in records)foreach(var cast in recording.cases)foreach(var counter in cast.counters){
            var enemies=new[]{counter.enemies.Single(e=>e.kind==(int)ArenaChampion.Sirius),counter.enemies.Single(e=>e.kind==(int)ArenaChampion.Zander)};
            var pose=counter.casterAtImpact;
            var positions=new[]{new Vector2(pose.x,pose.y),new Vector2(-25,-8),
                new Vector2(enemies[0].after.x,enemies[0].after.y),new Vector2(enemies[1].after.x,enemies[1].after.y)};
            var room=new TeamArenaWorld(new[]{1,1,2,2},ids,positions,Path.Combine(game,@"Battlerite\Maps"),recording.map,new Vector2(),
                bakko,240,.55,0,new[]{ArenaChampion.Raigon,ArenaChampion.Bakko,ArenaChampion.Sirius,ArenaChampion.Zander},
                swordRules:sword,sunriseRules:sirius,mirrorRules:mirror,
                equippedRites:new[]{cast.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Raigon,id)).ToArray(),null,null,null});
            int tick=0;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting && tick<3000)room.Advance(tick++);
            for(int seat=0;seat<positions.Length;seat++)room.Movement.AdvanceFlight(seat,positions[seat],positions[seat],1);
            Action<int,InputFlags,Vector2,Vector2> press=(seat,key,aim,cursor)=>{
                if(!room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Direction=aim,CursorDirection=cursor,Pressed=key}))
                    throw new InvalidDataException("Counter input refused at "+counter.tick);
            };
            press(0,InputFlags.Ability4,new Vector2(pose.aimX,pose.aimY).Normalized,new Vector2(pose.cursorX,pose.cursorY).Normalized);
            for(int i=0;i<10 && !room.Swords[0].Parry.Active;i++)room.Advance(tick++);
            var strike=counter.incoming.SingleOrDefault();
            if(strike!=null && !strike.owner.SequenceEqual(enemies[0].id))throw new InvalidDataException("Unknown incoming champion");
            if(strike!=null)observedIncoming++;
            int incomingType=strike==null?sirius.Crescent.First.Object:strike.type;
            room.Sunrise[2].Charged=incomingType==sirius.Crescent.Charged.Object;
            room.Sunrise[2].RechargeAt=tick/30.0+8;
            room.Swords[2].SecondNext=incomingType==sirius.Crescent.Second.Object;
            room.Swords[2].ResetAt=tick/30.0+2;
            int[] hits=null;
            var stuns=new Dictionary<int,double>();
            int? released=null;
            room.SwordReleased+=(source,skill,target,orb,image)=>{if(source==2 && target==0)released=skill.Object;};
            room.ParryCounter+=(source,targets)=>{if(source==0)hits=targets.Select(i=>enemies[i-2].id[0]).ToArray();};
            room.AshkaStatus+=(source,target,type,ability,duration,pos)=>{
                if(source==0 && type==sword.Parry.Stun)stuns.Add(enemies[target-2].id[0],duration);
            };
            var attackAim=(positions[0]-positions[2]).Normalized;
            press(2,InputFlags.Ability1,attackAim,attackAim);
            for(int i=0;i<24 && hits==null;i++)room.Advance(tick++);
            if(hits==null || released!=incomingType)throw new InvalidDataException("Missing melee trigger at "+counter.tick);
            int[] expected=counter.targets.Select(target=>target[0]).OrderBy(id=>id).ToArray();
            if(hits.OrderBy(id=>id).SequenceEqual(expected))targetMatches++;
            if(stuns.Count==counter.stuns.Length && counter.stuns.All(s=>stuns.ContainsKey(s.target[0]) && Math.Abs(stuns[s.target[0]]-s.duration)<.001))stunMatches++;
            rows.Add(new{recording.recording,counter.tick,incomingType,observedSource=strike!=null,expected,privateTargets=hits,
                privateStuns=stuns.Select(kv=>new{actor=kv.Key,seconds=kv.Value}).ToArray()});
        }
        Console.WriteLine("Parry counterattacks: {0}/{1} target lists, {2} stun results, {3} recorded incoming melee variants.",targetMatches,rows.Count,stunMatches,observedIncoming);
        if(rows.Count==0 || targetMatches!=rows.Count || stunMatches!=rows.Count)throw new InvalidDataException("Counter target or stun mismatch: "+new JavaScriptSerializer().Serialize(rows));
        return new{cases=rows.Count,targetMatches,stunMatches,observedIncoming,rows,
            scope="Recreate actor positions, facing and cursor on the retail impact tick. Trigger the guard with a Sirius primary directed at Raigon. Select the recorded primary variant when available. One source was unidentified and uses an ordinary primary as a control."};
    }

    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer();
        var records=json.Deserialize<Evidence>(File.ReadAllText(original)).recordings;
        var bakko=StockBakkoRules.Load(game);
        var sword=TeamArenaWorld.SwordRules.Load(game);
        var sirius=TeamArenaWorld.SunriseRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var poloma=TeamArenaWorld.SoulRules.Load(game);
        var seats=new[]{ArenaChampion.Raigon,ArenaChampion.Poloma,ArenaChampion.Sirius,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var healIds=ids.Concat(new[]{new GameObjectId(216,1),new GameObjectId(218,1)}).ToArray();
        var positions=new[]{new Vector2(2,0),new Vector2(10,5),new Vector2(),new Vector2(12,0),new Vector2(2,2),new Vector2(15,-5)};
        var rows=new List<object>();
        int healthMatches=0,allyChecks=0,timingMatches=0,interrupts=0,realmInterrupts=0,retailAllyMatches=0,retailAllyHeals=0;
        foreach(var rec in records)foreach(var c in rec.cases){
            var room=new TeamArenaWorld(new[]{1,1,2,2,1,2},healIds,positions,Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),
                bakko,240,.55,0,seats,swordRules:sword,sunriseRules:sirius,soulRules:poloma,
                equippedRites:new[]{c.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Raigon,id)).ToArray(),null,null,null,null,null});
            int tick=0;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting && tick<3000)room.Advance(tick++);
            for(int i=0;i<positions.Length;i++)room.Movement.AdvanceFlight(i,positions[i],positions[i],1);
            Action<int,InputFlags> press=(seat,key)=>{
                if(!room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Direction=new Vector2(1,0),Pressed=key}))
                    throw new InvalidDataException("Parry fixture input refused");
            };
            bool weakened=false;
            room.AshkaStatus+=(owner,target,type,ability,duration,pos)=>{if(target==0 && type==sirius.Crescent.Weaken)weakened=true;};
            if(c.endWeakened)press(2,InputFlags.Ability1);
            for(int i=0;i<18;i++)room.Advance(tick++);
            if(weakened!=c.endWeakened)throw new InvalidDataException("Weaken setup at "+c.release);
            int start=-1,end=-1;
            room.ParryPhase+=(seat,on)=>{if(on)start=tick;else end=tick;};
            press(0,InputFlags.Ability4);
            for(int i=0;i<12 && start<0;i++){room.Advance(tick);tick++;}
            if(start<0)throw new InvalidDataException("Missing Parry release");
            // Isolate the heal by setting the vitals observed immediately before removal.
            room.Vitals.Heal(0,room.Vitals.MaxHealthForPeer(0));
            room.Vitals.PeriodicHit(0,tick,room.Vitals.RecoveryForPeer(0)-c.beforeEnd.MaxRecoveryHealth,-1,true);
            room.Vitals.PeriodicHit(0,tick,room.Vitals.HealthForPeer(0)-c.beforeEnd.Health,-1);
            if(Math.Abs(room.Vitals.HealthForPeer(0)-c.beforeEnd.Health)>.06)throw new InvalidDataException("Health setup at "+c.release);
            var observedAlly=c.alliesAtEnd.Single();
            if(observedAlly.kind!=(int)ArenaChampion.Poloma)throw new InvalidDataException("Unexpected ally in ending fixture");
            var ownerPosition=new Vector2(c.afterEnd.x,c.afterEnd.y);
            var allyPosition=new Vector2(observedAlly.after.x,observedAlly.after.y);
            room.Movement.AdvanceFlight(0,ownerPosition,ownerPosition,1);
            room.Movement.AdvanceFlight(1,allyPosition,allyPosition,1);
            var controlPosition=ownerPosition+new Vector2(0,2);
            room.Movement.AdvanceFlight(4,controlPosition,controlPosition,1);
            room.Vitals.PeriodicHit(1,tick,room.Vitals.RecoveryForPeer(1)-observedAlly.before.MaxRecoveryHealth,-1,true);
            room.Vitals.PeriodicHit(1,tick,room.Vitals.HealthForPeer(1)-observedAlly.before.Health,-1);
            room.Vitals.PeriodicHit(4,tick,20,-1);
            double allyHp=room.Vitals.HealthForPeer(4);
            int span=c.end-c.release;
            bool early=c.elapsedMs<sword.Parry.Duration*1000;
            bool phased=c.otherSideCaster!=null;
            int entryTick=-1,buffTick=-1;
            if(phased)room.AshkaStatus+=(source,target,type,ability,duration,pos)=>{
                if(source!=1 || target!=0 || ability!=poloma.Realm.Ability)return;
                if(type==TeamArenaWorld.OtherSideEntry)entryTick=tick;
                if(type==poloma.Realm.Buff)buffTick=tick;
            };
            if(phased && !c.otherSideCaster.SequenceEqual(observedAlly.id))throw new InvalidDataException("Other Side owner mismatch");
            if(phased)realmInterrupts++;
            else if(early)interrupts++;
            double stepSeconds=c.elapsedMs/(span*1000.0);
            int realmSteps=(int)Math.Ceiling((poloma.Realm.Cast-1.0/30.0-.000001)/stepSeconds);
            for(int i=1;i<=span+1;i++){
                if(phased && i==span-realmSteps){
                    if(!room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Pressed=InputFlags.Ability2,
                        Hover=ids[0],Direction=(ownerPosition-allyPosition).Normalized}))throw new InvalidDataException("Other Side input refused");
                }
                if(i==span && early && !phased)press(0,InputFlags.Interrupt);
                room.Advance(tick,start/30.0+i*c.elapsedMs/(span*1000.0));
                tick++;
            }
            double after=room.Vitals.HealthForPeer(0);
            if(room.OnOtherSide(0)!=phased)throw new InvalidDataException("Other Side setup at "+c.release);
            double privateAlly=room.Vitals.HealthForPeer(1);
            double allyGain=room.Vitals.HealthForPeer(4)-allyHp;
            int? realmDuration=null;
            if(phased){
                var phase=c.otherSide;
                if(phase==null || entryTick!=end || buffTick-end!=phase.start-c.end)
                    throw new InvalidDataException("Other Side transition at "+c.end);
                double previousHealth=after;
                while(room.OnOtherSide(0) && tick-buffTick<=90){
                    previousHealth=room.Vitals.HealthForPeer(0);
                    room.Advance(tick++);
                }
                realmDuration=tick-1-buffTick;
                if(realmDuration!=phase.end-phase.start || Math.Abs(previousHealth-phase.beforeExit.Health)>.06 ||
                    Math.Abs(room.Vitals.HealthForPeer(0)-phase.afterExit.Health)>.06)
                    throw new InvalidDataException("Other Side exit at "+phase.end);
            }
            if(Math.Abs(privateAlly-Math.Max(0,observedAlly.after.Health))<.06)retailAllyMatches++;
            if(observedAlly.after.Health>observedAlly.before.Health && Math.Abs(privateAlly-observedAlly.after.Health)<.06)retailAllyHeals++;
            if(end-start==span)timingMatches++;
            if(Math.Abs(after-c.afterEnd.Health)<.06)healthMatches++;
            if(Math.Abs(allyGain-(c.endWeakened?4:8))<.06)allyChecks++;
            rows.Add(new{rec.recording,c.release,expectedTicks=span,privateTicks=end-start,early,
                c.endWeakened,before=c.beforeEnd.Health,expected=c.afterEnd.Health,after,phased,realmDuration,allyGain,
                allyHealthBefore=observedAlly.before.Health,allyExpected=observedAlly.after.Health,privateAlly,allyDistance=(allyPosition-ownerPosition).Length()});
        }
        var counterattacks=CompareCounters(records,game,bakko,sword,sirius,ids);
        File.WriteAllText(output,json.Serialize(new{privateVersion=410,casts=rows.Count,healthMatches,timingMatches,interrupts,realmInterrupts,retailAllyMatches,retailAllyHeals,allyChecks,rows,counterattacks,
            scope="End healing uses observed owner and ally positions, health, and recovery ceilings. Dead actors count as zero health. Apply Other Side through Poloma's input for the two recorded phase entries. Explicitly interrupt other shorter guards; original inputs are unknown. Interpolate the elapsed time between release and removal. A separate wounded ally at two units is a control."}));
        Console.WriteLine("Parry endings: {0}/{1} owner health, {2} durations, {3} ally controls.",healthMatches,rows.Count,timingMatches,allyChecks);
        if(rows.Count<28 || healthMatches!=rows.Count || retailAllyMatches!=rows.Count || timingMatches!=rows.Count || allyChecks!=rows.Count)
            throw new InvalidDataException("Parry end-of-guard comparison failed");
    }
}
