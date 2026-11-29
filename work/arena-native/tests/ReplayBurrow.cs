using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayBurrow {
    public sealed class Sample {public int tick,ms;public float x,y;public double? MovementSpeed,IsUnHitable,IsImmaterial,Energy,Health,Shield;}
    public sealed class Target {public int champion;public Sample before,after;public int? lift,clap;}
    public sealed class SpeedReading {public int ms;public double speed;}
    public sealed class Dispel {public int type,applied;public SpeedReading[] speedBeforeDive;}
    public sealed class Cast {public int start,end;public int? recast;public double duration;public double? revisedDuration;public int[] rites,owner;public Sample[] samples;public Target[] targets;public Dispel[] dispelled;}
    public sealed class Recording {public string recording,map;public Cast[] cases;}
    static double CheckShieldSnare(TeamArenaWorld room,GameObjectId[] ids,Cast c,Dispel snare,int tick,double clock){
        // Start a fresh guard after recovery, then supply the observed contact to the normal melee counter hook.
        for(int i=0;i<270;i++)room.Advance(tick++,clock+=1.0/30);
        room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Pressed=InputFlags.Ability4});
        for(int i=0;i<10 && !room.Electric[1].Active;i++)room.Advance(tick++,clock+=1.0/30);
        if(!room.Electric[1].Active || !room.Combat[0].Combat.MeleeDenied(1))throw new InvalidDataException("Missing Freya counter");
        int dispels=0;
        room.BurrowDispelled+=(seat,type)=>{if(seat==0 && type==snare.type)dispels++;};
        var curve=snare.speedBeforeDive;double worst=0;
        for(int i=0;i<curve.Length;i++){
            if(i>0)room.Advance(tick++,clock+curve[i].ms*.001);
            double speed=room.Movement.BaseSpeedForPeer(0)*(1-room.FreyaSlow(0));
            worst=Math.Max(worst,Math.Abs(speed-curve[i].speed));
        }
        if(curve.Length!=c.start-snare.applied || worst>.025 || room.MovementImpaired(0,tick-1))
            throw new InvalidDataException("Pre-Burrow snare diverged at "+c.start+" error "+worst);
        room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability3});
        room.Advance(tick,clock+(curve.Last().ms+c.samples[1].ms-c.samples[0].ms)*.001);
        if(!room.Underground(0) || room.FreyaSlow(0)!=0 || dispels!=1)throw new InvalidDataException("Burrow snare removal");
        return worst;
    }
    // Replay the incoming bolt with the recorded aim and enemy poses before returning control to the Burrow encounter.
    static int PlayToxic(TeamArenaWorld room, GameObjectId[] ids, ArenaChampion[] picks, ReplayToxic.Cast shot,
        TeamArenaWorld.PotionRules potion, int last, double offset, ref int tick){
        int lucie=Array.IndexOf(picks,ArenaChampion.Lucie),now=shot.onset,applied=-1;
        room.AshkaStatus+=(s,t,k,a,seconds,pos)=>{if(s==lucie && t==0 && k==potion.Toxic.Debuff)applied=now;};
        var heading=new Vector2(shot.direction[0],shot.direction[1]).Normalized;
        var aimFrom=new Vector2(shot.origin[0],shot.origin[1])-heading*(float)potion.Toxic.Offset;
        room.Movement.AdvanceFlight(lucie,aimFrom,aimFrom,1);
        room.Submit(lucie,tick,new NativeTrainingInput{Actor=ids[lucie],Ack=room.Match.LastTick,
            Pressed=InputFlags.Ability1,Direction=heading});
        for(;now<=last;now++){
            foreach(var enemy in shot.enemies){
                int seat=Array.IndexOf(picks,(ArenaChampion)enemy.champion);
                int i=Math.Max(0,Math.Min(now-shot.start,enemy.path.Length-1));
                var pos=enemy.unhittable[i]==true?new Vector2(40,40):new Vector2(enemy.path[i][0],enemy.path[i][1]);
                room.Movement.AdvanceFlight(seat,pos,pos,1);
            }
            room.Advance(tick++,offset+shot.millis[now-shot.onset+1]*.001);
        }
        if(applied!=shot.end)throw new InvalidDataException("Toxic Bolt contact before Burrow at "+shot.start+": "+applied);
        return applied;
    }
    internal static void Run(string game,string original,string toxicOriginal,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=8000000};
        var bakko=StockBakkoRules.Load(game);var thorn=StockThornRules.Load(game);
        var ashka=StockAshkaRules.Load(game);var potion=TeamArenaWorld.PotionRules.Load(game);var electric=TeamArenaWorld.ElectricRules.Load(game);
        var picks=new[]{ArenaChampion.Thorn,ArenaChampion.Freya,ArenaChampion.Ashka,ArenaChampion.Lucie};
        var ids=Enumerable.Range(201,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var rows=new List<object>();
        var toxicRecords=json.Deserialize<ReplayToxic.Evidence>(File.ReadAllText(toxicOriginal)).recordings;
        int exactEnds=0,exactRecasts=0,exactTargets=0,lifts=0,exactLiftEnds=0,flagSamples=0,flagsMatched=0,
            speedSamples=0,speedsMatched=0,energies=0,damageMatches=0,toxicOverlaps=0;
        foreach(var record in json.Deserialize<Recording[]>(File.ReadAllText(original)))foreach(var c in record.cases){
            var shots=toxicRecords.Single(r=>r.recording==record.recording).shots;
            var toxin=shots.SingleOrDefault(s=>s.effects.Any(e=>e.target.SequenceEqual(c.owner) && e.applied<=c.end && c.end<e.end));
            var lucieRites=toxin==null?new int[0]:toxin.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Lucie,id)).ToArray();
            var origin=new Vector2(c.samples[0].x,c.samples[0].y);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,origin+new Vector2(15,0),origin+new Vector2(0,15),origin+new Vector2(-15,0)},
                Path.Combine(game,@"Battlerite\Maps"),record.map,new Vector2(),bakko,240,bakko.SpellRadius,0,picks,thorn,
                new[]{c.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Thorn,id)).ToArray(),new int[0],new int[0],lucieRites},
                ashkaRules:ashka,potionRules:potion,electricRules:electric);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            var first=c.samples[0];
            double offset=toxin==null?tick/30.0-first.ms*.001:(tick-1)/30.0-toxin.millis[0]*.001;
            int? toxicApplied=null;
            if(toxin!=null){
                toxicApplied=PlayToxic(room,ids,picks,toxin,potion,first.tick-1,offset,ref tick);
                toxicOverlaps++;
            }
            room.Vitals.GainEnergy(0,(int)c.samples.Single(p=>p.tick==c.end-1).Energy.Value);
            var hits=new List<int>();var liftDurations=new Dictionary<int,int>();int now=-1,began=-1,ended=-1,changed=-1;
            double duration=0,revised=0,worstSpeed=0;
            room.AshkaStatus+=(s,t,k,a,sec,pos)=>{
                if(a!=thorn.Burrow.Ability || s!=0)return;
                if(k==thorn.Burrow.Effect){began=now;duration=sec;}
                if(k==thorn.Burrow.Flying){hits.Add(t);liftDurations[t]=(int)Math.Ceiling(sec*30);}
            };
            room.BurrowShortened+=(s,seconds)=>{changed=now;revised=seconds;};
            room.BurrowEnded+=(s,reason)=>{ended=now;};
            foreach(var target in c.targets){
                int seat=Array.IndexOf(picks,(ArenaChampion)target.champion);
                var pos=new Vector2(target.before.x,target.before.y);
                room.Movement.AdvanceFlight(seat,pos,pos,1);
            }
            var damage=new List<object>();
            var targetHealth=new double[picks.Length];
            foreach(var p in c.samples){
                now=p.tick;
                // Input headings are private. Supply each source pose just before processing the snapshot.
                var prior=c.samples[Math.Max(0,now-first.tick-1)];
                var pos=new Vector2(prior.x,prior.y);room.Movement.AdvanceFlight(0,pos,pos,1);
                if(now==c.start || now==c.recast)room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability3});
                foreach(var target in c.targets.Where(t=>t.clap==now)){
                    int seat=Array.IndexOf(picks,(ArenaChampion)target.champion);
                    room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,
                        Pressed=InputFlags.Ability5,Direction=new Vector2(1,0)});
                }
                if(now==c.end)for(int i=0;i<picks.Length;i++)targetHealth[i]=room.Vitals.HealthForPeer(i);
                room.Advance(tick++,offset+p.ms*.001);
                if(now==c.end)foreach(var t in c.targets.Where(t=>t.lift.HasValue)){
                    int seat=Array.IndexOf(picks,(ArenaChampion)t.champion);
                    double privateLoss=targetHealth[seat]-room.Vitals.HealthForPeer(seat),retailLoss=(t.before.Health-t.after.Health).Value;
                    damage.Add(new{target=t.champion,retailLoss,privateLoss});
                    if(Math.Abs(privateLoss-retailLoss)<.101)damageMatches++;
                }
                if(now<c.start || now>c.end)continue;
                if(p.IsImmaterial.HasValue && p.IsUnHitable.HasValue){
                    flagSamples++;
                    if((p.IsImmaterial==1)==room.Underground(0) && (p.IsUnHitable==1)==room.Underground(0))flagsMatched++;
                }
                if(p.MovementSpeed.HasValue){
                    speedSamples++;
                    double delta=Math.Abs(room.Movement.BaseSpeedForPeer(0)*room.BurrowSpeed(0)-p.MovementSpeed.Value);
                    if(delta<.055)speedsMatched++;worstSpeed=Math.Max(worstSpeed,delta);
                }
            }
            if(began!=c.start || Math.Abs(duration-c.duration)>.001)throw new InvalidDataException("Burrow release or duration");
            if(ended==c.end)exactEnds++;
            if(changed==c.recast && Math.Abs(revised-c.revisedDuration.Value)<.016)exactRecasts++;
            var expected=c.targets.Where(t=>t.lift.HasValue).Select(t=>Array.IndexOf(picks,(ArenaChampion)t.champion)).OrderBy(i=>i).ToArray();
            if(expected.SequenceEqual(hits.OrderBy(i=>i)))exactTargets++;
            if(room.Vitals.EnergyForPeer(0)==c.samples.Single(p=>p.tick==c.end).Energy)energies++;
            foreach(var t in c.targets.Where(t=>t.lift.HasValue)){
                int seat=Array.IndexOf(picks,(ArenaChampion)t.champion);lifts++;
                if(hits.Contains(seat) && ended+liftDurations[seat]==t.lift)exactLiftEnds++;
            }
            var slowComparisons=c.dispelled.Select(s=>new{s.applied,samples=s.speedBeforeDive.Length,
                worstSpeedError=CheckShieldSnare(room,ids,c,s,tick,offset+c.samples.Last().ms*.001)}).ToArray();
            rows.Add(new{c.start,c.end,ended,c.recast,changed,revised,expected,hits,worstSpeed,toxicApplied,damage,slowComparisons});
        }
        File.WriteAllText(output,json.Serialize(new{rows,exactEnds,exactRecasts,exactTargets,lifts,exactLiftEnds,energies,damageMatches,toxicOverlaps,
            speedSamples,speedsMatched,flagSamples,flagsMatched,scope="Uses recorded clocks, pre-step poses and pre-eruption energy. The private host processes cast inputs for Burrow, overlapping Toxic Bolt and Thunderclap. Damage is measured on the eruption tick."}));
        Console.WriteLine("Burrow: {0} casts, {1} exact ends, {2} revised timers, {3} exact target sets, {4}/{5} speed and {6}/{7} targetability samples.",rows.Count,exactEnds,exactRecasts,exactTargets,speedsMatched,speedSamples,flagsMatched,flagSamples);
        if(rows.Count!=18 || exactEnds!=18 || exactRecasts!=16 || exactTargets!=18 || lifts!=11 || exactLiftEnds!=lifts ||
            energies!=18 || toxicOverlaps!=5 || flagSamples!=969 || flagsMatched!=flagSamples || speedSamples!=969 || speedsMatched!=speedSamples || damageMatches!=lifts)
            throw new InvalidDataException("Burrow encounter diverged");
    }
}
