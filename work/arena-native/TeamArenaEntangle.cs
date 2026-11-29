using System;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld {
    sealed class Entangle {
        internal int Source,Pulses,HitTick;
        internal double Start,Shield;
        internal bool Sap;
        internal StockThornRules.RootSkill Rules;
    }
    Entangle[] entangled;
    double priorRootClock;
    internal event Action<int,int,int> RootStatusEnded;
    internal double EntangleShield(int seat){return entangled[seat]==null?0:entangled[seat].Shield;}

    void LaunchRoots(int source,Point actor,Point heading,double clock){
        LaunchRootProjectile(thornRules.Roots,source,actor,heading,clock,null);
    }
    void LaunchRootProjectile(StockThornRules.RootSkill r,int source,Point actor,Point heading,double clock,int? firedFrom){
        var start=actor+heading*r.Offset;
        var shot=new ArenaBolt{Ability=r.Ability,Type=r.Effect,Source=source,Position=start,Origin=start,Heading=heading,
            FiredFrom=firedFrom,Started=clock,Speed=r.Speed,Radius=r.Radius,Range=r.Range};
        bolts.Add(shot);if(BoltCreated!=null)BoltCreated(shot);
    }
    void HitRoots(ArenaBolt shot,int target,int tick){
        var r=thornRules.RootProjectile(shot.Type);
        ApplyHit(shot.Source,target,r.Damage,true,r.Effect);
        Vitals.GainEnergy(shot.Source,r.Gain);
        if(!IsAlive(target) || husks[target]!=null)return;
        if(entangled[target]!=null)EndEntangle(target,0);
        entangled[target]=new Entangle{Rules=r,Source=shot.Source,Shield=r.Shield,Start=priorRootClock,HitTick=tick,
            Sap=Array.IndexOf(equippedRites[shot.Source],StockThornRules.SinisterSap)>=0};
        CancelForDisplacement(target,tick);
        if(AshkaStatus!=null)AshkaStatus(shot.Source,target,r.Debuff,r.Ability,r.Duration,Movement.OriginForPeer(target));
    }
    void EndEntangle(int target,int reason){
        var status=entangled[target];
        entangled[target]=null;
        if(RootStatusEnded!=null)RootStatusEnded(target,status.Rules.Debuff,reason);
        if(reason!=-194620140 || status.Rules!=thornRules.Roots ||
           Array.IndexOf(equippedRites[status.Source],StockThornRules.CreepingRoots)<0)return;
        // The rite declares an enemy search and launches a non-piercing projectile.
        // One shot per nearby champion is provisional pending an original spread.
        var origin=FromNative(Movement.OriginForPeer(target));
        for(int peer=0;peer<teams.Length;peer++){
            if(peer==target || teams[peer]==teams[status.Source] || !IsAlive(peer) || Untargetable(peer))continue;
            var delta=FromNative(Movement.OriginForPeer(peer))-origin;
            double distance=delta.Length;
            if(distance>thornRules.SpreadRadius)continue;
            var direction=distance>.000001?delta*(1/distance):new Point(1,0);
            LaunchRootProjectile(thornRules.LesserRoots,status.Source,origin,direction,sunriseClock,target);
        }
    }
    double AbsorbEntangle(int target,double damage){
        var status=entangled[target];
        if(status==null || damageType==status.Rules.Debuff)return damage;
        double absorbed=Math.Min(damage,status.Shield);
        status.Shield-=absorbed;
        if(status.Shield<.000001)EndEntangle(target,-194620140);
        return damage-absorbed;
    }
    void AdvanceEntangles(int tick,double clock){
        for(int target=0;target<entangled.Length;target++){
            var status=entangled[target];
            if(status==null || status.HitTick==tick)continue;
            if(!IsAlive(target)){EndEntangle(target,0);continue;}
            var r=status.Rules;
            while(status.Pulses<r.Pulses && clock+.000001>=status.Start+r.Duration*status.Pulses/(r.Pulses-1)){
                status.Pulses++;
                if(status.Sap)ApplyStatusDamage(status.Source,target,tick,r.Debuff,r.SapDamage/r.Pulses);
                if(IsAlive(status.Source))Vitals.Heal(status.Source,(r.Healing+(status.Sap?r.SapHealing:0))/r.Pulses);
                if(!IsAlive(target))break;
            }
            if(!IsAlive(target) || status.Pulses==r.Pulses)EndEntangle(target,IsAlive(target)?-1711836732:0);
        }
    }
}
