using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayGlacialPrism {
    public sealed class Enemy {public int[] actor;public int champion;public float[] position;public double? health;}
    public sealed class FireballHit {public int tick,projectile;public bool refresh;}
    public sealed class Cast {
        public int start,end,onset,targetChampion;public int[] ms,owner,target,rites;
        public double?[] shield,speed,health;public float[] targetPosition,ownerPosition,endPosition;public FireballHit[] fireballHits;
        public Dictionary<string,object> removal;public Enemy[] endEnemies;public int[][] newChill;
    }
    public sealed class Evidence {public string map;public Cast[] cases;}
    static Vector2 Vec(float[] p){return new Vector2(p[0],p[1]);}
    static void Need(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer();
        var data=json.Deserialize<Evidence>(File.ReadAllText(original));
        var frost=TeamArenaWorld.FrostBoltRules.Load(game);var bakko=StockBakkoRules.Load(game);var ulric=TeamArenaWorld.UlricRules.Load(game);
        var ashka=StockAshkaRules.Load(game);var sirius=TeamArenaWorld.SunriseRules.Load(game);
        var ids=Enumerable.Range(201,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var roster=new[]{ArenaChampion.Alysia,ArenaChampion.Sirius,ArenaChampion.Ulric,ArenaChampion.Ashka};
        var posts=new[]{new Vector2(-4,2),new Vector2(8,1),new Vector2(-1,2),new Vector2(10,4)};
        Func<int[],TeamArenaWorld> create=rites=>new TeamArenaWorld(new[]{1,2,1,2},ids,posts,Path.Combine(game,@"Battlerite\Maps"),
            data.map,new Vector2(),bakko,240,.6,0,roster,equippedRites:new[]{rites,null,null,null},
            frostRules:frost,ashkaRules:ashka,sunriseRules:sirius,radiantRules:ulric);
        Action<TeamArenaWorld,int,int,bool> press=(room,tick,target,self)=>room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],
            Ack=room.Match.LastTick,Pressed=InputFlags.Ability4|(self?InputFlags.SelfCast:0),Hover=ids[target]});
        int amounts=0,known=0,ends=0,natural=0,barMatches=0,speedFrames=0,timed=0,observedChill=0,repeatedChill=0;
        int fireballFrames=0,matchingFireballFrames=0;
        var rows=new List<object>();
        foreach(var c in data.cases){
            var room=create(c.rites.Where(r=>TeamArenaWorld.SupportsRite(ArenaChampion.Alysia,r)).ToArray());
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            bool self=c.target.SequenceEqual(c.owner);
            int target=self?0:2,peer=-1,removed=-1,reason=0,current=c.start;
            var hitSeats=new HashSet<int>();
            room.AshkaStatus+=(a,b,type,ability,duration,position)=>{if(type==frost.Prism.Buff)peer=b;};
            room.PrismEnded+=(seat,r)=>{reason=r;removed=current;};
            room.ChillChanged+=(seat,status,created)=>{if(created && status.Ability==frost.Prism.Ability)hitSeats.Add(seat);};
            room.Movement.AdvanceFlight(0,Vec(c.ownerPosition),Vec(c.ownerPosition),1);
            room.Movement.AdvanceFlight(target,Vec(c.targetPosition),Vec(c.targetPosition),1);
            press(room,tick,target,self);
            int steps=0;
            while(peer<0 && steps<4){room.Advance(tick++);steps++;}
            Need(target==peer,"Wrong Glacial Prism recipient at "+c.start);
            if(steps==c.start-c.onset+1)timed++;
            double initial=room.PrismShield(target),clock=room.Frost[0].Release;
            double? delta=c.shield[1]-c.shield[0];
            if(delta.HasValue){known++;if(Math.Abs(delta.Value-initial)<.01)amounts++;}
            var mapped=new Dictionary<int,int[]>();
            room.Movement.AdvanceFlight(target,Vec(c.endPosition),Vec(c.endPosition),1);
            foreach(var e in c.endEnemies){
                int seat=Array.IndexOf(roster,(ArenaChampion)e.champion);
                if(seat<0 || e.health<=0)continue;
                room.Movement.AdvanceFlight(seat,Vec(e.position),Vec(e.position),1);mapped[seat]=e.actor;
            }
            int matched=0,count=0;
            double startingHealth=room.Vitals.HealthForPeer(target);
            for(int i=1;i<c.ms.Length;i++){
                current=c.start+i-1;
                if(i>1)room.Advance(tick++,clock+(c.ms[i]-c.ms[1])*.001);
                if(c.fireballHits.Length>0){
                    foreach(var hit in c.fireballHits){
                        if(hit.tick==current)room.Vitals.Hit(target,tick-1,ashka.Chain.Single(x=>x.Projectile==hit.projectile).Damage,true,3);
                        if(hit.refresh && current==hit.tick+1)room.Vitals.PeriodicHit(target,tick-1,ashka.IgniteDamage,3);
                    }
                    fireballFrames++;
                    if(Math.Abs(room.PrismShield(target)-c.shield[i].Value)<.001 &&
                       Math.Abs(startingHealth-room.Vitals.HealthForPeer(target)-(c.health[1]-c.health[i]).Value)<.001)
                        matchingFireballFrames++;
                }
                if(!c.speed[i].HasValue)continue;
                double speed=room.Movement.BaseSpeedForPeer(target)*(1+room.PrismHaste(target));
                if(Math.Abs(speed-c.speed[i].Value)<=.011)matched++;
                count++;
            }
            speedFrames+=count;barMatches+=matched;
            bool expired=c.removal.ContainsKey("1985281927");
            if(expired){natural++;if(removed==c.end && reason==1985281927)ends++;}
            // Breaks in the recorded encounter need incoming damage. Only natural bursts are compared here.
            if(expired)foreach(var actor in c.newChill){
                observedChill++;if(removed==c.end && hitSeats.Any(i=>mapped.ContainsKey(i) && actor.SequenceEqual(mapped[i])))repeatedChill++;
            }
            rows.Add(new{c.start,c.end,self,initial,observedShieldDelta=delta,actualEnd=removed,reason,expired,windupSteps=steps,
                originalWindupSteps=c.start-c.onset+1,speedFrames=count,speedMatches=matched,
                privateColdTargets=hitSeats.Where(mapped.ContainsKey).Select(i=>mapped[i]).ToArray(),c.newChill});
        }
        var baseRoom=create(new int[0]);int t=0;while(baseRoom.Match.Phase!=ArenaMatchPhase.Fighting)baseRoom.Advance(t++);
        press(baseRoom,t,1,false);baseRoom.Advance(t++);baseRoom.Advance(t++);
        Need(baseRoom.PrismShield(1)==0 && baseRoom.Frost[0].PrismReadyTick==t-1+15,"Enemy hover miss");
        while(t<baseRoom.Frost[0].PrismReadyTick)baseRoom.Advance(t++);
        press(baseRoom,t,1,true);baseRoom.Advance(t++);baseRoom.Advance(t++);
        double hp=baseRoom.Vitals.HealthForPeer(0);
        Need(baseRoom.PrismShield(0)==24 && baseRoom.PrismHaste(0)==0,"Base self cast");
        baseRoom.Vitals.PeriodicHit(0,t-1,18,1);Need(baseRoom.PrismShield(0)==6,"Partial absorption");
        baseRoom.Vitals.Hit(0,t-1,10,true,1);Need(baseRoom.PrismShield(0)==0 && hp-baseRoom.Vitals.HealthForPeer(0)==4,"Break and overflow");
        var blast=create(new[]{TeamArenaWorld.ArcticBlast});
        int now=0;while(blast.Match.Phase!=ArenaMatchPhase.Fighting)blast.Advance(now++);
        var center=new Vector2(-3,2);
        var near=center+new Vector2(2.8f,0);var far=center+new Vector2(4,0);
        blast.Movement.AdvanceFlight(0,center,center,1);blast.Movement.AdvanceFlight(1,near,near,1);blast.Movement.AdvanceFlight(3,far,far,1);
        int offensiveReleases=0,bursts=0;
        blast.BoltCreated+=bolt=>{offensiveReleases++;};
        blast.PrismEnded+=(p,r)=>{bursts++;};
        blast.Submit(0,now,new NativeTrainingInput{Actor=ids[0],Ack=blast.Match.LastTick,Pressed=InputFlags.Ability2});
        blast.Advance(now++);Need(blast.Frost[0].Winding,"Missing Ice Lance precondition");
        press(blast,now,0,true);blast.Advance(now++);blast.Advance(now++);
        Need(blast.PrismShield(0)==24 && blast.Frost[0].LanceReadyTick==0,"Prism interrupt priority");
        var nearHp=blast.Vitals.HealthForPeer(1);var farHp=blast.Vitals.HealthForPeer(3);
        for(int i=0;i<44;i++)blast.Advance(now++);
        Need(bursts==1 && offensiveReleases==0 && nearHp-blast.Vitals.HealthForPeer(1)==14
             && blast.ChillSlow(1)>0 && blast.ChillSlow(3)==0 && farHp==blast.Vitals.HealthForPeer(3),"Arctic Blast area and expiry");
        File.WriteAllText(output,json.Serialize(new{cases=rows.Count,knownShieldDeltas=known,shieldDeltaMatches=amounts,exactReleaseTicks=timed,
            naturalExpiries=natural,matchingEndTicks=ends,speedFrames,speedMatches=barMatches,observedChill,repeatedChill,fireballFrames,matchingFireballFrames,rows,
            scope="Direct Prism casts from Alysia. Recipient inputs and target poses come from the original recording. Haste is compared with displayed movement speed, which includes other effects. For confirmed Fireball contacts and Ignite replacements, the room receives the installed damage on contact and the following burn tick. Other incoming damage, travel and overlapping shields are omitted. Base absorption, invalid targets, interruption and the Arctic Blast area are checked separately."}));
        Console.WriteLine("Glacial Prism: {0} recipients, {1}/{2} shield deltas, {3}/{4} natural ends, {5}/{6} public speed samples",rows.Count,amounts,known,ends,natural,barMatches,speedFrames);
        Need(rows.Count==33 && natural==30 && ends>=29 && known==28 && amounts>=25 && timed>=31 &&
             speedFrames==1406 && barMatches>=1113 && repeatedChill>=2 && fireballFrames==43 && matchingFireballFrames==fireballFrames,"Incomplete Glacial Prism comparison");
    }
}
