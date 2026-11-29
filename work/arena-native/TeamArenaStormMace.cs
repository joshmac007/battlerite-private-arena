using System;
using MathCore;

internal sealed partial class TeamArenaWorld {
    internal const int Thunderbolt=1782477926;
    internal sealed class MaceRules {
        internal HammerSkill Cast;
        internal int Push,MarkedPush,WallIncap,ThunderboltDamage;
        internal double ThunderboltDuration;
        internal double Offset,Range,Speed,Radius,Cooldown,PushDistance,MarkedDistance,PushTime,MarkedTime,IncapTime;

        internal static MaceRules Load(int hero,Func<int,string,double> value,Func<int,string,string,double> field,Func<int,string,string> constant){
            int ability=(int)value(hero,"Ability2"),shot=(int)value(ability,"CastObject");
            double forward=double.Parse(constant(shot,"SpawnOffset").Split(' ')[1],System.Globalization.CultureInfo.InvariantCulture);
            return new MaceRules{Cast=new HammerSkill{Ability=ability,Object=shot,Cast=value(ability,"CastTime"),
                    Post=value(ability,"PostCastTime"),MoveFraction=value(ability,"MoveSpeedFractionCasting"),
                    Damage=(int)value(shot,"Damage"),Gain=(int)value(shot,"EnergyGain")},
                Offset=forward,Range=value(shot,"Range")-forward,Speed=value(shot,"Speed"),Radius=field(shot,"States","SpellCollisionRadius"),
                Cooldown=value(ability,"Cooldown"),Push=(int)value(shot,"KnockbackType"),MarkedPush=(int)value(shot,"KnockbackTypeStatic"),
                PushTime=value(shot,"KnockbackDuration"),MarkedTime=value(shot,"KnockbackDurationStatic"),PushDistance=value(shot,"KnockbackRange"),
                MarkedDistance=value(shot,"KnockbackRangeStatic"),WallIncap=(int)value(shot,"WallCollisionBuffType"),IncapTime=value(shot,"WallCollisionBuffDuration"),
                ThunderboltDamage=(int)value(Thunderbolt,"BonusDamage"),ThunderboltDuration=value(Thunderbolt,"BonusDuration")};
        }
    }

    void ReleaseMace(int seat,int tick){
        var r=electricRules.Mace;
        var heading=Swords[seat].Aim;
        var origin=FromNative(Movement.OriginForPeer(seat))+heading*r.Offset;
        Electric[seat].MaceReady=tick+LeapTicks(r.Cooldown);
        var shot=new ArenaBolt{Ability=r.Cast.Ability,Type=r.Cast.Object,Source=seat,Origin=origin,Position=origin,
            Heading=heading,Range=r.Range,Speed=r.Speed,Radius=r.Radius,Started=sunriseClock};
        bolts.Add(shot);
        if(BoltCreated!=null)BoltCreated(shot);
    }

    void HitMace(ArenaBolt shot,int target,int tick){
        int source=shot.Source;
        var r=electricRules.Mace;
        bool marked=electricStaticEnd[target]>tick;
        bool thunderbolt=marked && Array.IndexOf(equippedRites[source],Thunderbolt)>=0;
        ApplyHit(source,target,r.Cast.Damage+(thunderbolt?r.ThunderboltDamage:0),true,shot.Type);
        Vitals.GainEnergy(source,r.Cast.Gain);
        if(!IsAlive(target) || husks[target]!=null)return;
        var origin=Movement.OriginForPeer(target);
        var end=origin+ToNative(shot.Heading)*(float)(marked?r.MarkedDistance:r.PushDistance);
        double duration=marked?r.MarkedTime:r.PushTime;
        if(marked){
            electricStaticEnd[target]=tick;
            if(LeapStatusEnded!=null)LeapStatusEnded(electricRules.Static,target);
            CancelForDisplacement(target,tick);
        }else{
            electricStaticEnd[target]=tick+LeapTicks(electricRules.StaticTime);
            if(AshkaStatus!=null)AshkaStatus(source,target,electricRules.Static,r.Cast.Ability,electricRules.StaticTime,origin);
        }
        leapKnockbacks[target]=new LeapKnockback{Start=tick,End=tick+LeapTicks(duration),Origin=origin,Endpoint=end,
            DurationSeconds=duration,Curved=true,AllowCast=!marked,MaceSource=marked?(int?)source:null};
        if(AshkaStatus!=null)AshkaStatus(source,target,marked?r.MarkedPush:r.Push,r.Cast.Ability,duration,end);
    }

    void PinMace(int source,int target,int tick,Vector2 position){
        var r=electricRules.Mace;
        if(LeapStatusEnded!=null)LeapStatusEnded(r.MarkedPush,target);
        CancelForDisplacement(target,tick);
        double duration=r.IncapTime+(Array.IndexOf(equippedRites[source],Thunderbolt)>=0?r.ThunderboltDuration:0);
        // Storm Mace and War Stomp apply the same retail Incapacitate status.
        incapUntil[target]=tick+LeapTicks(duration);
        if(AshkaStatus!=null)AshkaStatus(source,target,r.WallIncap,r.Cast.Ability,duration,position);
    }
}
