using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayOrbRewards
{
    public sealed class Pose {public double? Health,Energy,MaxRecoveryHealth;}
    public sealed class Player {public int[] actor;public double capacity;public Pose before,after;}
    public sealed class Break {public string recording;public int tick,teamSize;public int[] killer;public Player[] players;}
    public sealed class Evidence {public Break[] cases;}

    static TeamArenaWorld Fighting(string game,StockBakkoRules rules,TeamArenaWorld.PotionRules potion,int size,out int tick,int lucie=-1){
        int[] teams=Enumerable.Range(0,size*2).Select(i=>i<size?1:2).ToArray();
        var ids=Enumerable.Range(0,teams.Length).Select(i=>new GameObjectId((uint)(200+i),1)).ToArray();
        var picks=teams.Select(t=>ArenaChampion.Bakko).ToArray();
        var rites=new int[teams.Length][];
        if(lucie>=0){picks[lucie]=ArenaChampion.Lucie;rites[lucie]=new[]{TeamArenaWorld.WeakeningToxic};}
        var starts=Enumerable.Range(0,teams.Length).Select(i=>i==0?new Vector2(-2,0):new Vector2(7,i-3)).ToArray();
        var room=new TeamArenaWorld(teams,ids,starts,Path.Combine(game,@"Battlerite\Maps"),NativeVesperPlayers.TrainingMapGuid,
            new Vector2(),rules,300,rules.SpellRadius,0,picks,equippedRites:rites,potionRules:potion);
        tick=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        while(tick<=room.Match.PhaseStartTick+600)room.Advance(tick++);
        if(room.Orb==null)throw new InvalidDataException("No native map orb");
        return room;
    }

    internal static void Run(string game,string original,string toxicEvidence,string output){
        var json=new JavaScriptSerializer();
        var evidence=json.Deserialize<Evidence>(File.ReadAllText(original));
        var toxic=json.Deserialize<ReplayToxic.Evidence>(File.ReadAllText(toxicEvidence));
        var rules=StockBakkoRules.Load(game);
        var potion=TeamArenaWorld.PotionRules.Load(game);
        var rows=new List<object>();int trials=0,exactEnergy=0,exactHealth=0,exactRecovery=0,unknownEnergy=0,breaks=0;
        foreach(var sample in evidence.cases){
            if(sample.players.Length!=sample.teamSize || sample.players.Any(p=>!p.before.Health.HasValue ||
                !p.before.MaxRecoveryHealth.HasValue || !p.after.Health.HasValue || !p.after.MaxRecoveryHealth.HasValue))continue;
            var recording=toxic.recordings.SingleOrDefault(r=>r.recording==sample.recording);
            var poisoned=recording==null?new int[0]:Enumerable.Range(0,sample.players.Length).Where(i=>
                recording.shots.Any(s=>s.target!=null && s.target.SequenceEqual(sample.players[i].actor) &&
                    s.rites.Contains(TeamArenaWorld.WeakeningToxic) && s.effects.Any(e=>e.applied<sample.tick && sample.tick<e.end))).ToArray();
            int tick;int attacker=sample.teamSize;
            var room=Fighting(game,rules,potion,sample.teamSize,out tick,poisoned.Length>0?attacker:-1);
            int killer=Array.FindIndex(sample.players,p=>p.actor.SequenceEqual(sample.killer));
            if(killer<0)continue;
            foreach(int target in poisoned){
                var origin=new Vector2(-5,-3);var endpoint=new Vector2(-2,-3);
                room.Movement.AdvanceFlight(attacker,origin,origin,1);
                room.Movement.AdvanceFlight(target,endpoint,endpoint,1);
                int applied=-1;
                room.AshkaStatus+=(src,dst,type,skill,seconds,where)=>{if(type==potion.Toxic.Debuff)applied=dst;};
                room.Submit(attacker,tick,new NativeTrainingInput{Actor=new GameObjectId((uint)(200+attacker),1),Ack=room.Match.LastTick,
                    Pressed=InputFlags.Ability1,Direction=new Vector2(1,0)});
                for(int i=0;i<30;i++)room.Advance(tick++);
                if(applied!=target)throw new InvalidDataException("Original orb recipient missing Weakening Toxic");
                room.Vitals.Heal(target,300);
            }
            double[] initialHealth=new double[sample.teamSize],initialRecovery=new double[sample.teamSize];
            for(int i=0;i<sample.teamSize;i++){
                var p=sample.players[i];
                // Preserve the distance to both health caps even when the isolated room uses another champion.
                room.Vitals.PeriodicHit(i,tick,p.capacity-p.before.MaxRecoveryHealth.Value,-1,true);
                double lost=p.before.Health<=0?300:p.before.MaxRecoveryHealth.Value-p.before.Health.Value;
                room.Vitals.PeriodicHit(i,tick,lost,-1);
                if(p.before.Energy.HasValue)room.Vitals.GainEnergy(i,(int)p.before.Energy.Value);
                initialHealth[i]=room.Vitals.HealthForPeer(i);initialRecovery[i]=room.Vitals.RecoveryForPeer(i);
            }
            room.DamageOrb(killer,room.Orb.Health);
            room.Advance(tick++);breaks++;
            for(int i=0;i<sample.teamSize;i++){
                var p=sample.players[i];
                if(p.before.Health<=0){
                    if(room.IsAlive(i) || room.Vitals.EnergyForPeer(i)!=0)throw new InvalidDataException("Reward revived a dead teammate");
                    continue;
                }
                trials++;
                double heal=room.Vitals.HealthForPeer(i)-initialHealth[i],recovery=room.Vitals.RecoveryForPeer(i)-initialRecovery[i];
                double retailHeal=p.after.Health.Value-p.before.Health.Value,retailRecovery=p.after.MaxRecoveryHealth.Value-p.before.MaxRecoveryHealth.Value;
                if(Math.Abs(heal-retailHeal)<.101)exactHealth++;
                if(Math.Abs(recovery-retailRecovery)<.101)exactRecovery++;
                if(!p.before.Energy.HasValue || !p.after.Energy.HasValue)unknownEnergy++;
                else if(room.Vitals.EnergyForPeer(i)==p.after.Energy)exactEnergy++;
                rows.Add(new{sample.recording,sample.tick,p.actor,weakeningToxic=poisoned.Contains(i),heal,retailHeal,recovery,retailRecovery,
                    energy=room.Vitals.EnergyForPeer(i),retailEnergy=p.after.Energy});
            }
        }
        var controlled=new List<object>();
        for(int survivors=1;survivors<=3;survivors++){
            int tick;var room=Fighting(game,rules,potion,3,out tick,0);
            double[] health=new double[6],recovery=new double[6];
            for(int i=0;i<6;i++){
                room.Vitals.PeriodicHit(i,tick,i>=survivors && i<3?300:60,-1,true);
                room.Vitals.PeriodicHit(i,tick,20,-1);
                health[i]=room.Vitals.HealthForPeer(i);recovery[i]=room.Vitals.RecoveryForPeer(i);
            }
            room.Orb.Health=potion.Toxic.Damage;
            room.Submit(0,tick,new NativeTrainingInput{Actor=new GameObjectId(200,1),Ack=room.Match.LastTick,
                Pressed=InputFlags.Ability1,Direction=new Vector2(1,0)});
            int lethal=-1,reward=-1,owner=-1;
            room.BoltRemoved+=(shot,time)=>{if(shot.OrbTarget!=null)lethal=room.Match.LastTick;};
            room.OrbDestroyed+=(orb,source)=>{reward=room.Match.LastTick;owner=source;};
            for(int i=0;i<40;i++)room.Advance(tick++);
            if(owner!=0 || lethal<0 || reward!=lethal+1)throw new InvalidDataException("Toxic Bolt orb credit");
            for(int i=0;i<6;i++){
                bool paid=i<survivors;double healing=paid?rules.RuneHealingReward[survivors]:0;
                if(room.Vitals.HealthForPeer(i)!=health[i]+healing || room.Vitals.RecoveryForPeer(i)!=recovery[i]+healing*.5 ||
                   room.Vitals.EnergyForPeer(i)!=(paid?rules.RuneEnergyReward[survivors]:0))throw new InvalidDataException("Wrong recipient or duplicate orb reward");
            }
            controlled.Add(new{survivors,lethal,reward,owner,heal=rules.RuneHealingReward[survivors],energy=rules.RuneEnergyReward[survivors]});
        }
        File.WriteAllText(output,json.Serialize(new{version=410,originalBreaks=evidence.cases.Length,breaks,trials,exactHealth,exactRecovery,
            exactEnergy,unknownEnergy,controlled,rows,scope="Original comparisons isolate the orb reward and reproduce the recorded Weakening Toxic debuff using Lucie's aimed M1. Other simultaneous attacks, healing and statuses are omitted. Health deltas are compared within 0.1 for native display precision. Controlled 3v3 cases award the last hit through Lucie's Toxic Bolt."}));
        Console.WriteLine("Orb rewards: {0} retail breaks, {1} living recipients, {2} health, {3} recovery, {4} energy matched, {5} unknown energy. All three 3v3 survivor counts passed.",breaks,trials,exactHealth,exactRecovery,exactEnergy,unknownEnergy);
        if(breaks<49 || trials<94 || exactHealth<90 || exactRecovery<92 || exactEnergy<93)throw new InvalidDataException("Original team reward comparison regressed");
    }
}
