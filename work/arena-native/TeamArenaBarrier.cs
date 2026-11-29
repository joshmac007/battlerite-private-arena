using System;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld {
    internal const int Alacrity=1036877285,SiegeBarrier=840506864,BlastShield=367835534;
    internal sealed class BarrierRules {
        internal readonly int Ability,Buff,Push;
        internal readonly double Capacity,Duration,Range,Post,Cooldown,Miss,Haste,SiegeCapacity,SiegeDuration;
        internal readonly double BlastDamage,BlastRadius,PushRange,PushDuration;
        internal BarrierRules(int ability,Func<int,string,double> read){
            Ability=ability;
            int cast=(int)read(ability,"CastObject");
            Buff=(int)read(cast,"ApplyBuffType");Range=read(cast,"MaxRange");
            Capacity=read(Buff,"ShieldAmount");Duration=read(Buff,"Duration");
            Cooldown=read(ability,"Cooldown");Miss=read(ability,"MissCooldown");Post=read(ability,"PostCastTime");
            Haste=read(Alacrity,"AlacrityHasteFactor");
            SiegeCapacity=read(SiegeBarrier,"ShieldValue");SiegeDuration=read(SiegeBarrier,"Duration");
            BlastDamage=read(BlastShield,"BlastShieldDamage");BlastRadius=read(BlastShield,"BlastShieldRadius");
            Push=(int)read(BlastShield,"BlastShieldKnockbackType");
            PushRange=read(BlastShield,"BlastShieldKnockbackRange");PushDuration=read(BlastShield,"BlastShieldKnockbackDuration");
        }
    }
    sealed class BarrierState {
        internal double Remaining,End;
        internal float Speed;
    }
    BarrierState[] barriers;
    internal event Action<int,int> BarrierEnded;
    internal double BarrierShield(int seat){return barriers[seat]==null?0:barriers[seat].Remaining;}
    internal float BarrierSpeed(int seat){return barriers[seat]==null?1:barriers[seat].Speed;}
    void RemoveBarrier(int target,int reason){
        barriers[target]=null;
        if(BarrierEnded!=null)BarrierEnded(target,reason);
    }
    void ExpireBarriers(double clock){
        for(int i=0;i<barriers.Length;i++){
            var shield=barriers[i];
            if(shield!=null && (clock+.000001>=shield.End || !IsAlive(i)))RemoveBarrier(i,IsAlive(i)?-1194366619:0);
        }
    }
    double AbsorbBarrier(int target,double damage){
        var shield=barriers[target];
        if(shield==null || damage<=0)return damage;
        double absorbed=Math.Min(damage,shield.Remaining);
        shield.Remaining-=absorbed;
        if(shield.Remaining<.000001)RemoveBarrier(target,-194620140);
        return damage-absorbed;
    }
    void CastBarrier(int seat,int tick,double clock,NativeTrainingInput sample){
        var c=Potions[seat];var r=potionRules.Barrier;
        int target=RealmRecipient(seat,sample);
        c.Winding=false;c.LastAbility=r.Ability;c.Release=clock;c.PostEnd=clock+r.Post;c.Count=(c.Count+1)%2048;
        if(target<0 || !IsAlive(target) || Untargetable(target) ||
           (Movement.OriginForPeer(seat)-Movement.OriginForPeer(target)).Length()>r.Range){
            c.BarrierReady=tick+LeapTicks(r.Miss);return;
        }
        c.BarrierReady=tick+LeapTicks(r.Cooldown);
        var rites=equippedRites[seat];
        bool siege=Array.IndexOf(rites,SiegeBarrier)>=0;
        double duration=r.Duration+(siege?r.SiegeDuration:0);
        var center=Movement.OriginForPeer(target);
        if(barriers[target]!=null)RemoveBarrier(target,0);
        barriers[target]=new BarrierState{Remaining=r.Capacity+(siege?r.SiegeCapacity:0),End=clock+duration,
            Speed=Array.IndexOf(rites,Alacrity)>=0?(float)(1+r.Haste):1};
        if(AshkaStatus!=null)AshkaStatus(seat,target,r.Buff,r.Ability,duration,center);
        if(Array.IndexOf(rites,BlastShield)<0)return;
        for(int enemy=0;enemy<teams.Length;enemy++){
            if(teams[enemy]==teams[seat] || !IsAlive(enemy) || Untargetable(enemy))continue;
            var delta=Movement.OriginForPeer(enemy)-center;
            if(delta.Length()>r.BlastRadius+Combat[enemy].Radius)continue;
            ApplyHit(seat,enemy,r.BlastDamage,true,r.Buff);
            var heading=delta.LengthSquared()>.000001f?delta.Normalized:c.Aim;
            AshkaKnockback(seat,enemy,heading,r.Push,r.Ability,r.PushRange,r.PushDuration);
        }
    }
}
