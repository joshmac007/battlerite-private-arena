using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplaySwordSlash
{
    public sealed class State {public double? Health,Shield,MaxRecoveryHealth,Rage,Energy;}
    public sealed class Status {public int start,end;public int[] entity,owner;}
    public sealed class Target {public float[] position;public State before,after;public Status[] hearts,cardShields;public bool countered;}
    public sealed class Cast {
        public int release,ability,windupTicks;
        public int[] targetTypes,owner;
        public float[] origin,aim;
        public double[] castElapsed;
        public int? postClear;
        public Target[] targets;
        public Status[] weakens;
        public State ownerBefore,ownerAfter;
    }
    public sealed class Recording {
        public string recording,map;public Cast[] cases;public int firstFrame;public int[] worldMillis;
        public double Clock(int t){return worldMillis[t-firstFrame]/1000.0;}
    }
    public sealed class Evidence {public Recording[] recordings;}
    static Vector2 XY(float[] p){return new Vector2(p[0],p[1]);}
    static object CompareCadence(Recording[] recordings,string game,StockBakkoRules bakko,TeamArenaWorld.SwordRules sword,GameObjectId[] ids,TeamArenaWorld.SunriseRules sirius=null,TeamArenaWorld.ElectricRules electric=null,bool includeMace=false){
        var champion=electric!=null?ArenaChampion.Freya:sirius==null?ArenaChampion.Raigon:ArenaChampion.Sirius;
        var rows=new List<object>();int inputs=0,releases=0,exactChoice=0,exactWindup=0,joint=0;
        int postChecks=0,exactPost=0,samples=0,withinHundredth=0;double maxError=0;
        int maceInputs=0,maceMatched=0;
        foreach(var recording in recordings)foreach(var owner in recording.cases.GroupBy(c=>new{actor=c.owner[0],generation=c.owner[1]})){
            var casts=owner.OrderBy(c=>c.release).ToArray();
            TeamArenaWorld room=null;int tick=0,offset=0,fired=-1,selected=0;
            double clockOffset=0;
            Action step=()=>{room.Advance(tick,recording.Clock(tick+offset)+clockOffset);tick++;};
            for(int i=0;i<casts.Length;i++){
                var c=casts[i];int start=c.release-c.windupTicks;
                if(c.windupTicks<=0)continue;
                // A gap longer than the chain reset and recovery permits a fresh idle room.
                double idle=sirius==null?sword.Reset+sword.First.Post:8+sword.First.Post;
                if(electric!=null)idle=Math.Max(sword.Reset,sword.SecondReset)+sword.Second.Post;
                if(includeMace)idle=Math.Max(idle,electric.Mace.Cooldown);
                if(room==null || recording.Clock(start-1)-recording.Clock(casts[i-1].release)>idle){
                    room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-4,2),new Vector2(17,4),new Vector2(15,-5),new Vector2(17,-5)},
                        Path.Combine(game,@"Battlerite\Maps"),recording.map,new Vector2(),bakko,240,.55,0,
                        new[]{champion,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},swordRules:champion==ArenaChampion.Raigon?sword:null,sunriseRules:sirius,electricRules:electric);
                    tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting && tick<3000)room.Advance(tick++);
                    offset=start-tick;
                    clockOffset=(tick-1)/30.0-recording.Clock(start-1);
                    room.SwordReleased+=(source,skill,target,orb,image)=>{fired=room.Match.LastTick+offset;selected=skill.Ability;};
                    if(includeMace)room.BoltCreated+=shot=>{fired=room.Match.LastTick+offset;selected=shot.Ability;};
                }
                while(tick+offset<start)step();
                if(tick+offset!=start)throw new InvalidDataException("Overlapping input windows at "+start);
                fired=-1;selected=0;
                bool mace=includeMace && c.ability==electric.Mace.Cast.Ability;
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=mace?InputFlags.Ability2:InputFlags.Ability1,Direction=new Vector2(-1,0)}))
                    throw new InvalidDataException("Cadence input refused at "+start);
                int until=i+1==casts.Length?c.release+16:Math.Min(c.release+16,casts[i+1].release-casts[i+1].windupTicks);
                int? clear=null;double castError=0;int localSamples=0;
                while(tick+offset<until){
                    int original=tick+offset;step();var state=room.Swords[0];
                    if(state.Winding && original-start<c.castElapsed.Length){
                        double error=Math.Abs(c.castElapsed[original-start]-Math.Round(state.Elapsed(state.PriorStep),2));
                        if(error<.010001)withinHundredth++;
                        samples++;localSamples++;castError=Math.Max(castError,error);
                    }
                    if(fired>=0 && !clear.HasValue && state.PriorStep>=state.PostUntil)clear=original;
                }
                maxError=Math.Max(maxError,castError);
                if(c.postClear.HasValue && c.postClear<until){postChecks++;if(clear==c.postClear)exactPost++;}
                inputs++;if(fired>=0)releases++;if(selected==c.ability)exactChoice++;
                if(fired==c.release)exactWindup++;if(fired==c.release && selected==c.ability)joint++;
                if(mace){maceInputs++;if(fired==c.release && selected==c.ability)maceMatched++;}
                rows.Add(new{recording.recording,c.owner,start,originalRelease=c.release,privateRelease=fired<0?(int?)null:fired,
                    originalAbility=c.ability,privateAbility=fired<0?(int?)null:selected,
                    c.postClear,privatePostClear=clear,castClockSamples=localSamples,maxCastElapsedError=castError});
            }
        }
        if(champion==ArenaChampion.Raigon && (inputs<194 || releases<194 || exactChoice<172 || exactWindup<173 || joint<156 || withinHundredth<1566))
            throw new InvalidDataException("Recorded Sword Slash sequence regressed");
        if(sirius!=null && (inputs<317 || releases<317 || exactChoice<266 || exactWindup<303 || joint<260 || exactPost<270))
            throw new InvalidDataException("Recorded Crescent Strike sequence regressed");
        if(electric!=null && !includeMace && (inputs<187 || joint!=inputs || exactPost<176))
            throw new InvalidDataException("Recorded Bash combo regressed");
        if(includeMace && (maceInputs<36 || maceMatched!=maceInputs || joint!=inputs))
            throw new InvalidDataException("Recorded Bash and Storm Mace sequence regressed");
        Console.WriteLine("{0}: {1}/{2} exact release ticks, {3} exact variants and {4} matched both. {5}/{6} matched recovery clear.",
            champion,exactWindup,inputs,exactChoice,joint,exactPost,postChecks);
        if(includeMace)Console.WriteLine("Storm Mace with Bash history: {0}/{1} matching launches.",maceMatched,maceInputs);
        return new{inputs,releases,exactChoice,exactWindup,joint,maceInputs,maceMatched,postChecks,exactPost,samples,withinHundredth,maxError,rows,
            scope="One private button press at each included cast start, advanced on recorded world timestamps. Public elapsed clocks are comparison outputs. Consecutive releases use the same evolving combo. Long idle gaps reset the room. Targets, other abilities and unobserved interrupted inputs are omitted."};
    }
    internal static void Bash(string game,string source,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};var originals=json.Deserialize<Evidence>(File.ReadAllText(source));
        var electric=TeamArenaWorld.ElectricRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var cadence=CompareCadence(originals.recordings,game,bakko,electric.Bash,ids,electric:electric);
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,cadence}));
    }
    internal static void BashAndMace(string game,string bashFile,string maceFile,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
        var originals=json.Deserialize<Evidence>(File.ReadAllText(bashFile));
        var maces=json.Deserialize<ReplayMace.Evidence>(File.ReadAllText(maceFile));
        var electric=TeamArenaWorld.ElectricRules.Load(game);var bakko=StockBakkoRules.Load(game);
        foreach(var record in originals.recordings){
            var mace=maces.recordings.Single(r=>r.recording==record.recording);
            var throws=mace.shots.Select(s=>new Cast{release=s.start,owner=s.owner,ability=electric.Mace.Cast.Ability,
                castElapsed=s.elapsed,windupTicks=s.windup});
            record.cases=record.cases.Concat(throws).ToArray();
        }
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var cadence=CompareCadence(originals.recordings,game,bakko,electric.Bash,ids,electric:electric,includeMace:true);
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,cadence}));
    }
    internal static void Crescent(string game,string source,string output){
        var json=new JavaScriptSerializer();var originals=json.Deserialize<Evidence>(File.ReadAllText(source));
        var sirius=TeamArenaWorld.SunriseRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var cadence=CompareCadence(originals.recordings,game,bakko,sirius.Crescent,ids,sirius);
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,cadence}));
    }
    internal static void Run(string game,string source,string output){
        var json=new JavaScriptSerializer();var originals=json.Deserialize<Evidence>(File.ReadAllText(source));
        var sword=TeamArenaWorld.SwordRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var mirror=TeamArenaWorld.MirrorRules.Load(game);var sirius=TeamArenaWorld.SunriseRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var outcomes=new List<object>();int contacts=0,total=0,exactHealth=0,exactTiming=0;
        foreach(var recording in originals.recordings)foreach(var c in recording.cases){
            if(c.targetTypes.Length!=1 || c.targetTypes[0]!=(int)ArenaChampion.Sirius && c.targetTypes[0]!=(int)ArenaChampion.Zander)continue;
            var target=c.targets.Single();var start=XY(c.origin);var position=XY(target.position);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{start,position,new Vector2(20,6),new Vector2(20,-6)},
                Path.Combine(game,@"Battlerite\Maps"),recording.map,new Vector2(),bakko,240,.55,0,
                new[]{ArenaChampion.Raigon,(ArenaChampion)c.targetTypes[0],ArenaChampion.Bakko,ArenaChampion.Zander},
                mirrorRules:mirror,sunriseRules:sirius,swordRules:sword,
                equippedRites:new[]{null,null,null,target.cardShields.Length>0?new[]{TeamArenaWorld.ShowdownRite}:null});
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting && tick<3000)room.Advance(tick++);
            if(room.Match.Phase!=ArenaMatchPhase.Fighting)throw new InvalidDataException("Fight did not start");
            var aim=XY(c.aim).Normalized;
            Action<int,Vector2> place=(seat,pos)=>room.Movement.AdvanceFlight(seat,pos,pos,1);
            Action<int,InputFlags,Vector2> input=(seat,key,dir)=>{
                if(!room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Direction=dir,Pressed=key}))
                    throw new InvalidDataException("Status input refused");
            };
            bool hearts=target.hearts.Length>0,weak=c.weakens.Length>0,fortified=false,weakened=false;
            room.AshkaStatus+=(s,t,kind,ability,duration,pos)=>{
                if(s==3 && t==1 && kind==mirror.Cards.Hearts)fortified=true;
                if(s==1 && t==0 && kind==sirius.Crescent.Weaken)weakened=true;
            };
            place(0,new Vector2(2,0));place(1,new Vector2());place(3,new Vector2(0,2.5f));
            if(weak)input(1,InputFlags.Ability1,new Vector2(1,0));
            if(hearts)input(3,InputFlags.Ability1,new Vector2(0,-1));
            for(int i=0;i<24;i++)room.Advance(tick++);
            if(hearts!=fortified || weak!=weakened)throw new InvalidDataException("Missing retail status at "+c.release);
            var before=target.before;
            double incoming=fortified?1-mirror.Cards.Fortify:1;
            room.Vitals.PeriodicHit(1,tick,(room.Vitals.MaxHealthForPeer(1)-before.MaxRecoveryHealth.Value)/incoming,-1,true);
            room.Vitals.PeriodicHit(1,tick,(before.MaxRecoveryHealth.Value-before.Health.Value)/incoming,-1);
            if(target.cardShields.Length>0){
                place(3,new Vector2(0,3));
                if(!room.Submit(3,tick,new NativeTrainingInput{Actor=ids[3],Ack=room.Match.LastTick,Direction=new Vector2(0,-1),
                    HasAimLength=true,AimLength=3,Pressed=InputFlags.Ability4}))throw new InvalidDataException("Showdown Portal input refused");
                int limit=tick+65;while(tick<limit && !room.InPortal(1))room.Advance(tick++);
                if(!room.InPortal(1))throw new InvalidDataException("Sirius never entered the portal");
                if(!room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Direction=new Vector2(1,0),
                    HasAimLength=true,AimLength=3}))throw new InvalidDataException("Sirius exit aim refused");
                while(tick<limit && room.InPortal(1))room.Advance(tick++);
                if(room.PortalShield(1)!=mirror.Portal.ShieldValue)throw new InvalidDataException("Showdown missing on exit");
            }
            place(3,new Vector2(-19,6));
            place(1,new Vector2(-16,-6));
            Action<Vector2> press=dir=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=dir,Pressed=InputFlags.Ability1}))
                    throw new InvalidDataException("M1 input refused");
            };
            if(c.ability==sword.Second.Ability){
                press(-aim);room.Advance(tick++);
                while(room.Swords[0].Winding || (tick-1)/30.0+.000001<room.Swords[0].PostUntil)room.Advance(tick++);
                var prior=recording.cases.LastOrDefault(p=>p.release<c.release && p.owner.SequenceEqual(c.owner));
                int gap=prior==null?30:c.release-c.windupTicks-prior.release;
                // Keep the expected second swing primed. Preserve the original spacing
                // for short chains and allow a fresh windup after a longer idle period.
                while((tick/30.0-room.Swords[0].ReleasedAt)*30+.000001<Math.Min(15,gap))room.Advance(tick++);
            }
            room.Movement.AdvanceFlight(0,start,start,1);room.Movement.AdvanceFlight(1,position,position,1);
            if(Math.Abs(room.Vitals.HealthForPeer(1)-before.Health.Value)>.001 || Math.Abs(room.Vitals.RecoveryForPeer(1)-before.MaxRecoveryHealth.Value)>.001)
                throw new InvalidDataException("Starting vitals diverged at "+c.release);
            room.Swords[0].Rage=(int)(c.ownerBefore.Rage??0);
            room.Vitals.GainEnergy(0,(int)(c.ownerBefore.Energy??0));
            int victim=-1,impact=-1,used=0;
            if(target.countered)input(1,InputFlags.Ability4,-aim);
            room.SwordReleased+=(owner,skill,hit,orb,image)=>{if(owner==0){impact=room.Match.LastTick;victim=hit;used=skill.Ability;}};
            double shieldBefore=room.PortalShield(1);
            int onset=tick;press(aim);
            while(tick<=onset+15 && impact<0)room.Advance(tick++);
            if(impact<0 || used!=c.ability)throw new InvalidDataException("Missing or wrong slash at "+c.release);
            total++;
            if(victim==1)contacts++;
            double hp=room.Vitals.HealthForPeer(1);int windup=impact-onset;
            if(Math.Abs(hp-target.after.Health.Value)<.051)exactHealth++;
            if(windup==c.windupTicks)exactTiming++;
            if(target.cardShields.Length>0 && (Math.Abs(shieldBefore-before.Shield.Value)>.051 || Math.Abs(room.PortalShield(1)-target.after.Shield.Value)>.051))throw new InvalidDataException("Showdown absorption diverged at "+c.release);
            outcomes.Add(new{recording.recording,c.release,c.ability,c.targetTypes,fortified,weakened,originalCardShield=target.cardShields.Length!=0,counterRequested=target.countered,
                shieldBefore,originalShieldBefore=before.Shield,shieldAfter=room.PortalShield(1),originalShieldAfter=target.after.Shield,counterTriggered=room.Sunrise[1]!=null && room.Sunrise[1].Trigger==impact,contact=victim==1,windup,originalWindup=c.windupTicks,
                hp,originalHp=target.after.Health,recovery=room.Vitals.RecoveryForPeer(1),originalRecovery=target.after.MaxRecoveryHealth,
                energy=c.ownerBefore.Energy.HasValue?(double?)room.Vitals.EnergyForPeer(0):null,originalEnergy=c.ownerAfter.Energy,
                rage=c.ownerBefore.Rage.HasValue?(int?)room.Swords[0].Rage:null,originalRage=c.ownerAfter.Rage});
        }
        var cadence=CompareCadence(originals.recordings,game,bakko,sword,ids);
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,total,contacts,exactHealth,exactTiming,outcomes,cadence,
            scope="Recorded positions, aim direction and starting target vitals. Hearts, Showdown Portal, charged Crescent Strike Weaken and Sunrise counters are set up through normal ability inputs when present in the recording. Other effects, competing targets and continuous input history are outside these fixtures."}));
        Console.WriteLine("Sword Slash: {0}/{1} selected the recorded champion; {2} exact health and {3} exact windup.",contacts,total,exactHealth,exactTiming);
        // Keep the measured baseline visible until the remaining divergences are explained.
        if(total<37 || contacts<37 || exactHealth<37 || exactTiming<29)
            throw new InvalidDataException("Sword Slash replay coverage regressed. See "+output);
    }
}
