using System;
using Gameplay;
using MathCore;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld {
    internal const int Invigorate=2044243739,Duelist=495562173,RiposteRite=1732729597;
    internal sealed class ParryRules {
        internal HammerSkill Cast,Riposte;
        internal int RecastBuff,Pulses;
        internal double RecastMinimum,SpinDuration,SpinStun;
        internal int Counter,Stun;
        internal double Cooldown,Duration,Slow,Angle,Range,Damage,StunTime,EndHeal,HealRadius,DuelHeal;
        internal int DuelChargeLimit;
        internal static ParryRules Load(Func<int,string,double> v){
            int skill=(int)v((int)ArenaChampion.Raigon,"Ability4"),guard=(int)v(skill,"CastObject"),counter=(int)v(guard,"CounterAttack");
            int recast=(int)v(RiposteRite,"RecastAbility"),spin=(int)v(recast,"CastObject");
            return new ParryRules{
                Riposte=new HammerSkill{Ability=recast,Object=spin,Cast=v(recast,"CastTime"),Post=v(recast,"PostCastTime"),MoveFraction=v(recast,"MoveSpeedFractionCasting"),Damage=(int)v(spin,"Damage"),Range=v(spin,"Radius")},
                RecastBuff=(int)v(RiposteRite,"RecastBuff"),RecastMinimum=v(RiposteRite,"MinRecastAbilityDuration"),
                Pulses=(int)v(spin,"TickCount"),SpinDuration=v(spin,"Duration"),SpinStun=v(spin,"DebuffDuration"),
                Cast=new HammerSkill{Ability=skill,Object=guard,Cast=v(skill,"CastTime"),Post=v(skill,"PostCastTime"),MoveFraction=v(skill,"MoveSpeedFractionCasting")},
                Counter=counter,Stun=(int)v(counter,"DebuffType"),Cooldown=v(skill,"Cooldown"),Duration=v(guard,"Duration"),
                Slow=v(guard,"SlowFactor"),Angle=v(counter,"Angle"),Range=v(counter,"Radius"),Damage=v(counter,"Damage"),
                StunTime=v(counter,"DebuffDuration"),EndHeal=v(Invigorate,"Healing"),HealRadius=v(Invigorate,"Radius"),
                DuelHeal=v(Duelist,"Healing"),DuelChargeLimit=(int)v(Duelist,"MaxChargeGain")};
        }
    }
    internal sealed class ParryCast {
        internal bool Active;
        internal double Started;
        internal int Ready,DuelCharges;
        internal double RecastUntil;
        internal int SpinStart=-1,PulsesDone;
        internal Point Aim;
    }
    internal event Action<int,bool> ParryPhase;
    internal event Action<int,Point,double> ParryImpact;
    internal event Action<int,int[]> ParryCounter;
    internal event Action<int,int,bool,double> RipostePhase;
    void CloseRiposteWindow(int seat){
        var p=Swords[seat].Parry;if(p==null || p.RecastUntil==0)return;
        p.RecastUntil=0;
        if(RipostePhase!=null)RipostePhase(seat,Swords[seat].Rules.Parry.RecastBuff,false,0);
    }
    void StopRiposte(int seat){
        var s=Swords[seat];var p=s.Parry;if(p==null || p.SpinStart<0)return;
        p.SpinStart=-1;
        if(RipostePhase!=null)RipostePhase(seat,s.Rules.Parry.Riposte.Object,false,0);
    }
    void ReleaseRiposte(int seat,int tick){
        var s=Swords[seat];var p=s.Parry;var r=s.Rules.Parry;
        EndParry(seat);CloseRiposteWindow(seat);
        p.SpinStart=tick;p.PulsesDone=0;
        if(RipostePhase!=null)RipostePhase(seat,r.Riposte.Object,true,r.SpinDuration);
    }
    void AdvanceRiposte(int seat,int tick){
        var s=Swords[seat];var p=s.Parry;if(p==null || p.SpinStart<0)return;
        var r=s.Rules.Parry;
        // The retail spin pulses on the first update and again on its removal tick.
        int end=LeapTicks(r.SpinDuration)-1;
        int due=p.PulsesDone==0?1:1+(end-1)*p.PulsesDone/(r.Pulses-1);
        if(tick-p.SpinStart<due)return;
        p.PulsesDone++;
        var center=FromNative(Movement.OriginForPeer(seat));
        double damage=r.Riposte.Damage/(double)r.Pulses;
        // In the recorded Freya/Jade encounter the counter negated the entire pulse.
        int counter=-1;
        double nearest=double.PositiveInfinity;
        for(int i=0;i<teams.Length;i++){
            if(Electric[i]==null || !Electric[i].Active || teams[i]==teams[seat] || !IsAlive(i) || Untargetable(i))continue;
            double distance=(Combat[i].Position-center).Length;
            if(distance<=r.Riposte.Range+Combat[i].Radius && distance<nearest){nearest=distance;counter=i;}
        }
        if(counter>=0){
            TriggerElectric(counter,seat);
            if(p.PulsesDone>=r.Pulses)StopRiposte(seat);
            return;
        }
        for(int i=0;i<teams.Length && p.SpinStart>=0;i++){
            if(teams[i]==teams[seat])continue;
            // Original edge hits use the target's last completed movement tick.
            var position=Combat[i].Position;
            if(IsAlive(i) && !Untargetable(i) && (position-center).Length<=r.Riposte.Range+Combat[i].Radius && !BlockMelee(seat,i)){
                ApplyHit(seat,i,damage,true,r.Riposte.Object);
                if(IsAlive(i)){
                    StunUntil(i,tick+LeapTicks(r.SpinStun));
                    if(AshkaStatus!=null)AshkaStatus(seat,i,r.Stun,r.Riposte.Ability,r.SpinStun,Movement.OriginForPeer(i));
                }
            }
            if(Mirrors[i]!=null && Mirrors[i].Prestige.Alive && (FromNative(Mirrors[i].Prestige.Position)-center).Length<=r.Riposte.Range+mirrorRules.Prestige.SpellRadius)
                ChangeImageHealth(Mirrors[i].Prestige.Body,-damage);
        }
        if(Orb!=null && Orb.Health>0 && (FromNative(Orb.Position)-center).Length<=r.Riposte.Range+bakko.RuneRadius)DamageOrb(seat,damage);
        if(p.PulsesDone>=r.Pulses)StopRiposte(seat);
    }
    void StartParry(int seat,int tick){
        var s=Swords[seat];var p=s.Parry;p.Active=true;p.Started=sunriseClock;p.DuelCharges=0;
        p.Ready=tick+LeapTicks(s.Rules.Parry.Cooldown);
        if(ParryPhase!=null)ParryPhase(seat,true);
    }
    void EndParry(int seat){
        var s=Swords[seat];if(s==null || s.Parry==null || !s.Parry.Active)return;
        s.Parry.Active=false;
        if(ParryPhase!=null)ParryPhase(seat,false);
        if(!IsAlive(seat) || Array.IndexOf(equippedRites[seat],Invigorate)<0)return;
        var r=s.Rules.Parry;var origin=Movement.OriginForPeer(seat);
        double heal=r.EndHeal*(weakenExpires[seat]>sunriseClock?1-weakenFactors[seat]:1);
        for(int i=0;i<teams.Length;i++)
            if(teams[i]==teams[seat] && IsAlive(i) && !OnOtherSide(i) && (Movement.OriginForPeer(i)-origin).Length()<=r.HealRadius+Combat[i].Radius)
                Vitals.Heal(i,heal);
    }
    bool RouteParry(int seat,int tick,double previous,NativeTrainingInput sample){
        var s=Swords[seat];var p=s.Parry;if(p==null)return false;
        var cursor=sample.CursorDirection;
        if(cursor.LengthSquared()>.001f && !float.IsInfinity(cursor.LengthSquared()))p.Aim=FromNative(cursor.Normalized);
        else if(s.Aim.Length>.9)p.Aim=s.Aim;
        if(p.SpinStart>=0)return true;
        if(p.RecastUntil>sunriseClock && (sample.Pressed&InputFlags.Ability4)!=0 && (sample.Held&InputFlags.EX)==0 && !s.Winding){
            s.Skill=s.Rules.Parry.Riposte;s.Winding=true;s.HasReleased=false;s.StartedAt=previous;s.CastRate=1;
            return true;
        }
        if((sample.Pressed&InputFlags.Interrupt)!=0)CloseRiposteWindow(seat);
        if(p.Active){
            if((sample.Pressed&(InputFlags.Interrupt|InputFlags.Ability2|InputFlags.Ability3|InputFlags.EXAbility1))!=0)EndParry(seat);
            else return true;
        }
        if((sample.Pressed&InputFlags.Ability4)==0 || (sample.Held&InputFlags.EX)!=0 || tick<p.Ready)return false;
        if(Leaps[seat].Flying || s.Heavenly.Recovering || RetributionLocked(seat))return false;
        Leaps[seat].Winding=false;s.Skill=s.Rules.Parry.Cast;s.Winding=true;s.HasReleased=false;s.StartedAt=previous;s.CastRate=1;
        return true;
    }
    void NotifyParry(int seat,Point incoming){
        var s=Swords[seat];var p=s.Parry;var r=s.Rules.Parry;
        if(ParryImpact!=null)ParryImpact(seat,incoming,sunriseClock-p.Started);
        if(Array.IndexOf(equippedRites[seat],RiposteRite)>=0){
            double remaining=Math.Max(0,r.Duration-(sunriseClock-p.Started))+r.RecastMinimum;
            p.RecastUntil=sunriseClock+remaining;
            if(RipostePhase!=null)RipostePhase(seat,r.RecastBuff,true,remaining);
        }
        if(Array.IndexOf(equippedRites[seat],Duelist)<0)return;
        Vitals.Heal(seat,r.DuelHeal*(weakenExpires[seat]>sunriseClock?1-weakenFactors[seat]:1));
        if(p.DuelCharges<r.DuelChargeLimit){GrantWind(seat,r.Cast.Ability);p.DuelCharges++;}
    }
    bool ParryMelee(int seat,int attacker){
        var s=Swords[seat];if(s==null || s.Parry==null || !s.Parry.Active)return false;
        var r=s.Rules.Parry;var center=FromNative(Movement.OriginForPeer(seat));
        var toward=FromNative(Movement.OriginForPeer(attacker))-center;
        var direction=toward.Length>.0001?toward*(1/toward.Length):s.Parry.Aim;
        NotifyParry(seat,direction);
        // The incoming blow triggers the guard. Raigon swings along his own facing
        // and can hit a different opponent or miss, as in the original melee releases.
        int victim=-1;
        double nearest=double.PositiveInfinity;
        for(int i=0;i<teams.Length;i++){
            if(teams[i]==teams[seat] || !IsAlive(i) || Untargetable(i))continue;
            var position=FromNative(Movement.OriginForPeer(i));
            double distance=(position-center).Length;
            if(distance<nearest && StockBakkoCombat.SectorHit(center,s.Aim,position,Combat[i].Radius,r.Angle,r.Range,Combat.Terrain)){
                nearest=distance;victim=i;
            }
        }
        if(victim>=0){
            ApplyHit(seat,victim,r.Damage,true,r.Counter);
            if(IsAlive(victim)){
                StunUntil(victim,Match.LastTick+LeapTicks(r.StunTime));
                if(AshkaStatus!=null)AshkaStatus(seat,victim,r.Stun,r.Cast.Ability,r.StunTime,Movement.OriginForPeer(victim));
            }
        }
        if(ParryCounter!=null)ParryCounter(seat,victim>=0?new[]{victim}:new int[0]);
        return true;
    }
    StockBakkoDefense.Reflect ProbeParry(int seat,Point start,Point dir,double span,double radius){
        var p=Swords[seat].Parry;if(!p.Active)return null;
        var center=FromNative(Movement.OriginForPeer(seat));
        double distance=StockBakkoDefense.Contact(start,dir,span,Combat[seat].Radius+radius,center);
        if(double.IsInfinity(distance))return null;
        return new StockBakkoDefense.Reflect{Peer=seat,Team=teams[seat],Along=distance,Start=center,
            Heading=p.Aim.Length>.9?p.Aim:dir*(-1),OnContact=()=>NotifyParry(seat,dir*(-1))};
    }
}
