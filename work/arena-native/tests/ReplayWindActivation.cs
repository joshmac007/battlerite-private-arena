using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayWindActivation {
    public sealed class Cast {
        public int start;public int? release,clear,priorMillis;
        public double? startingEnergy,energyBefore,energyAfter;
        public int[][] clock;
    }
    public sealed class Recording {public string map,recording;public int gameplayVersion;public Cast[] casts;}
    public sealed class Evidence {public Recording[] recordings;}
    internal static void Run(string game,string source,string output){
        var json=new JavaScriptSerializer();var data=json.Deserialize<Evidence>(File.ReadAllText(source));
        var sword=TeamArenaWorld.SwordRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var rows=new List<object>();int paid=0,interrupted=0,exactRelease=0,exactRecovery=0;
        foreach(var recording in data.recordings)foreach(var c in recording.casts){
            if(!c.clear.HasValue || !c.startingEnergy.HasValue)throw new InvalidDataException("Insufficient original cast evidence");
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-4,2),new Vector2(4,2),new Vector2(-8,0),new Vector2(8,0)},
                Path.Combine(game,@"Battlerite\Maps"),recording.map,new Vector2(),bakko,240,.55,0,
                new[]{ArenaChampion.Raigon,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},swordRules:sword);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting && tick<3000)room.Advance(tick++);
            if(room.Match.Phase!=ArenaMatchPhase.Fighting)throw new InvalidDataException("Room failed to enter combat");
            room.Vitals.GainEnergy(0,Convert.ToInt32(c.startingEnergy.Value));
            var times=c.clock.ToDictionary(p=>p[0],p=>p[1]);
            int previous=times[c.start]-34;
            if(c.priorMillis.HasValue && times[c.start]-c.priorMillis.Value<=40)previous=c.priorMillis.Value;
            double baseline=(tick-1)/30.0;
            Action<InputFlags> press=key=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=key}))
                    throw new InvalidDataException("Input refused");
            };
            press(InputFlags.EXAbility1);
            int? released=null,clear=null;
            for(int original=c.start;original<=c.clear.Value+5;original++){
                if(!c.release.HasValue && original==c.clear)press(InputFlags.Interrupt);
                int ms;
                if(!times.TryGetValue(original,out ms)){
                    var before=c.clock.Last(p=>p[0]<original);
                    var after=c.clock.FirstOrDefault(p=>p[0]>original);
                    ms=after==null?before[1]+(int)Math.Round((original-before[0])*1000/30.0):
                        before[1]+(int)Math.Round((original-before[0])*(after[1]-before[1])/(double)(after[0]-before[0]));
                }
                double now=baseline+(ms-previous)/1000.0;
                room.Advance(tick++,now);
                var state=room.Swords[0];
                if(!released.HasValue && state.Heavenly.Charges>0)released=original;
                if(!clear.HasValue && !state.Winding && now+1e-7>=state.PostUntil)clear=original;
            }
            double remaining=room.Vitals.EnergyForPeer(0);
            if(c.release.HasValue){
                if(room.Swords[0].Heavenly.Charges!=2 || Math.Abs(remaining-c.energyAfter.Value)>.001)
                    throw new InvalidDataException("Energy or charge mismatch at "+c.start);
                paid++;
                if(released==c.release)exactRelease++;
                if(clear-released==c.clear-c.release)exactRecovery++;
            }else{
                if(released.HasValue || remaining!=c.startingEnergy || clear!=c.clear)throw new InvalidDataException("Interrupted EX still released");
                interrupted++;
            }
            rows.Add(new{recording.recording,recording.gameplayVersion,c.start,retailRelease=c.release,privateRelease=released,
                retailClear=c.clear,privateClear=clear,energyAfter=remaining,charges=room.Swords[0].Heavenly.Charges});
        }
        File.WriteAllText(output,json.Serialize(new{privateVersion=410,paid,interrupted,exactRelease,exactRecovery,rows,
            scope="Public windups replayed with original energy and world times, an explicit interrupt at the observed end of each cancelled cast, and an otherwise idle room. The recording does not identify what caused the interruptions."}));
        Console.WriteLine("{0} paid activations, {1} cancellations, {2} exact release ticks, {3} exact recovery durations.",paid,interrupted,exactRelease,exactRecovery);
        if(paid<17 || interrupted<2 || exactRelease<13 || exactRecovery<16)
            throw new InvalidDataException("Original EX activation comparison regressed");
    }
}
