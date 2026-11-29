using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayElectric {
    public sealed class Pose {
        public float x,y;
        public double? Shield,Energy;
        public Vector2 Position {get{return new Vector2(x,y);}}
    }
    public sealed class Step {public int tick;public Pose owner,target;}
    public sealed class Effect {
        public int type,start,millis;public int? reactionTick;
        public IncomingRush incomingRush;
        public int[] target;public double duration;
        public Dictionary<string,string> fields;
        public Pose afterOwner,afterTarget,beforeOwner;public Step[] travel;
    }
    public sealed class IncomingRush {public int type,ability,start,end;public int[] owner;}
    public sealed class Cast {public int start,end,startMillis,endMillis;public double serverStart;public Effect[] effects;}
    public sealed class Recording {public string recording,map;public int version;public Cast[] cases;}
    public sealed class Evidence {public Recording[] recordings;}
    sealed class Status {internal int seat,type,tick;internal double seconds;internal Vector2 endpoint;}
    static Vector2 Endpoint(string text){
        var match=Regex.Match(text,@"^\{X:(\S+) Y:(\S+)\}$");
        return new Vector2(float.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture),float.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture));
    }
    internal static void Run(string game,string original,string output){
        var codec=new JavaScriptSerializer{MaxJsonLength=32*1024*1024};
        var records=codec.Deserialize<Evidence>(File.ReadAllText(original)).recordings;
        var bakko=StockBakkoRules.Load(game);var rules=TeamArenaWorld.ElectricRules.Load(game);
        var ids=Enumerable.Range(0,6).Select(i=>new GameObjectId((uint)(200+i*2),1)).ToArray();
        var spawns=new[]{new Vector2(0,1),new Vector2(4,1),new Vector2(-8,3),new Vector2(7,-2),new Vector2(-9,-2),new Vector2(8,4)};
        var roster=new[]{ArenaChampion.Freya,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var rows=new List<object>();var endpointErrors=new List<double>();var durationErrors=new List<double>();
        int effectMatches=0,empty=0,triggered=0,early=0,missed=0,withoutPull=0;
        foreach(var record in records)foreach(var c in record.cases){
            var room=new TeamArenaWorld(new[]{1,2,1,2,1,2},ids,spawns,Path.Combine(game,@"Battlerite\Maps"),record.map,new Vector2(),
                bakko,240,bakko.SpellRadius,0,roster,electricRules:rules);
            int tick=0;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting && tick<3000)room.Advance(tick++);
            Action<InputFlags> press=key=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=new Vector2(1,0),Pressed=key}))
                    throw new InvalidDataException("Electric Shield input refused.");
            };
            var actual=new List<Status>();
            room.AshkaStatus+=(source,target,type,ability,seconds,endpoint)=>{
                if(source==0 && ability==rules.Ability)actual.Add(new Status{seat=target,type=type,tick=room.Match.LastTick,seconds=seconds,endpoint=endpoint});
            };
            press(InputFlags.Ability4);
            for(int i=0;i<10 && !room.Electric[0].Active;i++)room.Advance(tick++);
            if(!room.Electric[0].Active)throw new InvalidDataException("Guard did not start.");
            int start=room.Match.LastTick;
            var arrivals=c.effects.Where(e=>e.type==rules.Pull).OrderBy(e=>e.reactionTick??e.start).ToArray();
            var contacts=new List<object>();
            var pullTicks=new HashSet<int>(arrivals.Select(e=>e.reactionTick??e.start));
            foreach(var shieldOnly in c.effects.Where(e=>e.type==rules.Shield && !pullTicks.Contains(e.reactionTick??e.start))){
                var linked=c.effects.Where(e=>(e.reactionTick??e.start)==(shieldOnly.reactionTick??shieldOnly.start)).ToArray();
                var mark=linked.FirstOrDefault(e=>e.type==rules.Static);
                contacts.Add(new{shieldOnly.start,observedTypes=linked.Select(e=>e.type).ToArray(),
                    attacker=mark==null?null:mark.target,incomingRush=mark==null?null:mark.incomingRush,
                    unresolved="Private scenario does not yet exercise this incoming attack."});
                withoutPull++;
            }
            var attackers=new Dictionary<string,int>();
            int missedBefore=missed;
            for(int i=0;i<arrivals.Length;i++){
                var e=arrivals[i];var owner=e.afterOwner;var target=e.afterTarget;
                if(owner==null || target==null)throw new InvalidDataException("Missing original contact position.");
                double time=double.Parse(e.fields["ServerCreateTime"],CultureInfo.InvariantCulture)-c.serverStart;
                // Place the contact in its original server-time interval. The spectator may first see it on the removal frame.
                int due=start+Math.Max(0,(int)Math.Floor(time*30+.000001));
                while(tick<=due)room.Advance(tick++);
                string key=string.Join("/",e.target);int seat;
                if(!attackers.TryGetValue(key,out seat)){seat=1+attackers.Count*2;attackers.Add(key,seat);}
                room.Movement.AdvanceFlight(0,owner.Position,owner.Position,1);room.Movement.AdvanceFlight(seat,target.Position,target.Position,1);
                int begin=actual.Count;
                if(!room.Combat[seat].Combat.MeleeDenied(0)){
                    contacts.Add(new{e.start,target=e.target,secondsSinceGuard=time,millisSinceGuard=e.millis-c.startMillis,
                        guardRemovalMillis=c.endMillis,contactMillis=e.millis,missed=true});
                    missed++;
                    continue;
                }
                var reaction=actual.Skip(begin).ToArray();
                var expected=c.effects.Where(z=>(z.reactionTick??z.start)==(e.reactionTick??e.start)).Select(z=>z.type).OrderBy(id=>id);
                if(reaction.Select(s=>s.type).OrderBy(id=>id).SequenceEqual(expected) &&
                   reaction.All(s=>s.tick==due && s.seat==(s.type==rules.Shield?0:seat)))effectMatches++;
                var pull=reaction.Single(s=>s.type==rules.Pull);
                var originalEndpoint=Endpoint(e.fields["TargetPosition"]);
                double distance=(pull.endpoint-originalEndpoint).Length(),duration=Math.Abs(pull.seconds-e.duration);
                endpointErrors.Add(distance);durationErrors.Add(duration);
                var shield=c.effects.Single(z=>z.type==rules.Shield && (z.reactionTick??z.start)==(e.reactionTick??e.start));
                contacts.Add(new{e.start,target=e.target,shield=room.Electric[0].Shield,energy=room.Vitals.EnergyForPeer(0),
                    observedShield=shield.afterOwner.Shield,observedEnergy=shield.afterOwner.Energy,
                    endpointError=distance,durationError=duration,observedDuration=e.duration,privateDuration=pull.seconds});
            }
            int naturalEnd=start+(int)Math.Ceiling(30*rules.GuardTime-.000001);
            int expectedEnd=start+c.end-c.start;
            if(expectedEnd<naturalEnd && expectedEnd>=tick){
                while(tick<expectedEnd)room.Advance(tick++);
                press(InputFlags.Interrupt);early++;
            }
            while(room.Electric[0].Active && tick<=naturalEnd+1)room.Advance(tick++);
            if(room.Electric[0].Active || actual.Count!=1+(arrivals.Length-(missed-missedBefore))*4)throw new InvalidDataException("Unexpected guard effects.");
            if(c.effects.Length==0)empty++;else triggered++;
            rows.Add(new{record.recording,c.start,c.end,privateEnd=c.start+room.Match.LastTick-start,contacts});
        }
        if(endpointErrors.Count==0)throw new InvalidDataException("No Electric Shield contact evidence.");
        File.WriteAllText(output,codec.Serialize(new{originalVersion=records.First().version,privateVersion=410,casts=rows.Count,empty,triggered,earlyEndsSupplied=early,
            reactions=endpointErrors.Count+missed+withoutPull,missed,withoutPull,effectMatches,meanEndpointError=endpointErrors.Average(),maxEndpointError=endpointErrors.Max(),
            meanDurationError=durationErrors.Average(),maxDurationError=durationErrors.Max(),rows,
            scope="Original contact timing, sources and positions supplied to the private block hook. Separate native clients exercise aimed attacks. Shorter original guards are interrupted explicitly. Shield and energy totals include other abilities in the originals. Endpoint and duration errors compare the public knockback fields."}));
        Console.WriteLine("Electric Shield v{0}: {1} casts, {2} empty, {3}/{4} effect sets. Endpoint mean/max {5:F3}/{6:F3}, duration mean/max {7:F3}/{8:F3}s.",
            records.First().version,rows.Count,empty,effectMatches,endpointErrors.Count+missed+withoutPull,endpointErrors.Average(),endpointErrors.Max(),durationErrors.Average(),durationErrors.Max());
        if(effectMatches!=endpointErrors.Count+missed+withoutPull)throw new InvalidDataException("Electric Shield target/effect discrepancy. See the recorded contacts.");
    }
}
