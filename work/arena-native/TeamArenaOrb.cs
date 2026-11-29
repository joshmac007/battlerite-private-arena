using System;
using Gameplay.GameObjects;
using MathCore;

internal sealed partial class TeamArenaWorld
{
    internal sealed class ArenaOrb {
        internal GameObjectId NetworkId;
        internal Vector2 Position,PushStart,PushEnd;
        internal double Health,PushClock,PushSeconds;
        internal double? GripBlend;
        internal int? Killer;
    }
    // Mount Araz's installed map has one Rune spawner, object 65 at (0,0).
    const int MountRuneIndex=65;
    readonly bool hasMountRune;
    internal ArenaOrb Orb {get;private set;}
    double? orbDue;
    internal event Action<int> RuneCountdown;
    internal event Action<ArenaOrb,bool> OrbChanged;
    internal event Action<ArenaOrb,int,int,int> OrbPushed;
    internal event Action<ArenaOrb,int> OrbDestroyed;
    internal event Action RuneRemoved;

    void ClearRune(){
        if((Orb!=null || orbDue.HasValue) && RuneRemoved!=null)RuneRemoved();
        Orb=null;orbDue=null;
    }
    void StartRuneCountdown(double clock){
        orbDue=clock+bakko.RuneDelay;
        if(RuneCountdown!=null)RuneCountdown(MountRuneIndex);
    }
    void AdvanceOrb(double clock){
        if(!hasMountRune)return;
        if(Orb!=null && Orb.Killer.HasValue){
            int killer=Orb.Killer.Value;
            int survivors=0;
            for(int seat=0;seat<teams.Length;seat++)
                if(teams[seat]==teams[killer] && IsAlive(seat))survivors++;
            for(int seat=0;seat<teams.Length;seat++){
                if(teams[seat]!=teams[killer] || !IsAlive(seat))continue;
                int heal=bakko.RuneHealingReward[survivors];
                // The v410 orb restores half its base heal to the recovery ceiling first.
                Vitals.RestoreRecovery(seat,heal*.5);
                Vitals.Heal(seat,heal);
                Vitals.GainEnergy(seat,bakko.RuneEnergyReward[survivors]);
            }
            if(OrbDestroyed!=null)OrbDestroyed(Orb,killer);
            ClearRune();StartRuneCountdown(clock);
            return;
        }
        if(Orb==null){
            if(!orbDue.HasValue)StartRuneCountdown(clock);
            if(clock+.000001<orbDue.Value)return;
            ClearRune();
            Orb=new ArenaOrb{Health=bakko.RuneHealth};
            if(OrbChanged!=null)OrbChanged(Orb,true);
            return;
        }
        if(Orb.PushSeconds<=0)return;
        double age=clock-Orb.PushClock;
        double fraction=age/Orb.PushSeconds;
        double progress=Orb.GripBlend.HasValue?
            GripProgress(fraction,Orb.GripBlend.Value):
            WallKnockbackProgress(age,Orb.PushSeconds);
        Orb.Position=Orb.PushStart+(Orb.PushEnd-Orb.PushStart)*(float)progress;
        if(age+.000001>=Orb.PushSeconds)Orb.PushSeconds=0;
        if(OrbChanged!=null)OrbChanged(Orb,false);
    }
    internal void DamageOrb(int source,double damage){
        var orb=Orb;
        if(orb.Health<=0)return;
        orb.Health-=damage;
        if(orb.Health<=0)orb.Killer=source;
        if(OrbChanged!=null)OrbChanged(orb,false);
    }
    void HitOrb(ArenaBolt shot,double damage,double clock,double push=0,double seconds=0){
        if(push>0)PushOrb(shot.Source,shot.Ability,soulRules.Guide.Push,shot.Heading,damage,clock,push,seconds);
        DamageOrb(shot.Source,damage);
    }
    void ClawOrb(int seat,StockThornCombat.Release hit,double clock){
        var attack=Thorn[seat].Current;
        double amount=ThornOrbDamage(seat,attack.Damage);
        if(hit.GrippedOrb && Orb.Health>amount){
            var grip=MakeGrip(seat,Orb.Position,bakko.RunePhysicsRadius,clock);
            Orb.PushStart=grip.Start;Orb.PushEnd=grip.End;
            Orb.PushClock=clock;Orb.PushSeconds=grip.Duration;Orb.GripBlend=grip.Blend;
            if(OrbPushed!=null)OrbPushed(Orb,seat,attack.Ability,thornRules.GripKnockback);
        }
        DamageOrb(seat,amount);
    }
    double ThornOrbDamage(int seat,double amount){
        if(potionRules!=null)amount*=LucieDamageFactor(seat);
        if(weakenExpires[seat]>sunriseClock)amount*=1-weakenFactors[seat];
        return amount;
    }
    void PushOrb(int source,int ability,int type,StockBakkoCombat.Point direction,double damage,double clock,double push,double seconds){
        var orb=Orb;
        if(orb.Health>damage && push>0){
            var heading=ToNative(direction);
            double wall=Combat.Terrain(FromNative(orb.Position),direction,push);
            orb.PushStart=orb.Position;orb.PushEnd=orb.Position+heading*(float)Math.Min(push,wall);
            orb.PushClock=clock;orb.PushSeconds=seconds;
            orb.GripBlend=null;
            if(OrbPushed!=null)OrbPushed(orb,source,ability,type);
        }
    }
}
