using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayRetribution {
    public sealed class State {public int tick,ms;public float x,y;public double? Health,MaxRecoveryHealth,Rage,Energy,invulnerable;}
    public sealed class Target {public int[] id;public int kind;public bool hearts,counter;public State[] samples;}
    public sealed class Impact {public int tick,type;public int[] target;public Dictionary<string,string> fields;}
    public sealed class OrbState {public float[] position;public double health;}
    public sealed class Rune {public int[] id;public OrbState before,impact;}
    public sealed class Cast {
        public int release,dashEnd,channelEnd;public int[] rites;public State[] route;public Target[] enemies;
        public float[] channelDirection;public Impact[] impacts;public bool weaken;public Rune orb;
    }
    public sealed class Recording {public string map,recording;public Cast[] cases;}
    public sealed class Evidence {public Recording[] recordings;}
    static Vector2 Pos(State s){return new Vector2(s.x,s.y);}
    static double EmptyDash(string game,string map,GameObjectId[] ids,StockBakkoRules bakko,TeamArenaWorld.SwordRules sword,bool longer){
        var start=new Vector2(-4,2);
        var room=new TeamArenaWorld(new[]{1,1,2,2},ids,new[]{start,new Vector2(-9,3),new Vector2(9,-1),new Vector2(14,-3)},
            Path.Combine(game,@"Battlerite\Maps"),map,new Vector2(),bakko,240,.55,0,
            new[]{ArenaChampion.Raigon,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},swordRules:sword,
            equippedRites:new[]{longer?new[]{TeamArenaWorld.HeadlongRush}:null,null,null,null});
        int t=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting && t<3000)room.Advance(t++);
        room.Movement.AdvanceFlight(0,start,start,1);
        if(!room.Submit(0,t,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability2,Direction=new Vector2(1,0)}))
            throw new InvalidDataException("Range input refused");
        for(int i=0;i<20;i++)room.Advance(t++);
        return (room.Movement.OriginForPeer(0)-start).Length();
    }
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer();var records=json.Deserialize<Evidence>(File.ReadAllText(original)).recordings;
        var bakko=StockBakkoRules.Load(game);var sword=TeamArenaWorld.SwordRules.Load(game);var r=sword.Retribution;
        var sirius=TeamArenaWorld.SunriseRules.Load(game);var mirror=TeamArenaWorld.MirrorRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var rows=new List<object>();int dashTiming=0,channels=0,contacts=0,candidates=0,snares=0,snareMatches=0,healthMatches=0,charged=0,spent=0,selfHealthMatches=0,orbChecks=0,orbMatches=0;
        foreach(var rec in records)foreach(var c in rec.cases){
            var champs=new[]{ArenaChampion.Raigon,ArenaChampion.Bakko,ArenaChampion.Sirius,ArenaChampion.Zander};
            var start=new[]{Pos(c.route[1]),new Vector2(-20,9),new Vector2(18,5),new Vector2(-18,-5)};
            for(int j=0;j<c.enemies.Length;j++){champs[2+j]=(ArenaChampion)c.enemies[j].kind;start[2+j]=Pos(c.enemies[j].samples[1]);}
            var room=new TeamArenaWorld(new[]{1,1,2,2},ids,start,Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),bakko,240,.55,0,champs,
                mirrorRules:mirror,sunriseRules:sirius,swordRules:sword,equippedRites:new[]{c.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Raigon,id)).ToArray(),null,null,null});
            int t=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting && t<3000)room.Advance(t++);
            if(c.orb!=null){
                while(room.Orb==null && t<3000)room.Advance(t++);
                if(room.Orb==null)throw new InvalidDataException("Map orb failed to spawn");
                room.Orb.Position=new Vector2(18,-9);
            }
            Action<int,Vector2> place=(seat,pos)=>room.Movement.AdvanceFlight(seat,pos,pos,1);
            Action<int,InputFlags,Vector2> press=(seat,key,dir)=>{
                if(!room.Submit(seat,t,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Direction=dir,Pressed=key}))
                    throw new InvalidDataException("Support input refused");
            };
            int sun=Array.IndexOf(champs,ArenaChampion.Sirius),card=Array.IndexOf(champs,ArenaChampion.Zander);
            bool hasWeaken=false,hasHearts=false,needsHearts=c.enemies.Any(e=>e.hearts && e.kind==(int)ArenaChampion.Sirius);
            room.AshkaStatus+=(source,target,type,ability,duration,position)=>{
                if(source==sun && target==0 && type==sirius.Crescent.Weaken)hasWeaken=true;
                if(source==card && target==sun && type==mirror.Cards.Hearts)hasHearts=true;
            };
            place(0,new Vector2(2,0));place(1,new Vector2(-18,-8));place(sun,new Vector2());place(card,new Vector2(0,2.5f));
            if(c.weaken)press(sun,InputFlags.Ability1,new Vector2(1,0));
            if(needsHearts)press(card,InputFlags.Ability1,new Vector2(0,-1));
            for(int k=0;k<24;k++)room.Advance(t++);
            if(hasWeaken!=c.weaken || hasHearts!=needsHearts)throw new InvalidDataException("Original status setup failed at "+c.release);
            var before=c.route[c.dashEnd-c.release+3];
            room.Vitals.Heal(0,room.Vitals.MaxHealthForPeer(0));
            room.Vitals.PeriodicHit(0,t,room.Vitals.RecoveryForPeer(0)-before.MaxRecoveryHealth.Value,-1,true);
            room.Vitals.PeriodicHit(0,t,room.Vitals.HealthForPeer(0)-before.Health.Value,-1);
            double ownerHp=room.Vitals.HealthForPeer(0);
            for(int j=0;j<start.Length;j++)room.Movement.AdvanceFlight(j,start[j],start[j],1);
            var orb=room.Orb;
            if(c.orb!=null){orb.Position=new Vector2(c.orb.before.position[0],c.orb.before.position[1]);orb.Health=c.orb.before.health;}
            var cast=room.Swords[0].Retribution;
            room.Swords[0].Rage=(int)(c.route[1].Rage??0);
            var hp=c.enemies.Select((e,j)=>room.Vitals.HealthForPeer(2+j)).ToArray();
            var pushes=new Dictionary<int,int>();var slows=new Dictionary<int,double>();
            int release=-1,channel=-1,end=-1;
            room.RetributionPhase+=(seat,kind,on)=>{
                if(kind==r.Cast.Object && on)release=t;
                if(kind==r.Channel){if(on)channel=t;else end=t;}
            };
            room.AshkaStatus+=(owner,target,kind,skill,duration,pos)=>{
                if(kind==r.Push)pushes[target]=t;if(kind==r.Snare)slows[target]=duration;
            };
            var aim=new Vector2(c.channelDirection[0],c.channelDirection[1]).Normalized;
            if(c.enemies.Any(e=>e.counter && e.kind==(int)ArenaChampion.Sirius))press(sun,InputFlags.Ability4,-aim);
            if(!room.Submit(0,t,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=aim,Pressed=InputFlags.Ability2}))
                throw new InvalidDataException("Retribution input refused");
            for(int k=0;k<15 && release<0;k++){room.Advance(t);t++;}
            if(release<0)throw new InvalidDataException("Dash did not start");
            double error=0;
            for(int i=2;i<c.route.Length+10;i++){
                int index=Math.Min(i-1,c.route.Length-1);
                for(int j=0;j<c.enemies.Length;j++){
                    var state=c.enemies[j].samples[index];
                    var pos=state.invulnerable==1?new Vector2(18,10):Pos(state);
                    room.Movement.AdvanceFlight(2+j,pos,pos,1);
                }
                double ms=i<c.route.Length?c.route[i].ms:c.route.Last().ms+(i-c.route.Length+1)*1000.0/30;
                room.Advance(t,release/30.0+ms/1000.0);
                if(i<c.route.Length && c.route[i].tick<=c.dashEnd)error=Math.Max(error,(room.Movement.OriginForPeer(0)-Pos(c.route[i])).Length());
                t++;
            }
            int retailDash=c.dashEnd-c.release,retailChannel=c.channelEnd-c.dashEnd;
            if(channel-release==retailDash)dashTiming++;
            if(end-channel==retailChannel)channels++;
            if(c.route[1].Rage>0){charged++;if(room.Swords[0].Rage==0)spent++;}
            double selfDelta=room.Vitals.HealthForPeer(0)-ownerHp;
            double observedSelf=c.route[c.dashEnd-c.release+4].Health.Value-before.Health.Value;
            if(Math.Abs(selfDelta-observedSelf)<.06)selfHealthMatches++;
            double? privateOrbLoss=null,originalOrbLoss=null;
            if(c.orb!=null){
                privateOrbLoss=c.orb.before.health-Math.Max(0,orb.Health);originalOrbLoss=c.orb.before.health-c.orb.impact.health;
                orbChecks++;if(Math.Abs((privateOrbLoss-originalOrbLoss).Value)<.06)orbMatches++;
            }
            var results=new List<object>();
            for(int j=0;j<c.enemies.Length;j++){
                var e=c.enemies[j];var effects=c.impacts.Where(impact=>impact.target.SequenceEqual(e.id)).ToArray();
                var push=effects.SingleOrDefault(x=>x.type==r.Push);var slow=effects.SingleOrDefault(x=>x.type==r.Snare);
                bool hit=pushes.ContainsKey(j+2);
                candidates++;if(hit==(push!=null))contacts++;
                double? expected=slow==null?(double?)null:double.Parse(slow.fields["Duration"],CultureInfo.InvariantCulture);
                double? actual=slows.ContainsKey(j+2)?(double?)slows[j+2]:null;
                if(expected.HasValue){snares++;if(actual.HasValue && Math.Abs(actual.Value-expected.Value)<.001)snareMatches++;}
                int impactIndex=c.dashEnd-c.release+4;
                double? loss=e.samples[impactIndex-1].Health-e.samples[impactIndex].Health;
                double privateLoss=hp[j]-room.Vitals.HealthForPeer(j+2);
                if(loss.HasValue && Math.Abs(loss.Value-privateLoss)<.06)healthMatches++;
                results.Add(new{e.kind,retailHit=push!=null,privateHit=hit,retailSnare=expected,privateSnare=actual,retailHpLoss=loss,privateHpLoss=privateLoss});
            }
            rows.Add(new{rec.recording,c.release,charges=c.route[1].Rage,retailDash,privateDash=channel-release,retailChannel,
                privateChannel=end-channel,maxMotionError=error,ownerHealthDelta=selfDelta,originalOwnerHealthDelta=observedSelf,privateOrbLoss,originalOrbLoss,results});
        }
        double ordinary=EmptyDash(game,records[0].map,ids,bakko,sword,false),longer=EmptyDash(game,records[0].map,ids,bakko,sword,true);
        if(ordinary<2 || Math.Abs(longer/ordinary-1-r.ExtraRange)>.002)throw new InvalidDataException("Headlong Rush range bonus failed");
        File.WriteAllText(output,json.Serialize(new{privateVersion=410,casts=rows.Count,dashTiming,channels,contacts,candidates,snares,snareMatches,
            rangeControl=new{ordinary,longer,retailDeclaredBonus=r.ExtraRange},
            healthMatches,selfHealthMatches,charged,spent,orbChecks,orbMatches,rows,scope="Release-aligned with recorded world milliseconds, launch heading, previous enemy positions and visible weapon charges. Recreates active map orbs, Sirius counters, Weaken and allied Hearts on Sirius through skill inputs. Unhittable targets are moved out of range. Training dummies and unrelated spells are omitted."}));
        Console.WriteLine("Retribution: {0}/{1} dash endings, {2} channel durations, {3}/{4} champion contacts, {5} health deltas, {6}/{7} snare durations, {8}/{9} charged resets.",dashTiming,rows.Count,channels,contacts,candidates,healthMatches,snareMatches,snares,spent,charged);
        if(rows.Count<31 || dashTiming<29 || channels!=rows.Count || contacts<candidates || healthMatches<candidates ||
           selfHealthMatches<31 || snareMatches!=snares || spent!=charged || orbMatches<6)
            throw new InvalidDataException("Retribution comparison regressed");
    }
}
