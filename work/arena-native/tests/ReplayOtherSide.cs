using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayOtherSide
{
    public sealed class GuideTrip {public int start,end,launch;public float[] casterAtLaunch,targetAtImpact,casterAtDeparture,targetAtDeparture,allyAtExit;}
    public sealed class Ally {public int[] entity;public double before,after,distance,recoveryCeiling;public bool linked;public GuideTrip spiritGuideTravel;}
    public sealed class PathFrames { public int[] entity;public float[][] positions; }
    public sealed class GrandHit {public int release,ability;public int[] target,battlerites,millis;public float[] caster,heading;public PathFrames[] paths;}
    public sealed class Cast {public int start,end;public int[] caster;public bool selfCast;public Dictionary<string,object> removal;public Ally[] alliesAtExit;public GrandHit[] concurrentGrandHits;}
    public sealed class Hp { public double Health,MaxRecoveryHealth; }
    public sealed class Pulse {public int tick;public int[] entity;public Hp before,observed;public double healthLoss;public bool ordinaryMatches,equalCeilingLoss,hearts;}
    public sealed class Recovery {public Pulse[] vortexPulseCandidates;}
    public sealed class Recording {public string map;public Cast[] cases;public Recovery recoveryEvidence;}
    static Vector2 Point(float[] p){return new Vector2(p[0],p[1]);}
    static object CheckVortex(Recording recording,string game,StockBakkoRules bakko,GameObjectId[] ids,TeamArenaWorld.MirrorRules mirror){
        var checks=new List<object>();
        foreach(var p in recording.recoveryEvidence.vortexPulseCandidates.Where(p=>!p.ordinaryMatches && p.equalCeilingLoss)){
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(),new Vector2(-4,3),new Vector2(2,0),new Vector2(-4,-3)},
                Path.Combine(game,@"Battlerite\Maps"),recording.map,new Vector2(),bakko,260,.55,0,
                new[]{ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Zander,ArenaChampion.Bakko},mirrorRules:mirror);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            double low=p.before.MaxRecoveryHealth-bakko.RecoveryWindow;
            if(low<=0)throw new InvalidDataException("An ordinary nonfatal hit cannot establish this ceiling");
            room.Vitals.Hit(0,room.Match.LastTick,260-low,false,-1);
            room.Vitals.Heal(0,p.before.Health-low);
            bool hearts=false;
            if(p.hearts){
                room.AshkaStatus+=(s,t,type,ability,duration,pos)=>{if(s==2 && t==0 && type==mirror.Cards.Hearts)hearts=true;};
                if(!room.Submit(2,tick,new NativeTrainingInput{Actor=ids[2],Ack=room.Match.LastTick,Pressed=InputFlags.Ability1,
                    Direction=new Vector2(-1,0)}))throw new InvalidDataException("Vortex Trick Shot rejected");
                for(int i=0;i<24;i++)room.Advance(tick++);
                if(!hearts)throw new InvalidDataException("Vortex fixture failed to apply Hearts");
            }
            if(Math.Abs(room.Vitals.HealthForPeer(0)-p.before.Health)>.051 ||
               Math.Abs(room.Vitals.RecoveryForPeer(0)-p.before.MaxRecoveryHealth)>.051)throw new InvalidDataException("Vortex setup "+p.tick);
            room.ApplyVortexDamage(0,ArenaRules.DamagePerTick);
            double hp=room.Vitals.HealthForPeer(0),ceiling=room.Vitals.RecoveryForPeer(0);
            if(Math.Abs(hp-p.observed.Health)>.051 || Math.Abs(ceiling-p.observed.MaxRecoveryHealth)>.051)
                throw new InvalidDataException("Vortex health or ceiling mismatch "+p.tick);
            room.Vitals.Heal(0,260);
            if(Math.Abs(room.Vitals.HealthForPeer(0)-ceiling)>.051)throw new InvalidDataException("Healed past vortex ceiling");
            checks.Add(new{p.tick,p.entity,hp,ceiling,hearts});
        }
        if(checks.Count!=8)throw new InvalidDataException("Missing retail vortex cases");
        return checks;
    }
    static object CheckWalking(string game,string map,StockBakkoRules bakko,TeamArenaWorld.SoulRules rules,GameObjectId[] ids,bool walker){
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(),new Vector2(-4,3),new Vector2(3,3),new Vector2(-4,-3)},
            Path.Combine(game,@"Battlerite\Maps"),map,new Vector2(),bakko,240,.55,0,
            new[]{ArenaChampion.Poloma,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},
            equippedRites:new int[][]{walker?new[]{TeamArenaWorld.SpiritWalkerRite}:null,null,null,null},soulRules:rules);
        int tick=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        Action<InputFlags,bool> step=(pressed,walk)=>{
            var sample=new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Hover=ids[0],Direction=new Vector2(1,0),
                Pressed=pressed,Held=walk?InputFlags.Move:InputFlags.None,Movement=walk?new Vector2(1,0):new Vector2()};
            if(!room.Submit(0,tick,sample))throw new InvalidDataException("Rejected Other Side movement input");
            room.Advance(tick++);
        };
        Func<InputFlags,float> walkTick=pressed=>{
            var before=room.Movement.OriginForPeer(0);
            step(pressed,true);
            return (room.Movement.OriginForPeer(0)-before).X;
        };
        float normal=walkTick(InputFlags.None);
        step(InputFlags.Ability2,false);
        for(int i=0;i<3 && !room.OnOtherSide(0);i++)step(InputFlags.None,false);
        if(!room.OnOtherSide(0))throw new InvalidDataException("Movement fixture did not phase");
        // Wait out the ordinary post-cast recovery before probing the phase's ability lock.
        for(int i=0;i<16;i++)step(InputFlags.None,false);
        float phased=walkTick(InputFlags.Ability1);
        if(room.Souls[0].Winding)throw new InvalidDataException("Soul Bolt started while phased");
        for(int i=0;i<70 && room.OnOtherSide(0);i++)step(InputFlags.None,false);
        float restored=walkTick(InputFlags.None);
        if(room.OnOtherSide(0) || Math.Abs(normal-rules.WalkSpeed/30)>.001 || Math.Abs(phased-normal*(walker?1.6:1.4))>.001 ||
           Math.Abs(restored-normal)>.001)throw new InvalidDataException("Other Side movement: "+normal+", "+phased+", "+restored);
        step(InputFlags.Ability1,false);
        if(!room.Souls[0].Winding)throw new InvalidDataException("Soul Bolt failed to resume after Other Side");
        return new{spiritWalker=walker,normal,phased,restored};
    }
    public static void Run(string game,string source,string output){
        var json=new JavaScriptSerializer();var recording=json.Deserialize<Recording>(File.ReadAllText(source));
        var rules=TeamArenaWorld.SoulRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var mirror=TeamArenaWorld.MirrorRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var results=new List<object>();int exact=0,checkedAllies=0;
        foreach(var cast in recording.cases){
            bool natural=cast.removal!=null && cast.removal.ContainsKey("-1194366619");
            int expectedTicks=natural?54:cast.end-cast.start;
            int recipient=cast.selfCast?0:2;
            double separation=cast.alliesAtExit.Length==1?12:cast.alliesAtExit.Max(a=>a.distance);
            var shot=cast.concurrentGrandHits.SingleOrDefault();
            bool bounce=shot!=null && shot.battlerites.Contains(TeamArenaWorld.ArcaneShenanigans);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(),new Vector2(-3,3),
                new Vector2((float)separation,0),new Vector2(-4,-3)},Path.Combine(game,@"Battlerite\Maps"),recording.map,
                new Vector2(),bakko,240,.55,0,new[]{ArenaChampion.Poloma,shot==null?ArenaChampion.Bakko:ArenaChampion.Zander,ArenaChampion.Bakko,ArenaChampion.Bakko},
                equippedRites:new int[][]{null,bounce?new[]{TeamArenaWorld.ArcaneShenanigans}:null,null,null},mirrorRules:shot==null?null:mirror,soulRules:rules);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            Action<int,InputFlags,int> press=(seat,flag,hover)=>{
                var d=room.Movement.OriginForPeer(hover)-room.Movement.OriginForPeer(seat);
                if(!room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Pressed=flag,
                    Held=flag&InputFlags.SelfCast,Hover=ids[hover],HasAimLength=true,AimLength=d.Length(),
                    Direction=d.Length()>.001f?d.Normalized:new Vector2(1,0)}))throw new InvalidDataException("Other Side input");
            };
            Action<int> advance=n=>{for(int i=0;i<n;i++)room.Advance(tick++);};
            if(cast.alliesAtExit.Length==2 && cast.alliesAtExit.All(a=>a.linked)){
                press(0,InputFlags.Ability1,2);advance(25);
            }
            foreach(var ally in cast.alliesAtExit){
                int peer=ally.entity.SequenceEqual(cast.caster)?0:2;
                // Reach the original ceiling through ordinary damage before setting the exit health.
                double low=ally.recoveryCeiling<room.Vitals.MaxHealthForPeer(peer)?ally.recoveryCeiling-bakko.RecoveryWindow:ally.before;
                room.Vitals.Hit(peer,tick,room.Vitals.HealthForPeer(peer)-low,true,1);
                room.Vitals.Heal(peer,ally.before-low,peer==0?2:0);
                if(Math.Abs(room.Vitals.RecoveryForPeer(peer)-ally.recoveryCeiling)>.06 ||
                   Math.Abs(room.Vitals.HealthForPeer(peer)-ally.before)>.06)throw new InvalidDataException("Original starting vitals "+cast.start);
            }
            // A miss against an opponent and an interrupted valid attempt leave the full cooldown available.
            press(0,InputFlags.Ability2,1);advance(3);
            if(room.Souls[0].RealmReady!=tick-1+15)throw new InvalidDataException("Other Side miss cooldown");
            advance(16);press(0,InputFlags.Ability2,2);advance(1);press(0,InputFlags.Interrupt,2);advance(2);
            var trip=cast.alliesAtExit.Select(a=>a.spiritGuideTravel).SingleOrDefault(g=>g!=null);
            Action<int,float[]> place=(seat,p)=>room.Movement.AdvanceFlight(seat,Point(p),Point(p),1);
            if(trip!=null){
                place(0,trip.casterAtLaunch);place(1,trip.targetAtImpact);place(2,trip.allyAtExit);
                press(0,InputFlags.Ability3,1);advance(cast.start-trip.launch+3);
                if(room.Souls[0].Guide.Target!=1)throw new InvalidDataException("Concurrent guide failed to attach");
            }
            int release=tick+2;
            press(0,InputFlags.Ability2|(cast.selfCast?InputFlags.SelfCast:0),cast.selfCast?1:2);advance(3);
            if(!room.OnOtherSide(recipient) || room.Souls[0].RealmReady!=release+360 || Math.Abs(room.RealmSpeed(recipient)-1.4)>.001)
                throw new InvalidDataException("Other Side release "+cast.start);
            int shotRelease=-1,hitTick=-1,hitPeer=-1;
            room.GrandCreated+=s=>shotRelease=room.Match.LastTick;
            room.GrandTargets+=s=>{hitPeer=s.Hits.Last();hitTick=room.Match.LastTick;};
            Action advanceEncounter=()=>{
                int original=cast.start+tick-release;
                double clock=tick/30.0;
                if(trip!=null && original==trip.start-2){
                    place(0,trip.casterAtDeparture);place(1,trip.targetAtDeparture);
                    press(0,InputFlags.Ability3,1);
                }
                if(shot!=null){
                    if(original==shot.release-29){
                        var pos=Point(shot.caster);room.Movement.AdvanceFlight(1,pos,pos,1);
                        if(!room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Pressed=InputFlags.Ability2,
                            Direction=Point(shot.heading).Normalized,HasAimLength=true,AimLength=8}))throw new InvalidDataException("Zander input rejected");
                    }
                    int age=original-shot.release;
                    if(age>=0){
                        foreach(var path in shot.paths){
                            int peer=path.entity.SequenceEqual(cast.caster)?0:2;
                            var pos=Point(path.positions[age]);room.Movement.AdvanceFlight(peer,pos,pos,1);
                        }
                        clock=(tick-age)/30.0+shot.millis[age]/1000.0;
                    }
                }
                room.Advance(tick++,clock);
            };
            while(tick<release+expectedTicks)advanceEncounter();
            if(!room.OnOtherSide(recipient))throw new InvalidDataException("Early Other Side expiry");
            if(!natural)press(recipient,InputFlags.Interrupt,recipient);
            advanceEncounter();
            if(trip!=null && !room.GuideTravelling(0))throw new InvalidDataException("Expected Spirit Guide travel on phase exit");
            if(shot!=null && (shotRelease!=release+shot.release-cast.start || hitTick!=release+expectedTicks ||
                hitPeer!=(shot.target.SequenceEqual(cast.caster)?0:2)))throw new InvalidDataException("Overlapping Grand Conjuration timing or target mismatch");
            if(room.OnOtherSide(recipient))throw new InvalidDataException("Other Side failed to end");
            var comparisons=new List<object>();
            foreach(var ally in cast.alliesAtExit){
                int peer=ally.entity.SequenceEqual(cast.caster)?0:2;
                double health=room.Vitals.HealthForPeer(peer);
                bool matched=Math.Abs(health-ally.after)<.06;
                if(matched)exact++;checkedAllies++;
                comparisons.Add(new{entity=ally.entity,ally.before,ally.recoveryCeiling,retail=ally.after,privateHealth=health,matched});
            }
            results.Add(new{original=cast.start,cast.selfCast,retailTicks=cast.end-cast.start,privateTicks=expectedTicks,
                originalNaturalExpiry=natural,allies=comparisons,concurrentSpiritGuide=trip!=null,concurrentGrandHit=shot==null?(int?)null:cast.start+hitTick-release});
        }
        if(results.Count!=15 || exact!=29 || checkedAllies!=29)throw new InvalidDataException("Incomplete Other Side comparison: "+exact+"/"+checkedAllies);
        var movement=new[]{CheckWalking(game,recording.map,bakko,rules,ids,false),CheckWalking(game,recording.map,bakko,rules,ids,true)};
        var vortex=CheckVortex(recording,game,bakko,ids,mirror);
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,matchedExitVitals=exact,comparedExitVitals=checkedAllies,cases=results,movement,vortex,
            scope="Fixtures use the observed exit separation, recoverable ceiling and Spirit Links. The concurrent Grand Conjuration uses recorded flight positions and clock. Bakko stands in for Shifu. Early exit inputs remain unknown. Vortex checks cover the eight nonfatal pulses that distinguish the two ceiling rules, including the target with Hearts from Trick Shot."}));
        Console.WriteLine("Other Side: {0} of {1} original exit health readings matched across 15 successful casts.",exact,checkedAllies);
    }
}
