using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayFrostBolt {
    public sealed class Vital { public double Health; }
    public sealed class Aim {public float[] AimDirection,AimDirectionOffset;public int lastOffsetTick;}
    public sealed class Shot {
        public int onset,release,end,ability;
        public int? targetChampion;public bool chilled;
        public Aim casterAim;public float[] casterOrigin;public float[][] directionProbes;
        public string targetKind;public float[] origin,direction;public float[][] targetPoses;
        public int cooldownPrelude;public int[] castClocks,flightClocks;public Dictionary<string,object> removal;public Vital targetBefore,targetAfter;
    }
    public sealed class Evidence {public string map;public Shot[] shots,casts;}
    sealed class Flight {public string reason;public int finished,steps;public double damage,elapsed,spawnError;public float[] wallPoint;}
    static Vector2 Vec(float[] xy){return new Vector2(xy[0],xy[1]);}
    internal static void Run(string game,string path,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=16000000};
        var evidence=json.Deserialize<Evidence>(File.ReadAllText(path));
        var bakko=StockBakkoRules.Load(game);var frost=TeamArenaWorld.FrostBoltRules.Load(game);
        var ashka=StockAshkaRules.Load(game);var sirius=TeamArenaWorld.SunriseRules.Load(game);
        var ids=Enumerable.Range(201,4).Select(v=>new GameObjectId((uint)v,1)).ToArray();
        var rows=new List<object>();int matches=0,misses=0,walls=0,bodyHits=0,windups=0;
        bool lance=evidence.shots==null;
        Flight Simulate(Shot s,string expected,Vector2 direction,Vector2 origin,Vector2 cursor){
            var side=new Vector2(-direction.Y,direction.X);
            var positions=new[]{origin,origin+side*10,origin+side*16,origin+side*20};
            var selected=new[]{ArenaChampion.Alysia,(ArenaChampion)(s.targetChampion??(int)ArenaChampion.Bakko),ArenaChampion.Alysia,ArenaChampion.Bakko};
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,positions,Path.Combine(game,@"Battlerite\Maps"),evidence.map,new Vector2(),
                bakko,240,.6,0,selected,ashkaRules:ashka,sunriseRules:sirius,frostRules:frost);
            int tick=0;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            Action<Vector2,Vector2> press=(aim,cursor)=>room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,
                Direction=aim,CursorDirection=cursor,Pressed=lance?InputFlags.Ability2:InputFlags.Ability1});
            if(s.chilled && expected=="body"){
                var friend=new Vector2(-3,4);var enemy=new Vector2(-1,4);
                room.Movement.AdvanceFlight(2,friend,friend,1);room.Movement.AdvanceFlight(1,enemy,enemy,1);
                room.Submit(2,tick,new NativeTrainingInput{Actor=ids[2],Ack=room.Match.LastTick,Direction=new Vector2(1,0),Pressed=InputFlags.Ability2});
                for(int step=0;step<25;step++)room.Advance(tick++);
                if(room.ChillSlow(1)<=0)throw new InvalidDataException("Chill precondition failed");
                room.Movement.AdvanceFlight(2,positions[2],positions[2],1);
            }
            if(s.ability==frost.Second){
                press(-direction,-direction);for(int step=0;step<28;step++)room.Advance(tick++);
            }
            room.Movement.AdvanceFlight(0,origin,origin,1);
            if(expected=="body")positions[1]=Vec(s.targetPoses[0]);
            room.Movement.AdvanceFlight(1,positions[1],positions[1],1);
            TeamArenaWorld.ArenaBolt cast=null;
            int stepIndex=0,finished=-1;double elapsed=0;string reason=null;
            room.BoltCreated+=b=>{cast=b;};
            room.BoltRemoved+=(b,sec)=>{
                if(b!=cast)return;
                finished=stepIndex;elapsed=sec;
                reason=b.Target==1?"body":b.WallPoint.HasValue?"wall":b.Target.HasValue?"other":"range";
            };
            press(Vec(s.casterAim.AimDirection),cursor);
            double beforeCast=(tick-1)/30.0;int steps=0;
            for(;cast==null && steps<s.castClocks.Length+3;steps++){
                int last=s.castClocks.Length-1;
                double sinceInput=(s.castClocks[Math.Min(steps,last)]-s.cooldownPrelude+Math.Max(0,steps-last)*34)*.001;
                room.Advance(tick++,beforeCast+sinceInput);
            }
            if(cast==null || cast.Ability!=s.ability || cast.Type!=(lance?frost.LanceProjectile:frost.Projectile))
                throw new InvalidDataException("Frost Bolt chain failed to release");
            if((cast.Heading-new StockBakkoCombat.Point(direction.X,direction.Y)).Length>.00001)
                throw new InvalidDataException("Private projectile heading disagrees with retail release "+s.release);
            double health=room.Vitals.HealthForPeer(1);
            for(stepIndex=1;finished<0 && stepIndex<=20;stepIndex++){
                if(expected=="body")positions[1]=Vec(s.targetPoses[Math.Min(stepIndex,s.targetPoses.Length-1)]);
                room.RestoreContactSnapshot(positions);
                int last=s.flightClocks.Length-1;
                double age=(s.flightClocks[Math.Min(last,stepIndex)]-s.flightClocks[0]+Math.Max(0,stepIndex-last)*34)*.001;
                room.Advance(tick++,cast.Started+age);
            }
            double damage=health-room.Vitals.HealthForPeer(1);
            return new Flight{reason=reason,finished=finished,steps=steps,damage=damage,elapsed=elapsed,
                spawnError=(cast.Origin-new StockBakkoCombat.Point(s.origin[0],s.origin[1])).Length,
                wallPoint=cast.WallPoint.HasValue?new[]{cast.WallPoint.Value.X,cast.WallPoint.Value.Y}:null};
        }
        var headingProbes=new List<object>();int bodiesWithConsistentHeading=0;
        var casts=evidence.shots??evidence.casts;
        int offsetMatches=casts.Count(s=>s.direction.SequenceEqual(s.casterAim.AimDirectionOffset));
        int rawMatches=casts.Count(s=>s.direction.SequenceEqual(s.casterAim.AimDirection));
        if(casts.Any(s=>s.casterAim.lastOffsetTick==s.release && !s.direction.SequenceEqual(s.casterAim.AimDirectionOffset)))
            throw new InvalidDataException("Observed simultaneous caster aim and projectile heading disagree");
        foreach(var s in casts){
            int wantedDamage=(lance?frost.LanceDamage:frost.Damage)+(s.chilled?(lance?frost.LanceBonus:frost.BoltBonus):0);
            string expected=s.removal.ContainsKey("-1913042087")?"range":s.removal.ContainsKey("-1404948945")?"wall":
                s.targetKind=="champion" && Math.Abs(s.targetBefore.Health-s.targetAfter.Health-wantedDamage)<.01?"body":null;
            if(expected==null)continue;
            var direction=Vec(s.direction).Normalized;
            var origin=Vec(s.origin)-direction*(float)(lance?0:frost.Offset);
            bool aimObserved=s.direction.SequenceEqual(s.casterAim.AimDirectionOffset);
            // Without a matching actor update, only the launched projectile establishes the heading.
            var flight=Simulate(s,expected,direction,origin,aimObserved?Vec(s.casterAim.AimDirectionOffset):direction);
            bool exact=flight.reason==expected && flight.finished==s.end-s.release && (expected!="body" || Math.Abs(flight.damage-wantedDamage)<.01);
            if(flight.steps==s.castClocks.Length)windups++;
            if(exact){matches++;if(expected=="body")bodyHits++;else if(expected=="wall")walls++;else misses++;}
            rows.Add(new{s.release,ability=s.ability,s.chilled,expected,actual=flight.reason,originalFlightTicks=s.end-s.release,privateFlightTicks=flight.finished,flight.damage,flight.elapsed,
                originalWindupSteps=s.castClocks.Length,privateWindupSteps=flight.steps,rawAim=s.casterAim.AimDirection,offsetAim=s.casterAim.AimDirectionOffset,
                s.casterAim.lastOffsetTick,aimObserved,
                flight.spawnError,flight.wallPoint,exact});
            if(lance && expected=="body"){
                // These inputs all serialize to the observed retail direction. Keep them outside the exact-match count.
                bool consistent=false;
                foreach(var xy in s.directionProbes){
                    var heading=Vec(xy);
                    var probe=Simulate(s,expected,heading.Normalized,Vec(s.casterOrigin),heading);
                    bool retailOutcome=probe.reason==expected && probe.finished==s.end-s.release && Math.Abs(probe.damage-wantedDamage)<.01;
                    consistent|=retailOutcome;
                    headingProbes.Add(new{s.release,heading=xy,origin=s.casterOrigin,actual=probe.reason,flightTicks=probe.finished,probe.damage,
                        retailOutcome});
                }
                if(consistent)bodiesWithConsistentHeading++;
            }
        }
        File.WriteAllText(output,json.Serialize(new{compared=rows.Count,matches,exactWindupSteps=windups,rangeMatches=misses,wallMatches=walls,championMatches=bodyHits,
            observedReleases=casts.Length,offsetMatches,rawMatches,rows,headingProbes,bodiesWithConsistentHeading,
            scope="Aligned at release on the original map with gates open. Includes range expiry, wall impacts and observed champion health loss at the declared base or chilled damage. Target positions are sampled before each step. An allied Ice Lance supplies Chill in the private test when the original victim was chilled."}));
        Console.WriteLine("{0}: {1}/{2} matching flight and impact cases ({3} expiry, {4} wall, {5} champion)",lance?"Ice Lance":"Frost Bolt",matches,rows.Count,misses,walls,bodyHits);
        if(!lance && (rows.Count!=176 || misses<123 || walls<5 || bodyHits!=46 || offsetMatches!=264 || casts.Length!=265)
            || lance && (rows.Count!=48 || misses!=20 || bodyHits<24 || offsetMatches!=63 || bodiesWithConsistentHeading!=28))
            throw new InvalidDataException("Alysia projectile comparison failed");
    }
}
