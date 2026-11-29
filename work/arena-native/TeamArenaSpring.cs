using System;
using System.Collections.Generic;
using Gameplay;
using MathCore;
using Record=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class TeamArenaWorld {
    internal sealed class SpringRules {
        internal HammerSkill Cast;
        internal double Duration,Range,Cooldown,HasteDuration,Haste,PushRange,PushSeconds;
        internal int Buff,BonusDamage,Push,Cost,Slow,Static;
        internal double SlowDuration,SlowFactor;
        internal RetailCurve Position;
        internal static SpringRules Load(int hero,Dictionary<int,Record> rows,Func<int,string,double> read,bool vault){
            int ability=(int)read(hero,"Ability3");
            if(vault)ability=(int)read(ability,"EXAbility");
            int travel=(int)read(ability,"CastObject");
            int buff=(int)read(travel,"HasteType");
            string guid=StockBakkoRules.Find(rows,travel,"Constants","PositionCurve");
            var travelBuff=rows[Convert.ToInt32(((List<object>)rows[travel]["BaseTypes"])[0])];
            return new SpringRules{
                Cast=new HammerSkill{Ability=ability,Object=travel,Cast=read(ability,"CastTime"),
                    Post=read(ability,"PostCastTime"),MoveFraction=read(ability,"MoveSpeedFractionCasting")},
                Duration=read(travel,"Duration"),Range=read(travel,"MaxRange"),Cooldown=read(ability,"Cooldown"),
                Haste=read(travel,"MaxHaste"),HasteDuration=read(travel,"HasteDuration"),
                Buff=buff,BonusDamage=(int)read(buff,"BonusDamage"),Push=(int)read(buff,"KnockbackType"),
                Cost=vault?(int)read(ability,"EnergyCost"):0,Slow=vault?(int)read(buff,"BuffType"):0,
                SlowDuration=vault?read(buff,"BuffDuration"):0,Static=vault?(int)read(buff,"BuffType2"):0,
                SlowFactor=vault?read((int)read(buff,"BuffType"),"SlowFactor"):0,
                PushRange=read(buff,"KnockbackRange"),PushSeconds=read(buff,"KnockbackDuration"),
                Position=new RetailCurve(travelBuff,guid)};
        }
    }

    bool RouteSpring(int seat,int tick,double previous,NativeTrainingInput input){
        var leap=Leaps[seat];var sword=Swords[seat];
        if(leap.Flying)return true;
        bool direct=(input.Pressed&InputFlags.EXAbility1)!=0;
        bool vault=direct || ((input.Held|input.Pressed)&InputFlags.EX)!=0;
        if(!direct && (input.Pressed&InputFlags.Ability3)==0 ||
            (input.Pressed&InputFlags.Interrupt)!=0 || tick<leap.Ready)return false;
        var r=vault?electricRules.Vault:electricRules.Spring;
        if(r.Cost>Vitals.EnergyForPeer(seat))return true;
        leap.Range=(float)r.Range;
        if(!AimSearing(leap,input))return false;
        EndElectric(seat);
        sword.Skill=r.Cast;sword.StartedAt=previous;sword.CastRate=1.5;sword.Winding=true;
        return true;
    }

    void StartSpring(int seat,int tick,SpringRules r){
        var c=Electric[seat];var leap=Leaps[seat];
        c.Jump=r;
        leap.Release=tick;leap.Ready=tick+LeapTicks(r.Cooldown);leap.Flying=true;
        c.SpringRelease=sunriseClock;
        leap.Origin=Movement.OriginForPeer(seat);
        leap.Endpoint=Movement.TravelEndpoint(seat,leap.Origin+leap.Direction*(float)Math.Min(r.Range,leap.Range));
        if(LeapStatus!=null)LeapStatus(seat,seat,r.Cast.Object,r.Cast.Ability,LeapTicks(r.Duration),r.Duration,leap.Endpoint,leap.Direction);
    }

    internal float SpringSpeed(int seat){
        var c=Electric[seat];
        if(c==null || c.SpringHasteEnd<=sunriseClock)return 1;
        var r=c.Jump;
        return (float)(1+r.Haste*(c.SpringHasteEnd-sunriseClock)/r.HasteDuration);
    }
    void ConsumeSpring(int seat,int target,int tick,int ability){
        var c=Electric[seat];var r=c.Jump;
        c.SpringHasteEnd=0;c.SpringBashTick=tick;
        if(LeapStatusEnded!=null)LeapStatusEnded(r.Buff,seat);
        if(Array.IndexOf(equippedRites[seat],ElectricConduction)>=0){
            c.Shield+=electricRules.ConductionShield;c.ShieldEnd=tick+LeapTicks(electricRules.ConductionTime);
            if(AshkaStatus!=null)AshkaStatus(seat,seat,electricRules.Shield,ability,electricRules.ConductionTime,Movement.OriginForPeer(seat));
        }
        if(!IsAlive(target) || husks[target]!=null)return;
        var delta=Movement.OriginForPeer(target)-Movement.OriginForPeer(seat);
        var heading=delta.LengthSquared()>.000001f?delta.Normalized:ToNative(Swords[seat].Aim);
        AshkaKnockback(seat,target,heading,r.Push,ability,r.PushRange,r.PushSeconds);
        if(r.Slow!=0){
            vaultSlowEnds[target]=sunriseClock+r.SlowDuration;
            electricStaticEnd[target]=tick+LeapTicks(electricRules.StaticTime);
            if(AshkaStatus!=null){
                var position=Movement.OriginForPeer(target);
                AshkaStatus(seat,target,r.Slow,ability,r.SlowDuration,position);
                AshkaStatus(seat,target,r.Static,ability,electricRules.StaticTime,position);
            }
        }
    }
    void AdvanceSpring(int seat,int tick,LeapCast leap){
        var c=Electric[seat];var r=c.Jump;
        if(!leap.Flying)return;
        double age=sunriseClock-c.SpringRelease;
        Movement.AdvanceFlight(seat,leap.Origin,leap.Endpoint,(float)r.Position.At(age/r.Duration));
        if(age+.000001<r.Duration)return;
        leap.Flying=false;leap.Land=tick;
        if(LeapStatusEnded!=null)LeapStatusEnded(r.Cast.Object,seat);
        c.SpringHasteEnd=sunriseClock+r.HasteDuration;
        if(AshkaStatus!=null)AshkaStatus(seat,seat,r.Buff,r.Cast.Ability,r.HasteDuration,leap.Endpoint);
    }
}
