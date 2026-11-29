using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplaySpiritGuide {
    public sealed class Pose {public float x,y;public int millis;public bool IsTravelling; public Vector2 Point(){return new Vector2(x,y);} }
    public sealed class OrbSample {public int tick;public double? health;public bool? travelling;public float[] position;}
    public sealed class OrbHistory {public int type;public OrbSample[] observations;}
    public sealed class Anchor {public int start;public int[] target;public float[] position;public Pose targetAtRelease,targetNextSnapshot;public OrbHistory worldTarget;}
    public sealed class TravelUpdate {public int tick;public double seconds;public float[] endpoint;}
    public sealed class Trip {public int start,end,precedingLaunch;public Anchor anchor;public Pose[] track;public TravelUpdate[] travelUpdates;}
    public sealed class Launch {public int start;public float[] origin,heading;public int[] battlerites;public Pose sunriseAtImpact;}
    public sealed class Family {public string ability;public Trip[] recasts;public Launch[] launches;}
    public sealed class Recording {public string map;public Family[] cases;}
    public sealed class Source {public Recording[] recordings;}
    static Vector2 Vec(float[] p){return new Vector2(p[0],p[1]);}
    static object AllyCheck(string game,string map,TeamArenaWorld.SoulRules rules,StockBakkoRules bakko,GameObjectId[] ids){
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(),new Vector2(-3,0),new Vector2(3,0),new Vector2(-4,4)},
            Path.Combine(game,@"Battlerite\Maps"),map,new Vector2(),bakko,240,.55,0,
            new[]{ArenaChampion.Poloma,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},soulRules:rules);
        int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        Action<float> fire=x=>{
            if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,
                Direction=new Vector2(x,0),Pressed=InputFlags.Ability3}))throw new InvalidDataException("Guide test input");
        };
        room.Vitals.Hit(2,tick,64,false,-1);double before=room.Vitals.HealthForPeer(2);
        fire(1);int attachment=-1;
        room.GuideAnchored+=seat=>attachment=room.Match.LastTick;
        for(int i=0;i<28;i++)room.Advance(tick++);
        double restored=room.Vitals.HealthForPeer(2)-before;int energy=room.Vitals.EnergyForPeer(0);
        var g=room.Souls[0].Guide;
        if(restored!=16 || energy!=7 || g.Target!=2 || g.AnchorUntil!=attachment+90)throw new InvalidDataException("Allied Spirit Guide impact");
        while(tick<attachment+90)room.Advance(tick++);
        if(!g.Available(tick-1))throw new InvalidDataException("Early recast expiry");
        room.Advance(tick++);
        if(g.Available(tick-1))throw new InvalidDataException("Stale recast");
        fire(1);room.Advance(tick++);
        if(room.Souls[0].Winding)throw new InvalidDataException("Expired recast ignored the main cooldown");
        while(tick<g.Ready)room.Advance(tick++);
        before=room.Vitals.HealthForPeer(1);
        fire(-1);for(int i=0;i<25;i++)room.Advance(tick++);
        double damage=before-room.Vitals.HealthForPeer(1);
        if(damage!=12 || g.Target!=1)throw new InvalidDataException("Base Spirit Guide damage");
        return new{restored,energy,baseDamage=damage,recastWindowTicks=90};
    }
    public static void Run(string game,string path,string output){
        var json=new JavaScriptSerializer();var data=json.Deserialize<Source>(File.ReadAllText(path));
        var bakko=StockBakkoRules.Load(game);var rules=TeamArenaWorld.SoulRules.Load(game);
        var sunrise=TeamArenaWorld.SunriseRules.Load(game);
        var r=rules.Guide;var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var results=new List<object>();int close=0,unknown=0,tested=0,tracks=0,exactTiming=0;
        foreach(var rec in data.recordings){
            var family=rec.cases.Single(c=>c.ability=="Spirit Guide");
            foreach(var t in family.recasts){
                if(t.anchor==null || t.anchor.target!=null && t.anchor.targetAtRelease==null && t.anchor.worldTarget==null){unknown++;continue;}
                var cast=family.launches.Single(l=>l.start==t.precedingLaunch);
                bool tracked=t.anchor.targetAtRelease!=null,bonus=cast.battlerites.Contains(TeamArenaWorld.GhostlyStrikeRite);
                bool orb=t.anchor.worldTarget!=null;
                // Targeted cases isolate the lock and travel. Ground casts must produce their own anchor from the original ray.
                var origin=tracked?new Vector2():Vec(cast.origin);
                var aim=tracked?new Vector2(1,0):Vec(cast.heading).Normalized;
                bool counter=cast.sunriseAtImpact!=null;
                var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,counter?cast.sunriseAtImpact.Point():tracked?new Vector2(3,0):new Vector2(18,5),
                    new Vector2(17,3),new Vector2(17,-5)},Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),bakko,240,.55,0,
                    new[]{ArenaChampion.Poloma,counter?ArenaChampion.Sirius:ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},
                    equippedRites:new int[][]{bonus?new[]{TeamArenaWorld.GhostlyStrikeRite}:null,null,null,null},soulRules:rules,sunriseRules:counter?sunrise:null);
                int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
                if(orb){
                    if(t.anchor.worldTarget.type!=bakko.RuneType)throw new InvalidDataException("Unexpected Guide target");
                    int due=room.Match.PhaseStartTick+600;
                    while(tick<due)room.Advance(tick++);
                    if(room.Orb!=null)throw new InvalidDataException("Early orb");
                    room.Advance(tick++);
                    if(room.Orb==null || room.Orb.Health!=60)throw new InvalidDataException("Orb spawn");
                }
                int release=-1,anchorTick=-1,departure=-1,landing=-1;
                room.BoltCreated+=bolt=>{if(bolt.Type==r.Projectile)release=room.Match.LastTick;};
                room.GuideAnchored+=seat=>anchorTick=room.Match.LastTick;
                room.GuideDeparted+=seat=>departure=room.Match.LastTick;
                room.GuideLanded+=seat=>landing=room.Match.LastTick;
                Action<InputFlags> input=button=>{
                    if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=aim,Pressed=button}))
                        throw new InvalidDataException("Guide command refused");
                };
                input(InputFlags.Ability3);room.Advance(tick++);
                input(InputFlags.Interrupt);room.Advance(tick++);
                if(room.Souls[0].Guide.Ready!=0 || release>=0)throw new InvalidDataException("Interrupted Guide spent cooldown");
                if(counter){
                    room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Direction=new Vector2(1,0),Pressed=InputFlags.Ability4});
                    for(int i=0;i<10;i++)room.Advance(tick++);
                }
                int pressed=tick;input(InputFlags.Ability3);
                double orbPushError=0;
                for(int i=0;i<30;i++){
                    room.Advance(tick++);
                    if(!orb || anchorTick<0)continue;
                    int originalTick=t.anchor.start+tick-1-anchorTick;
                    var sample=t.anchor.worldTarget.observations.SingleOrDefault(o=>o.tick==originalTick);
                    if(sample==null)continue;
                    if(sample.health.HasValue && room.Orb.Health!=sample.health.Value)throw new InvalidDataException("Orb HP "+originalTick);
                    if(sample.travelling.HasValue && (room.Orb.PushSeconds>0)!=sample.travelling.Value)throw new InvalidDataException("Orb movement flag "+originalTick);
                    if(sample.position!=null)orbPushError=Math.Max(orbPushError,(room.Orb.Position-Vec(sample.position)).Length());
                }
                var g=room.Souls[0].Guide;
                if(release!=pressed+5 || anchorTick<=release || !g.Available(tick) || g.Ready!=release+240 ||
                   (tracked?g.Target!=1:g.Target!=-1))throw new InvalidDataException("Guide release or anchor "+t.start);
                if(tracked && (Math.Abs(room.Vitals.HealthForPeer(1)-(240-r.Damage-(bonus?r.BonusDamage:0)))>.05 ||
                   room.Vitals.EnergyForPeer(0)!=r.Energy))throw new InvalidDataException("Guide damage or energy");
                if(orb && (g.OrbTarget!=room.Orb || anchorTick-release!=t.anchor.start-cast.start || room.Vitals.EnergyForPeer(0)!=0 || orbPushError>.07))
                    throw new InvalidDataException("Guide orb contact tick="+(anchorTick-release)+" push error="+orbPushError);
                var from=t.track[1].Point();room.Movement.AdvanceFlight(0,from,from,1);
                if(tracked){var lockPosition=t.anchor.targetAtRelease.Point();room.Movement.AdvanceFlight(1,lockPosition,lockPosition,1);}
                pressed=tick;input(InputFlags.Ability3);
                for(int i=0;i<3;i++)room.Advance(tick++);
                if(departure!=pressed+2 || !g.Travelling || g.Available(tick))throw new InvalidDataException("Guide recast "+t.start);
                int firstPositionDifference=-1;
                double maxPositionError=0;
                input(InputFlags.Ability1);
                for(int i=0;i<65 && g.Travelling;i++){
                    int age=tick-departure,index=Math.Min(age+1,t.track.Length-1);
                    if(tracked && age==1 && !t.anchor.targetNextSnapshot.IsTravelling){
                        var pos=t.anchor.targetNextSnapshot.Point();
                        room.Movement.AdvanceFlight(1,pos,pos,1);
                    }
                    if(tracked && age==2){var moved=new Vector2(15,-3);room.Movement.AdvanceFlight(1,moved,moved,1);}
                    double seconds=(t.track[index].millis-t.track[1].millis)/1000.0+(age+1-index)/30.0;
                    room.Advance(tick++,departure/30.0+seconds);
                    if(age>t.end-t.start)continue;
                    double err=(room.Movement.OriginForPeer(0)-t.track[index].Point()).Length();
                    maxPositionError=Math.Max(maxPositionError,err);
                    if(err>.3 && firstPositionDifference<0)firstPositionDifference=t.start+age;
                }
                if(g.Travelling || room.Souls[0].Winding || landing<0)throw new InvalidDataException("Guide travel lock");
                var init=t.travelUpdates.Single(u=>u.tick==t.start);
                var corrected=t.travelUpdates.Single(u=>u.tick==t.start+1);
                double initialEndpointError=(g.InitialEndpoint-(init.endpoint==null?new Vector2():Vec(init.endpoint))).Length();
                double lockedEndpointError=(g.Destination-Vec(corrected.endpoint)).Length();
                if(initialEndpointError>.025 || lockedEndpointError>.15 || Math.Abs(init.seconds-g.InitialSeconds)>.011 ||
                   Math.Abs(corrected.seconds-g.Seconds)>.015)throw new InvalidDataException("Guide travel status at "+t.start);
                var end=room.Movement.OriginForPeer(0);var retail=t.track[t.track.Length-2].Point();
                double error=(end-retail).Length();tested++;if(error<=.3)close++;
                if(maxPositionError<=.3 && error<=.3)tracks++;
                if(landing-departure==t.end-t.start)exactTiming++;
                int fixedTicks=(int)Math.Ceiling(g.Seconds*30-.000001);
                results.Add(new{originalCast=t.start,tracked,orbTarget=orb,orbPushError=orb?(double?)orbPushError:null,sunriseCounter=counter,ghostlyStrike=bonus,originalTicks=t.end-t.start,privateTicks=landing-departure,
                    fixedTicks,initialEndpointError,lockedEndpointError,firstPositionDifference=firstPositionDifference<0?(int?)null:firstPositionDifference,maxPositionError,
                    privateEnd=new[]{end.X,end.Y},retailEnd=new[]{retail.X,retail.Y},positionError=error});
            }
        }
        if(tested<22 || tracks!=tested || exactTiming!=tested)
            throw new InvalidDataException("Spirit Guide trajectories: "+tracks+" complete tracks, "+exactTiming+" exact landing ticks out of "+tested);
        var ally=AllyCheck(game,data.recordings[0].map,rules,bakko,ids);
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,compared=tested,endpointsWithinPointThree=close,tracksWithinPointThree=tracks,
            exactLandingTicks=exactTiming,unresolvedTargets=unknown,cases=results,ally,
            scope="Champion cases isolate the travel lock with controlled hostile hits. Ground and orb cases use the original projectile ray. The orb spawns in the room and its position follows the simulated impact. Independent damage from Zander between orb impact and recast is outside this comparison. Poloma starts her recast at the recorded position and travels on the original snapshot clock."}));
        Console.WriteLine("Spirit Guide: {0}/{1} measured landings within 0.3 units; {2} target(s) unresolved.",close,tested,unknown);
    }
}
