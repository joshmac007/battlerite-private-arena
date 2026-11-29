using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplaySpring {
    public sealed class Sample {public int tick,millis;public float x,y;public double? IsUnHitable,IsTravelling,MovementSpeed,Energy,Health,IsCasting;}
    public sealed class Death {public int champion;public int[] owner,target;public Sample before,after;}
    public sealed class Effect {public int type,ability;public int[] target;}
    public sealed class Buff {public int type,start,end;public Death[] deathsAtRemoval;public Effect[] effectsAtRemoval;}
    public sealed class Cast {public int onset,release,end;public int[] owner,rites;public float[] direction,destination;public Sample[] samples;public Buff[] buffs;}
    public sealed class Recording {public string recording,map;public Cast[] cases;}
    static object CompareKillingBash(TeamArenaWorld room,GameObjectId actor,Cast cast,Buff buff,Death death,
                                     TeamArenaWorld.ElectricRules rules,int tick,double offset){
        var bash=rules.Bash.First;
        var shield=buff.effectsAtRemoval.Single(e=>e.type==rules.Shield && e.target.SequenceEqual(cast.owner));
        var expectedTargetEffects=buff.effectsAtRemoval.Where(e=>e.target.SequenceEqual(death.target)).Select(e=>e.type).OrderBy(id=>id);
        if(shield.ability!=bash.Ability || !(death.before.Health>0 && death.after.Health<=0))
            throw new InvalidDataException("Original lethal Bash attribution or health transition is missing");
        int press=cast.samples.First(p=>p.tick>cast.end && p.IsCasting==1).tick;
        var target=new Vector2(death.before.x,death.before.y);
        room.Vitals.Hit(1,tick,room.Vitals.HealthForPeer(1)-death.before.Health.Value,true,-1);
        room.Vitals.GainEnergy(1,(int)death.before.Energy.Value);
        int now=-1,killed=-1,granted=-1,consumed=-1,hit=-1;
        var targetEffects=new List<int>();
        room.Killed+=(victim,killer,type,point)=>{if(victim==1 && killer==0 && type==bash.Object)killed=now;};
        room.SwordReleased+=(seat,skill,victim,orb,image)=>{if(seat==0 && victim==1 && skill==bash)hit=now;};
        room.LeapStatusEnded+=(type,seat)=>{if(seat==0 && type==buff.type)consumed=now;};
        room.AshkaStatus+=(src,dst,type,ability,seconds,point)=>{
            if(src!=0 || ability!=bash.Ability)return;
            if(dst==0 && type==shield.type)granted=now;
            if(dst==1)targetEffects.Add(type);
        };
        foreach(var sample in cast.samples.Where(p=>p.tick>cast.end)){
            now=sample.tick;
            var position=new Vector2(sample.x,sample.y);
            room.Movement.AdvanceFlight(0,position,position,1);
            room.Movement.AdvanceFlight(1,target,target,1);
            if(now==press)room.Submit(0,tick,new NativeTrainingInput{Actor=actor,Ack=room.Match.LastTick,
                Pressed=InputFlags.Ability1,Direction=(target-position).Normalized});
            room.Advance(tick++,offset+sample.millis/1000.0);
        }
        double snapshotHealth=room.Vitals.SnapshotHealth(1);
        int snapshotEnergy=room.Vitals.SnapshotEnergy(1);
        if(hit!=buff.end || killed!=hit || consumed!=hit || granted!=hit || room.IsAlive(1) ||
           Math.Abs(snapshotHealth-death.after.Health.Value)>.100001 || snapshotEnergy!=death.after.Energy.Value ||
           !targetEffects.OrderBy(id=>id).SequenceEqual(expectedTargetEffects))
            throw new InvalidDataException(string.Format("Lethal Bash: retail {0}, hit {1}, death {2}, haste end {3}, shield {4}, target effects {5}",
                buff.end,hit,killed,consumed,granted,string.Join(",",targetEffects)));
        return new{champion="Thorn",retailHealthBefore=death.before.Health,retailHealthAfter=death.after.Health,
            privateHealthAfter=Math.Round(snapshotHealth,1),privateEnergyAfter=snapshotEnergy,retailEnergyAfter=death.after.Energy,
            press,retailImpact=buff.end,privateImpact=hit,deathTick=killed,
            casterShieldTick=granted,hasteRemovalTick=consumed,targetEffects,
            scope="Recorded caster poses and pre-hit target position supplied. Bash input starts at the first visible cast tick."};
    }
    internal static void Run(string game,string original,string output,bool vault=false){
        var json=new JavaScriptSerializer{MaxJsonLength=16000000};
        var records=json.Deserialize<Recording[]>(File.ReadAllText(original));
        var bakko=StockBakkoRules.Load(game);var electric=TeamArenaWorld.ElectricRules.Load(game);
        var rules=vault?electric.Vault:electric.Spring;
        var ids=Enumerable.Range(200,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var thorn=vault?StockThornRules.Load(game):null;
        var lethalComparisons=new List<object>();
        var rows=new List<object>();int costs=0,onsets=0,starts=0,landings=0,hasteStarts=0,flags=0,totalFlags=0,hasteAmounts=0,frozenTracks=0;
        double worstMovingTrack=0;
        foreach(var record in records)foreach(var c in record.cases)foreach(bool align in new[]{false,true}){
            var landingBuff=c.buffs.Single(b=>b.type==rules.Buff);
            if(vault && landingBuff.deathsAtRemoval==null)throw new InvalidDataException("Regenerate Shock Vault encounters with death attribution");
            var death=vault && align?landingBuff.deathsAtRemoval.SingleOrDefault(d=>d.champion==(int)ArenaChampion.Thorn &&
                d.owner!=null && d.owner.SequenceEqual(c.owner)):null;
            var picks=new[]{ArenaChampion.Freya,death==null?ArenaChampion.Bakko:ArenaChampion.Thorn,ArenaChampion.Bakko,ArenaChampion.Bakko};
            var rites=death==null?null:new[]{c.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Freya,id)).ToArray(),new int[0],new int[0],new int[0]};
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(3,2),new Vector2(18,4),new Vector2(-15,4),new Vector2(-15,-4)},
                Path.Combine(game,@"Battlerite\Maps"),record.map,new Vector2(),bakko,240,bakko.SpellRadius,0,picks,death==null?null:thorn,rites,electricRules:electric);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            double offset=tick/30.0-c.samples[0].millis/1000.0;
            var departure=c.samples.Single(p=>p.tick==c.release);
            if(vault){
                var prior=c.samples.Single(p=>p.tick==c.release-1);
                room.Vitals.GainEnergy(0,(int)prior.Energy.Value);
            }
            var origin=new Vector2(departure.x,departure.y);var dest=ReplayBlaze.Vec(c.destination);
            int press=c.onset,now=0,start=-1,end=-1,buffStart=-1;
            if(align){
                // The owner cursor was private. Reconstruct its length from the transmitted endpoint.
                for(int i=1;i<c.samples.Length && c.samples[i].tick<=c.release;i++)
                    if((departure.millis-c.samples[i-1].millis)*.001*1.5>=rules.Cast.Cast)press=c.samples[i].tick;
            }
            room.LeapStatus+=(owner,target,type,ability,ticks,seconds,point,direction)=>{
                if(type==rules.Cast.Object)start=now;
            };
            room.LeapStatusEnded+=(type,target)=>{if(type==rules.Cast.Object)end=now;};
            room.AshkaStatus+=(owner,target,type,ability,seconds,point)=>{if(type==rules.Buff)buffStart=now;};
            double maxPath=0;int positions=0;
            var track=c.samples.Where(p=>p.tick>=c.release && p.tick<=c.end).ToArray();
            bool frozen=track.All(p=>p.x==departure.x && p.y==departure.y) && (dest-origin).Length()>.1f;
            foreach(var p in c.samples){
                now=p.tick;
                if(now>c.end)break;
                if(start<0)room.Movement.AdvanceFlight(0,new Vector2(p.x,p.y),new Vector2(p.x,p.y),1);
                if(now==press)room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=vault?(align?InputFlags.Ability3:InputFlags.EXAbility1):InputFlags.Ability3,Held=vault && align?InputFlags.EX:0,
                    Direction=ReplayBlaze.Vec(c.direction).Normalized,AimLength=(dest-origin).Length(),HasAimLength=true});
                room.Advance(tick++,offset+p.millis/1000.0);
                if(align && now>=c.release && now<=c.end){
                    if(vault && now==c.release && Math.Abs(room.Vitals.EnergyForPeer(0)-departure.Energy.Value)<.01)costs++;
                    var pos=room.Movement.OriginForPeer(0);positions++;
                    maxPath=Math.Max(maxPath,(pos-new Vector2(p.x,p.y)).Length());
                    if(p.IsUnHitable.HasValue && p.IsTravelling.HasValue){
                        totalFlags++;
                        if(room.Leaps[0].Flying==(p.IsUnHitable.Value!=0) && room.Leaps[0].Flying==(p.IsTravelling.Value!=0))flags++;
                    }
                    if(now==c.end){
                        var before=track.Single(s=>s.tick==now-1);
                        double bonus=(room.SpringSpeed(0)-1)*electric.Speed;
                        if(p.MovementSpeed.HasValue && before.MovementSpeed.HasValue &&
                           Math.Abs(p.MovementSpeed.Value-before.MovementSpeed.Value-bonus)<.015)hasteAmounts++;
                    }
                }
            }
            if(death!=null)lethalComparisons.Add(CompareKillingBash(room,ids[0],c,landingBuff,death,electric,tick,offset));
            if(!align){if(start==c.release)onsets++;continue;}
            if(start==c.release)starts++;
            if(end==c.end)landings++;
            if(buffStart==c.buffs.Single(b=>b.type==rules.Buff).start)hasteStarts++;
            if(frozen)frozenTracks++;else worstMovingTrack=Math.Max(worstMovingTrack,maxPath);
            rows.Add(new{c.release,start,c.end,landing=end,buffStart,positions,frozen,maxPath});
        }
        File.WriteAllText(output,json.Serialize(new{casts=rows.Count,costs,onsets,starts,landings,hasteStarts,hasteAmounts,flags,totalFlags,frozenTracks,worstMovingTrack,rows,lethalComparisons,
            scope="Original v410 "+(vault?"Shock Vault":"Spring")+" casts, reconstructed cursor length and original world clocks. Paths start at the recorded takeoff pose. Natural input onsets graded separately from release-aligned travel."}));
        Console.WriteLine((vault?"Shock Vault":"Spring")+": {0}/{1} original-onset releases, {2} aligned, {3} exact landings, {4} exact landing buffs, {5}/{6} targetability/travel flag pairs.",onsets,rows.Count,starts,landings,hasteStarts,flags,totalFlags);
        if(vault?(rows.Count!=4 || onsets<3 || starts!=4 || landings!=4 || hasteStarts!=4 || hasteAmounts!=4 || costs!=4 || totalFlags!=64 || flags!=64 ||
            frozenTracks!=1 || worstMovingTrack>.04 || lethalComparisons.Count!=1):
           (rows.Count!=33 || onsets<31 || starts!=rows.Count || landings!=rows.Count || hasteStarts!=rows.Count ||
            hasteAmounts!=rows.Count || flags!=495 || totalFlags!=flags || frozenTracks!=1 || worstMovingTrack>.23))
            throw new InvalidDataException("Spring travel timing differs from retail");
    }
}
