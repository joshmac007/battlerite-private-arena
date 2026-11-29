using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayIceLance {
    public sealed class Sample {public int tick,ms;public double factor;public double? speed;}
    public sealed class Contact {public int tick,ability;public int[] target;}
    public sealed class Status {
        public int start,end,endMillis,source;public int[] target;public Sample[] samples;public double? speedBefore;
    }
    public sealed class Cast {
        public int onset,release,cooldownPrelude;
        public int[] castClocks,recoveryClocks;
        public double[] windupBar,recoveryBar;
    }
    public sealed class Evidence {public string map;public Cast[] casts;public Status[] statuses;public Contact[] contacts;}

    internal static void CompareCastBars(string game,string path,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=16000000};
        var evidence=json.Deserialize<Evidence>(File.ReadAllText(path));
        var frost=TeamArenaWorld.FrostBoltRules.Load(game);
        var bakko=StockBakkoRules.Load(game);
        var ids=Enumerable.Range(201,4).Select(v=>new GameObjectId((uint)v,1)).ToArray();
        var positions=new[]{new Vector2(-3,4),new Vector2(2,-4),new Vector2(-2,4),new Vector2(3,-4)};
        var roster=new[]{ArenaChampion.Alysia,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var rows=new List<object>();
        int releases=0,barFrames=0,exactBarFrames=0,recoveries=0,withinOneTick=0;
        foreach(var s in evidence.casts){
            if(s.castClocks.Length!=s.windupBar.Length+1 || s.recoveryClocks.Length!=s.recoveryBar.Length+1)
                throw new InvalidDataException("Incomplete retail cast bar");
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,positions,Path.Combine(game,@"Battlerite\Maps"),evidence.map,
                new Vector2(),bakko,240,.6,0,roster,frostRules:frost);
            int tick=0;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,
                Pressed=InputFlags.Ability2,Direction=new Vector2(1,0)});
            var cast=room.Frost[0];
            double before=(tick-1)/30.0,absoluteError=0;
            int releaseStep=-1,firstDifference=-1,exact=0;
            for(int i=0;i<s.castClocks.Length+2;i++){
                int last=s.castClocks.Length-1;
                double age=(s.castClocks[Math.Min(last,i)]-s.cooldownPrelude+Math.Max(0,i-last)*34)*.001;
                room.Advance(tick++,before+age);
                if(!cast.Winding && releaseStep<0)releaseStep=i;
                if(i<s.windupBar.Length){
                    double error=cast.Winding?Math.Abs(cast.DisplayElapsed-s.windupBar[i]):Math.Abs(s.windupBar[i]);
                    absoluteError+=error;
                    if(cast.Winding && error<.000001)exact++;
                    else if(firstDifference<0)firstDifference=s.onset+i;
                }
                if(releaseStep>=0)break;
            }
            if(releaseStep<0 || cast.Ability!=frost.Lance)throw new InvalidDataException("Missing Ice Lance release");
            // A premature release leaves any remaining original windup samples unmatched.
            for(int i=releaseStep+1;i<s.windupBar.Length;i++)absoluteError+=s.windupBar[i];
            int offset=releaseStep-s.windupBar.Length;
            if(offset==0)releases++;
            if(Math.Abs(offset)<=1)withinOneTick++;
            bool recovery=true;
            for(int i=0;i<s.recoveryClocks.Length;i++){
                if(i>0)room.Advance(tick++,cast.Release+(s.recoveryClocks[i]-s.recoveryClocks[0])*.001);
                bool expected=i<s.recoveryBar.Length;
                if(cast.Recovering!=expected || expected && Math.Abs(cast.DisplayElapsed-s.recoveryBar[i])>.000001)
                    recovery=false;
            }
            if(recovery)recoveries++;
            exactBarFrames+=exact;barFrames+=s.windupBar.Length;
            rows.Add(new{s.onset,s.release,releaseOffset=offset,windupFrames=s.windupBar.Length,exact,firstBarDifference=firstDifference,
                meanAbsoluteWindupError=absoluteError/s.windupBar.Length,recoveryMatched=recovery});
        }
        File.WriteAllText(output,json.Serialize(new{cases=rows.Count,releases,withinOneTick,barFrames,exactBarFrames,recoveries,rows,
            scope="All public Ice Lance casts in the original v410 match. Submit at first observed cast tick and compare every visible windup sample. Recovery is aligned separately at projectile release and includes the first tick out of recovery. Owner button timing is unavailable."}));
        Console.WriteLine("Ice Lance cast clock: {0}/{1} releases, {2}/{3} windup values, {4}/{1} recoveries",releases,rows.Count,exactBarFrames,barFrames,recoveries);
        if(rows.Count!=63 || withinOneTick!=63 || releases<38 || barFrames!=1164 || exactBarFrames<778 || recoveries!=63)
            throw new InvalidDataException("Ice Lance cast clock regression");
    }
    internal static void Run(string game,string path,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=12000000};
        var evidence=json.Deserialize<Evidence>(File.ReadAllText(path));var r=TeamArenaWorld.FrostBoltRules.Load(game);
        var rows=new List<object>();int matched=0,exactEnds=0,sampleCount=0,strengthMatches=0;
        foreach(var s in evidence.statuses.Where(s=>s.source==r.Lance)){
            var state=new TeamArenaWorld.ChillState();
            var hits=evidence.contacts.Where(c=>c.target.SequenceEqual(s.target) && s.start<=c.tick && c.tick<s.end).ToLookup(c=>c.tick);
            double maxError=0,maxSpeedError=0;int firstDivergence=-1,firstExpired=-1;
            foreach(var p in s.samples){
                double clock=p.ms*.001;
                if(p.tick!=s.start)state.Advance(r,clock);
                foreach(var c in hits[p.tick])state.Add(clock,c.ability==r.Lance?r.LanceFrost:r.BoltFrost);
                double error=Math.Abs(state.Factor-p.factor);
                maxError=Math.Max(error,maxError);if(error>.001 && firstDivergence<0)firstDivergence=p.tick;
                if(state.Factor<.000001 && firstExpired<0)firstExpired=p.tick;
                if(s.speedBefore.HasValue && p.speed.HasValue)
                    maxSpeedError=Math.Max(maxSpeedError,Math.Abs(p.speed.Value-s.speedBefore.Value*(1-r.MaxSlow*r.SlowCurve.At(state.Factor))));
                sampleCount++;
            }
            state.Advance(r,s.endMillis*.001);
            bool exactEnd=firstExpired<0 && state.Factor<.000001;
            if(exactEnd)exactEnds++;if(maxError<=.001)strengthMatches++;if(maxError<=.001 && exactEnd)matched++;
            rows.Add(new{s.start,s.end,samples=s.samples.Length,recordedBoltContacts=hits.Sum(g=>g.Count()),maxError,firstDivergence,exactEnd,maxSpeedError});
        }
        File.WriteAllText(output,json.Serialize(new{cases=rows.Count,matched,exactEnds,sampleCount,rows,
            scope="Every original Ice Lance-created Chill. The private decay and stacking code runs on recorded world clocks with observed lance and bolt contacts. Speed errors include other movement effects on the target."}));
        Console.WriteLine("Ice Lance Chill: {0}/{1} complete strength traces and expiry ticks, {2} sampled frames",matched,rows.Count,sampleCount);
        if(rows.Count!=27 || strengthMatches!=27 || matched<26 || sampleCount!=1712)
            throw new InvalidDataException("Incomplete Ice Lance status comparison");
    }
}
