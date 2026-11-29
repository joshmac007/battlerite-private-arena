using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayPotions {
    public sealed class Vitals {public double Health,MaxRecoveryHealth;public double? Energy;}
    public sealed class Ally {public int[] entity;public int champion;public bool? unhittable;public Vitals before,after;public float[][] positions;}
    public sealed class Change {public int tick,seat;public double delta;}
    public sealed class Effect {public int[] target;public int? end;public Change[] healthChanges;}
    public sealed class Cast {
        public int onset,release,impact;public int[] owner,rites,millis,afterMillis;
        public float[] origin,endpoint;public double lifetime;public Ally[] allies;public Effect[] effects;
    }
    public sealed class Recording {public string recording,map;public Cast[] casts;}
    public sealed class Evidence {public Recording[] recordings;}
    static Vector2 XY(float[] point){return new Vector2(point[0],point[1]);}
    static void Press(TeamArenaWorld room,GameObjectId actor,int tick,Cast cast){
        var origin=XY(cast.origin);
        var delta=XY(cast.endpoint)-origin;
        room.Movement.AdvanceFlight(0,origin,origin,1);
        room.Submit(0,tick,new NativeTrainingInput{Actor=actor,Ack=room.Match.LastTick,Pressed=InputFlags.Ability2,
            Direction=delta.LengthSquared()>.000001f?delta.Normalized:new Vector2(1,0),HasAimLength=true,AimLength=delta.Length()});
    }
    static int SeatFor(Cast cast,Ally ally){return ally.entity.SequenceEqual(cast.owner)?0:2;}
    static void PositionAllies(TeamArenaWorld room,Cast cast,int now){
        foreach(var ally in cast.allies){
            int index=Math.Min(ally.positions.Length-1,Math.Max(0,now-cast.release));
            var pos=ally.unhittable==true?new Vector2(-28,8):XY(ally.positions[index]);
            room.Movement.AdvanceFlight(SeatFor(cast,ally),pos,pos,1);
        }
    }
    static int Millis(Cast cast,int now){
        return now<=cast.impact?cast.millis[now-cast.onset+1]:cast.afterMillis[now-cast.impact-1];
    }
    static void RestoreVitals(TeamArenaWorld room,Cast cast,int tick){
        // Previous casts ran against full health. Set the measured health and recovery limits using ordinary damage.
        foreach(var ally in cast.allies){
            int seat=SeatFor(cast,ally);
            var before=ally.before;
            double capacity=room.Vitals.MaxHealthForPeer(seat);
            room.Vitals.PeriodicHit(seat,tick,capacity-before.MaxRecoveryHealth,-1,true);
            room.Vitals.Hit(seat,tick,before.MaxRecoveryHealth-before.Health,false,-1);
            if(before.Energy.HasValue)room.Vitals.GainEnergy(seat,(int)before.Energy.Value);
        }
    }
    internal static void Run(string game,string original,string output){
        var codec=new JavaScriptSerializer{MaxJsonLength=16000000};
        var source=codec.Deserialize<Evidence>(File.ReadAllText(original));
        var bakko=StockBakkoRules.Load(game);var lucie=TeamArenaWorld.PotionRules.Load(game);
        var freya=TeamArenaWorld.ElectricRules.Load(game);
        var ids=Enumerable.Range(0,4).Select(i=>new GameObjectId((uint)(200+2*i),1)).ToArray();
        var picks=new[]{ArenaChampion.Lucie,ArenaChampion.Bakko,ArenaChampion.Freya,ArenaChampion.Bakko};
        var spawn=new[]{new Vector2(0,1),new Vector2(25,-3),new Vector2(1,1),new Vector2(-25,-3)};
        var rows=new List<object>();int releases=0,landings=0,recipients=0,vitalsMatches=0,energyMatches=0,knownEnergy=0,refreshes=0,matchedPulses=0,visiblePulses=0;
        foreach(var rec in source.recordings)foreach(var cast in rec.casts){
            var selected=cast.rites.Where(id=>id==TeamArenaWorld.Stimulant || id==TeamArenaWorld.CompanionPotion).ToArray();
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,spawn,Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),
                bakko,240,.55,0,picks,equippedRites:new[]{selected,new int[0],new int[0],new int[0]},electricRules:freya,potionRules:lucie);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            var effect=cast.effects.SingleOrDefault();
            var prior=effect==null?null:rec.casts.LastOrDefault(c=>c.impact<cast.onset && c.owner.SequenceEqual(cast.owner)
                && c.effects.Any(e=>e.end==cast.impact && e.target.SequenceEqual(effect.target)));
            var first=prior??cast;
            double offset=(tick-1)/30.0-Millis(first,first.onset-1)/1000.0;
            if(prior!=null){
                refreshes++;
                Press(room,ids[0],tick,prior);
                for(int t=prior.onset;t<cast.onset;t++){
                    if(t>prior.release && t<=prior.impact)PositionAllies(room,prior,t);
                    room.Advance(tick++,offset+Millis(prior,t)/1000.0);
                }
            }
            int now=cast.onset,release=-1,impact=-1,target=-1;
            var heals=new List<Change>();double flight=-1;
            room.PotionThrown+=shot=>{release=now;flight=shot.Lifetime;};
            room.PotionLanded+=shot=>{impact=now;RestoreVitals(room,cast,room.Match.LastTick);};
            room.AshkaStatus+=(src,victim,type,ability,seconds,pos)=>{if(type==lucie.Buff)target=victim;};
            Press(room,ids[0],tick,cast);
            room.Vitals.HealthRestored+=(seat,amount,other)=>heals.Add(new Change{seat=seat,tick=now,delta=amount});

            for(;now<=cast.impact+cast.afterMillis.Length;now++){
                if(release>=0 && impact<0)PositionAllies(room,cast,now);
                room.Advance(tick++,offset+Millis(cast,now)/1000.0);
            }
            var impactHeals=heals.Where(h=>h.seat==target && h.tick==impact).Select(h=>h.delta).ToArray();
            double immediate=impactHeals.Sum();
            int expected=-1;double net=0;
            if(effect!=null){
                var ally=cast.allies.Single(a=>a.entity.SequenceEqual(effect.target));
                expected=SeatFor(cast,ally);net=ally.after.Health-ally.before.Health;
                foreach(var e in effect.healthChanges.Where(e=>e.tick>cast.impact && e.tick<=effect.end && Math.Abs(e.delta-2)<.05)){
                    visiblePulses++;if(heals.Any(h=>h.seat==expected && h.tick==e.tick && Math.Abs(h.delta-e.delta)<.05))matchedPulses++;
                }
            }
            if(release==cast.release)releases++;if(impact==cast.impact)landings++;if(target==expected)recipients++;
            if(effect!=null && target==expected && Math.Abs(immediate-net)<.051)vitalsMatches++;
            var owner=cast.allies.Single(a=>SeatFor(cast,a)==0);
            if(owner.before.Energy.HasValue && owner.after.Energy.HasValue){
                knownEnergy++;
                if(Math.Abs(room.Vitals.EnergyForPeer(0)-owner.after.Energy.Value)<.01)energyMatches++;
            }
            rows.Add(new{rec.recording,cast.release,privateRelease=release,cast.impact,privateImpact=impact,cast.lifetime,flight,
                expectedSeat=expected,privateSeat=target,originalNetHealing=net,privateImpactHealing=immediate,privateInitialHeal=impactHeals.FirstOrDefault(),privateEnergy=room.Vitals.EnergyForPeer(0),originalEnergyBefore=owner.before.Energy,originalEnergyAfter=owner.after.Energy,previousPotionRelease=prior==null?(int?)null:prior.release,impactHeals,heals});
        }
        File.WriteAllText(output,codec.Serialize(new{casts=rows.Count,releases,landings,recipients,vitalsMatches,energyMatches,
            knownEnergy,refreshes,matchedPulses,visiblePulses,rows,scope="Private M2 inputs with original caster and cursor geometry, sampled ally positions and original world clocks. Unhittable allies excluded. Immediate refreshes on the observed recipient are tested by casting the preceding potion first. Pre-impact health, recovery limit and energy reconstructed. Opposing damage, other healing and subsequent throws are omitted. Later two-point health changes can also come from another source."}));
        Console.WriteLine("Potion: {0} casts, {1} exact releases, {2} landing ticks, {3} recipient sets, {4} net heals on impact, {5} energy totals, {6}/{7} visible two-point heals on the same tick.",rows.Count,releases,landings,recipients,vitalsMatches,energyMatches,matchedPulses,visiblePulses);
        if(rows.Count!=71 || releases<70 || landings<70 || recipients<70 || refreshes!=20 || vitalsMatches<59 || knownEnergy!=69 || energyMatches<66 || matchedPulses<77)
            throw new InvalidDataException("Healing Potion comparison regressed against the saved v410 match.");
    }
}
