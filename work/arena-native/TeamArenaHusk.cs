using System;
using Gameplay;

internal sealed partial class TeamArenaWorld {
    internal const int Acupuncture=803048834;
    sealed class HuskState {
        internal int Source;
        internal double Remaining,Expires,NextVolley;
        internal bool Acupuncture;
    }
    HuskState[] husks;
    internal event Action<int,int> HuskEnded;
    internal event Action<int,int> HuskImpact;
    internal double HuskShield(int target){return husks[target]==null?0:husks[target].Remaining;}
    void EndHusk(int target,int reason){
        husks[target]=null;
        if(HuskEnded!=null)HuskEnded(target,reason);
    }
    void PrepareHusks(int tick,double clock){
        for(int target=0;target<husks.Length;target++)
            if(husks[target]!=null && (clock+.000001>=husks[target].Expires || !IsAlive(target)))
                EndHusk(target,IsAlive(target)?-1194366619:0);
        for(int seat=0;seat<teams.Length;seat++){
            var hero=Thorn[seat];
            if(hero==null || !IsAlive(seat) || !CanAct(seat,tick) || tick<hero.HuskReady)continue;
            foreach(var sample in input[seat]){
                if((sample.Pressed&InputFlags.Ability6)==0 || (sample.Pressed&InputFlags.Interrupt)!=0)continue;
                var r=thornRules.Husk;
                if(Vitals.EnergyForPeer(seat)<r.Cost)break;
                int target=RealmRecipient(seat,sample);
                bool found=target>=0 && IsAlive(target) && !Untargetable(target) &&
                    (Movement.OriginForPeer(seat)-Movement.OriginForPeer(target)).Length()<=r.Reach;
                bool upgraded=Array.IndexOf(equippedRites[seat],r.Acupuncture)>=0;
                if(found){
                    if(!Vitals.TrySpendEnergy(seat,r.Cost))break;
                    if(husks[target]!=null)EndHusk(target,0);
                    CancelForDisplacement(target,tick);
                    husks[target]=new HuskState{Source=seat,Expires=clock+r.Duration,Remaining=r.Capacity,Acupuncture=upgraded};
                    if(AshkaStatus!=null)AshkaStatus(seat,target,r.Buff,r.Ability,r.Duration,Movement.OriginForPeer(target));
                }
                hero.CastHusk(tick,found,upgraded);
                break;
            }
        }
    }
    double AbsorbHusk(int target,double damage){
        var shell=husks[target];
        if(shell==null || damage<=0)return damage;
        double absorbed=Math.Min(shell.Remaining,damage);
        shell.Remaining-=absorbed;
        if(shell.Remaining<.000001)EndHusk(target,-194620140);
        return damage-absorbed;
    }
    void StingFromHusk(int target,HuskState shell){
        var r=thornRules.Husk;
        if(sunriseClock+.000001<shell.NextVolley)return;
        shell.NextVolley=sunriseClock+r.TriggerInterval;
        if(HuskImpact!=null)HuskImpact(shell.Source,target);
        var center=Movement.OriginForPeer(target);
        for(int enemy=0;enemy<teams.Length;enemy++){
            if(teams[enemy]==teams[target] || !IsAlive(enemy) || Untargetable(enemy) ||
               (Movement.OriginForPeer(enemy)-center).Length()>r.Radius+Combat[enemy].Radius)continue;
            ApplyHit(shell.Source,enemy,r.Damage,true,r.Buff);
            if(shell.Acupuncture && IsAlive(enemy))Thorn[shell.Source].ApplyBarbs(shell.Source,enemy,Match.LastTick,r);
        }
    }
}
