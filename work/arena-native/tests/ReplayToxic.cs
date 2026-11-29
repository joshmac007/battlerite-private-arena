using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayToxic {
    public sealed class Pose {public double Health;public double? Shield;}
    public sealed class Enemy {public int[] actor;public int champion;public float[][] path;public bool?[] unhittable;}
    public sealed class OrbPose {public int[] actor;public float[] position;public double? health;}
    public sealed class Change {public int tick;public double delta;}
    public sealed class Effect {public int applied,end;public int[] target;public Change[] changes;public Dictionary<string,object> removal;}
    public sealed class Prelude {public int onset,release,impact;public int[] millis;public float[] origin,endpoint;}
    public sealed class Cast {
        public int start,end,onset;public int[] rites,target,millis;public float[] origin,direction;
        public Prelude selfPotion;public Enemy[] enemies;public Effect[] effects;public Pose before,after;
        public OrbPose[] orb;
    }
    public sealed class Sequence {public int onset;public int[] releases,millis;}
    public sealed class Recording {public string recording,map;public Cast[] shots;public Sequence[] cadence;}
    public sealed class Evidence {public Recording[] recordings;}
    public sealed class BarbPulse {public int tick;public double healthChange;}
    public sealed class BarbCase {public int[] owner;public BarbPulse[][] observedHealthChangesByPulse;}
    public sealed class Barbs {public string recording;public BarbCase[] cases;}
    static Vector2 XY(float[] xy){return new Vector2(xy[0],xy[1]);}
    internal static void Run(string game,string original,string originalBarbs,string output){
        var codec=new JavaScriptSerializer{MaxJsonLength=16000000};
        var evidence=codec.Deserialize<Evidence>(File.ReadAllText(original));
        var bakko=StockBakkoRules.Load(game);var lucie=TeamArenaWorld.PotionRules.Load(game);
        var ashka=StockAshkaRules.Load(game);var thorn=StockThornRules.Load(game);
        var ids=Enumerable.Range(0,4).Select(i=>new GameObjectId((uint)(220+i*2),1)).ToArray();
        int releases=0,targets=0,eligible=0,hitTicks=0,poisons=0,expires=0,natural=0,damageMatches=0,matchedPulses=0,visiblePulses=0;
        int boostedHits=0,healthWithinPrecision=0;
        int orbTrials=0,orbHits=0,orbTicks=0,orbHealthMatches=0,allTargets=0;
        var rows=new List<object>();
        foreach(var rec in evidence.recordings)foreach(var c in rec.shots){
            int[] seats={1,3};
            var picks=new[]{ArenaChampion.Lucie,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
            for(int i=0;i<c.enemies.Length;i++)picks[seats[i]]=(ArenaChampion)c.enemies[i].champion;
            var far=new[]{new Vector2(),new Vector2(26,-4),new Vector2(-26,-5),new Vector2(26,5)};
            var rites=c.rites.Where(r=>r==TeamArenaWorld.WeakeningToxic || r==TeamArenaWorld.VampiricToxic || r==TeamArenaWorld.Stimulant).ToArray();
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,far,Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),
                bakko,240,.55,0,picks,thorn,new[]{rites,new int[0],new int[0],new int[0]},ashka,potionRules:lucie);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            if(c.orb.Any(o=>o!=null)){
                while(tick<=room.Match.PhaseStartTick+600)room.Advance(tick++);
                if(room.Orb==null)throw new InvalidDataException("Center orb failed to spawn");
            }
            int potionApplied=-1;
            double offset=(tick-1)/30.0-(c.selfPotion==null?c.millis[0]:c.selfPotion.millis[0])/1000.0;
            if(c.selfPotion!=null){
                var pre=c.selfPotion;int step=pre.onset;
                room.AshkaStatus+=(src,dst,type,ability,seconds,where)=>{if(type==lucie.Buff && dst==0)potionApplied=step;};
                var from=XY(pre.origin);var end=XY(pre.endpoint);var aim=end-from;
                room.Movement.AdvanceFlight(0,from,from,1);
                room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability2,
                    Direction=aim.LengthSquared()>.000001f?aim.Normalized:new Vector2(1,0),HasAimLength=true,AimLength=aim.Length()});
                for(int i=1;i<pre.millis.Length;i++,step++){
                    if(step>pre.release)room.Movement.AdvanceFlight(0,end,end,1);
                    room.Advance(tick++,offset+pre.millis[i]/1000.0);
                }
            }
            var heading=XY(c.direction).Normalized;var pos=XY(c.origin)-heading*(float)lucie.Toxic.Offset;
            room.Movement.AdvanceFlight(0,pos,pos,1);
            int now=c.onset,release=-1,contact=-1,victim=-1,applied=-1,removed=-1;
            room.BoltCreated+=bolt=>release=now;
            bool hitOrb=false;double? orbHealth=null;
            room.BoltRemoved+=(bolt,flight)=>{
                contact=now;victim=bolt.Target??-1;hitOrb=bolt.OrbTarget!=null;
                if(hitOrb)orbHealth=bolt.OrbTarget.Health;
            };
            room.AshkaStatus+=(src,dst,type,skill,seconds,where)=>{if(type==lucie.Toxic.Debuff)applied=now;};
            room.PotionExpired+=(type,dst)=>{if(type==lucie.Toxic.Debuff)removed=now;};
            var losses=new List<Change>();
            room.Vitals.HealthLost+=(dst,t,amount)=>losses.Add(new Change{tick=now,delta=-amount});
            room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability1,Direction=heading});
            for(int i=1;i<c.millis.Length+2;i++,now++){
                if(room.Orb!=null && contact<0){
                    int index=Math.Min(c.orb.Length-1,Math.Max(0,now-c.start));
                    var orb=c.orb[index]; // Input state from the snapshot before this step.
                    room.Orb.Health=orb==null?0:orb.health??bakko.RuneHealth;
                    room.Orb.Position=orb==null || orb.position==null?new Vector2():XY(orb.position);
                }
                for(int j=0;j<c.enemies.Length;j++){
                    var enemy=c.enemies[j];int index=Math.Min(enemy.path.Length-1,Math.Max(0,now-c.start));
                    var at=enemy.unhittable[index]==true?far[seats[j]]:XY(enemy.path[index]);
                    room.Movement.AdvanceFlight(seats[j],at,at,1);
                }
                double ms=i<c.millis.Length?c.millis[i]:c.millis.Last()+34*(i-c.millis.Length+1);
                room.Advance(tick++,offset+ms/1000.0);
            }
            if(release==c.start)releases++;
            var expected=Array.FindIndex(c.enemies,e=>c.target!=null && e.actor.SequenceEqual(c.target));
            int expectedSeat=expected<0?-1:seats[expected];
            var retailOrb=c.orb.Last();
            bool expectedOrb=retailOrb!=null && c.target!=null && retailOrb.actor.SequenceEqual(c.target);
            bool matches=hitOrb==expectedOrb && victim==expectedSeat && (c.target==null || expected>=0 || expectedOrb);
            if(c.target==null || expected>=0){eligible++;if(matches)targets++;}
            if(matches)allTargets++;
            if(expectedOrb){
                orbTrials++;
                if(hitOrb)orbHits++;
                if(hitOrb && contact==c.end)orbTicks++;
                if(hitOrb && retailOrb.health.HasValue && Math.Abs(orbHealth.Value-retailOrb.health.Value)<.051)orbHealthMatches++;
            }
            if(expected>=0 && expectedSeat==victim){
                if(contact==c.end)hitTicks++;
                var hit=losses.FirstOrDefault(l=>l.tick==contact);
                if(hit!=null && c.before!=null && c.after!=null){
                    double difference=Math.Abs(hit.delta-(c.after.Health-c.before.Health));
                    if(difference<.051)damageMatches++;
                    if(difference<.101){healthWithinPrecision++;if(c.selfPotion!=null && potionApplied==c.selfPotion.impact)boostedHits++;}
                }
            }
            foreach(var effect in c.effects){
                if(applied==effect.applied && victim==expectedSeat)poisons++;
                if(effect.removal.ContainsKey("-1711836732")){natural++;if(removed==effect.end)expires++;}
                foreach(var e in effect.changes.Where(e=>e.tick>effect.applied && Math.Abs(e.delta+lucie.Toxic.PulseDamage)<.051)){
                    visiblePulses++;if(losses.Any(l=>l.tick==e.tick && Math.Abs(l.delta-e.delta)<.051))matchedPulses++;
                }
            }
            rows.Add(new{rec.recording,c.start,release,c.end,contact,c.target,expectedSeat,privateSeat=victim,expectedOrb,hitOrb,orbHealth,applied,removed,potionApplied,losses});
        }
        var positions=new[]{new Vector2(-2,1),new Vector2(1,1),new Vector2(-18,-4),new Vector2(17,4)};
        Func<TeamArenaWorld> create=()=>new TeamArenaWorld(new[]{1,2,1,2},ids,positions,Path.Combine(game,@"Battlerite\Maps"),evidence.recordings[0].map,
            new Vector2(),bakko,240,.55,0,new[]{ArenaChampion.Lucie,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},
            equippedRites:new[]{new[]{TeamArenaWorld.VampiricToxic},new int[0],new int[0],new int[0]},potionRules:lucie);
        var cadence=new List<object>();int cadenceExact=0,cadenceTotal=0;
        foreach(var rec in evidence.recordings)foreach(var seq in rec.cadence){
            var room=create();int t=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(t++);
            int now=seq.onset;var actual=new List<int>();
            room.BoltCreated+=b=>actual.Add(now);
            double offset=(t-1)/30.0-seq.millis[0]/1000.0;
            for(int i=1;i<seq.millis.Length;i++,now++){
                room.Submit(0,t,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=new Vector2(0,1),Held=InputFlags.Ability1});
                room.Advance(t++,offset+seq.millis[i]/1000.0);
            }
            cadenceExact+=seq.releases.Intersect(actual).Count();cadenceTotal+=seq.releases.Length;
            cadence.Add(new{rec.recording,seq.releases,actual});
        }
        var trial=create();int trialTick=0;while(trial.Match.Phase!=ArenaMatchPhase.Fighting)trial.Advance(trialTick++);
        Action<int,InputFlags,float> press=(seat,key,x)=>trial.Submit(seat,trialTick,new NativeTrainingInput{Actor=ids[seat],
            Ack=trial.Match.LastTick,Pressed=key,Direction=new Vector2(x,0)});
        trial.Vitals.Hit(0,trialTick,20,false,-1);double hp=trial.Vitals.HealthForPeer(0);
        press(0,InputFlags.Ability1,1);
        for(int i=0;i<210;i++)trial.Advance(trialTick++);
        double vampiric=trial.Vitals.HealthForPeer(0)-hp;int reflectedBy=-1,poisonOwner=-1,poisonTarget=-1;
        trial.BoltReflected+=(bolt,reflect,seconds)=>reflectedBy=reflect.Peer;
        trial.AshkaStatus+=(src,dst,type,ability,seconds,pos)=>{if(type==lucie.Toxic.Debuff){poisonOwner=src;poisonTarget=dst;}};
        press(1,InputFlags.Ability4,-1);press(0,InputFlags.Ability1,1);
        for(int i=0;i<40;i++)trial.Advance(trialTick++);
        if(vampiric!=9 || reflectedBy!=1 || poisonOwner!=1 || poisonTarget!=0)throw new InvalidDataException("Vampiric healing or reflected Toxic Bolt credit");
        var cross=new TeamArenaWorld(new[]{1,2,1,2},ids,positions,Path.Combine(game,@"Battlerite\Maps"),evidence.recordings[0].map,
            new Vector2(),bakko,240,.55,0,new[]{ArenaChampion.Lucie,ArenaChampion.Thorn,ArenaChampion.Bakko,ArenaChampion.Bakko},
            thorn,new[]{new[]{TeamArenaWorld.WeakeningToxic},new int[0],new int[0],new int[0]},potionRules:lucie);
        int crossTick=0;while(cross.Match.Phase!=ArenaMatchPhase.Fighting)cross.Advance(crossTick++);
        var barbLosses=new List<double>();cross.Vitals.HealthLost+=(seat,t,amount)=>{if(seat==0)barbLosses.Add(amount);};
        cross.Submit(0,crossTick,new NativeTrainingInput{Actor=ids[0],Ack=cross.Match.LastTick,Pressed=InputFlags.Ability1,Direction=new Vector2(1,0)});
        for(int i=0;i<22;i++)cross.Advance(crossTick++);
        cross.Submit(1,crossTick,new NativeTrainingInput{Actor=ids[1],Ack=cross.Match.LastTick,Pressed=InputFlags.Ability2,Direction=new Vector2(-1,0)});
        for(int i=0;i<185;i++)cross.Advance(crossTick++);
        var pulseLosses=barbLosses.Where(n=>n>0 && n<2).ToArray();
        if(pulseLosses.Length!=4 || pulseLosses.Any(n=>Math.Abs(n-1.35)>.00001))throw new InvalidDataException("Weakening Toxic on Thorn's Barbs: "+string.Join(", ",barbLosses));
        var barbs=codec.Deserialize<Barbs>(File.ReadAllText(originalBarbs));
        var toxicHits=evidence.recordings.Single(rec=>rec.recording==barbs.recording).shots;
        var originalPulses=(from c in barbs.cases from group_ in c.observedHealthChangesByPulse
            where group_.Length==1 let pulse=group_[0]
            where toxicHits.Any(s=>s.target!=null && s.target.SequenceEqual(c.owner) && s.rites.Contains(TeamArenaWorld.WeakeningToxic)
                && s.effects.Any(e=>e.applied<pulse.tick && pulse.tick<e.end))
            select new{pulse.tick,pulse.healthChange,consistent=Math.Abs(pulse.healthChange+pulseLosses[0])<.101}).ToArray();
        File.WriteAllText(output,codec.Serialize(new{shots=rows.Count,releases,targets,eligible,hitTicks,poisons,natural,expires,damageMatches,
            cadence,cadenceTotal,cadenceExact,controlled=new{vampiric,reflectedBy,poisonOwner,poisonTarget,weakenedBarbs=pulseLosses,originalPulses},
            visiblePulses,matchedPulses,boostedHits,healthWithinPrecision,orbTrials,orbHits,orbTicks,orbHealthMatches,allTargets,rows,scope="One private cast at a time on original clocks, with recorded projectile launch, enemy movement and center orb state before contact. Omitted orb position and health fields retain their spawn defaults until updated. Recorded unhittable actors excluded. Lucie casts a preceding Healing Potion when its self-buff is active at contact. Existing shields, cleanses and subsequent casts are omitted. Health deltas can contain other effects."}));
        Console.WriteLine("Toxic Bolt: {0} shots, {1} release ticks, {2}/{3} champion-or-miss results, {4} exact hit ticks, {5} matching debuff starts, {6}/{7} natural expiry ticks, {8} direct health deltas, {9}/{10} visible three-point pulses.",rows.Count,releases,targets,eligible,hitTicks,poisons,expires,natural,damageMatches,matchedPulses,visiblePulses);
        if(rows.Count!=103 || eligible!=98 || releases!=103 || targets<97 || hitTicks<33 || boostedHits<8 || matchedPulses<38 || expires<19 ||
           orbTrials!=5 || orbTicks!=5 || orbHealthMatches!=5 || allTargets<102 || cadenceExact<61 || cadenceTotal!=64 || healthWithinPrecision<32)
            throw new InvalidDataException("Toxic Bolt encounter regression");
    }
}
