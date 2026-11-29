using System;
using System.Collections.Generic;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld {
    internal const int Snowstorm=71286338,ArcticCloak=1765452764;
    internal sealed class FlashRules {
        internal readonly int Ability,Throw,Area,Frozen,Pulses,Energy;
        internal readonly double Cast,Post,Cooldown,Range,Radius,Flight,Damage,Frost,Shell,FreezeTime;
        internal readonly double Lifetime,PulseDamage,PulseFrost,CloakShield,Move,MoveIn,MoveOut;
        internal FlashRules(int ability,Func<int,string,double> read){
            Ability=ability;Throw=(int)read(ability,"CastObject");Area=(int)read(Throw,"ObjectType");Frozen=(int)read(Throw,"DebuffType2");
            Cast=read(ability,"CastTime");Post=read(ability,"PostCastTime");Cooldown=read(ability,"Cooldown");
            Range=read(Throw,"MaxRange");Radius=read(Throw,"Radius");Flight=read(Throw,"TimeUntilHitMax");Damage=read(Throw,"Damage");
            Energy=checked((int)read(Throw,"EnergyGain"));Frost=read(Throw,"DebuffFrost");Shell=read(Throw,"DebuffShield");FreezeTime=read(Throw,"DebuffDuration2");
            Lifetime=read(Area,"Duration");PulseDamage=read(Area,"Damage");Pulses=(int)read(Area,"TickCount");PulseFrost=read(Area,"DebuffFactor");
            CloakShield=read(ArcticCloak,"ShieldAmount");Move=read(ability,"MoveSpeedFractionCasting");
            MoveIn=read(ability,"MoveSpeedFractionInDuration");MoveOut=read(ability,"MoveSpeedFractionOutDuration");
        }
    }
    internal sealed class FrostStar {
        internal int Owner,Pulses;
        internal double Released,AreaStart;
        internal bool Landed;
        internal Vector2 Origin,Center;
    }
    sealed class FrozenState {internal int StartTick;internal double End,Remaining;}
    readonly List<FrostStar> stars=new List<FrostStar>();
    FrozenState[] frozen;
    internal event Action<FrostStar,int,bool> FlashObject;
    void ResetFlashFreeze(){
        if(frozen!=null)for(int i=0;i<frozen.Length;i++)if(IsFrozen(i))EndFrozen(i,0);
        if(FlashObject!=null)foreach(var star in stars)
            FlashObject(star,star.Landed?frostRules.Flash.Area:frostRules.Flash.Throw,false);
        stars.Clear();
        frozen=new FrozenState[teams.Length];
    }
    internal bool IsFrozen(int seat){return frozen[seat]!=null;}
    internal double FrozenShield(int seat){return IsFrozen(seat)?frozen[seat].Remaining:0;}
    void ReleaseStar(int seat,int tick){
        var c=Frost[seat];var r=frostRules.Flash;
        c.Winding=false;c.Release=c.Clock;c.PostEnd=c.Clock+r.Post;c.FlashReadyAt=c.PostEnd+r.Cooldown;
        c.FlashReadyTick=tick+LeapTicks(r.Cooldown+r.Post);
        var origin=Movement.OriginForPeer(seat);
        var star=new FrostStar{Owner=seat,Origin=origin,Center=origin+c.GroundAim*(float)Math.Min(r.Range,c.AimLength),Released=c.Clock};
        stars.Add(star);if(FlashObject!=null)FlashObject(star,r.Throw,true);
    }
    void EndFrozen(int target,int reason){
        frozen[target]=null;
        if(RootStatusEnded!=null)RootStatusEnded(target,frostRules.Flash.Frozen,reason);
    }
    double AbsorbFrozen(int target,double damage){
        var f=frozen[target];
        if(f==null || damage<=0 || damageType==frostRules.Flash.Area)return damage;
        var absorbed=Math.Min(f.Remaining,damage);f.Remaining-=absorbed;
        if(f.Remaining<=.000001)EndFrozen(target,-194620140);
        return damage-absorbed;
    }
    void StarContact(FrostStar star,int tick,double clock,bool pulse){
        var r=frostRules.Flash;
        bool cloak=Array.IndexOf(equippedRites[star.Owner],ArcticCloak)>=0;
        for(int seat=0;seat<teams.Length;seat++){
            if(!IsAlive(seat) || Untargetable(seat) || (Movement.OriginForPeer(seat)-star.Center).Length()>r.Radius+Combat[seat].Radius)continue;
            if(teams[seat]==teams[star.Owner]){
                if(cloak && !pulse)ApplyPrism(star.Owner,seat,r.Ability,r.CloakShield,clock);
                continue;
            }
            bool chilled=chills[seat]!=null,wasFrozen=IsFrozen(seat);
            if(pulse)ApplyStatusDamage(star.Owner,seat,tick,r.Area,r.PulseDamage);
            else{
                ApplyHit(star.Owner,seat,r.Damage,true,r.Throw);
                Vitals.GainEnergy(star.Owner,r.Energy);
            }
            if(!IsAlive(seat) || husks[seat]!=null || wasFrozen)continue;
            if(pulse || !chilled)AddChill(star.Owner,seat,r.Ability,pulse?r.PulseFrost:r.Frost,clock);
            else{
                frozen[seat]=new FrozenState{StartTick=tick,End=clock+r.FreezeTime,Remaining=r.Shell};
                CancelForDisplacement(seat,tick);
                if(AshkaStatus!=null)AshkaStatus(star.Owner,seat,r.Frozen,r.Ability,r.FreezeTime,Movement.OriginForPeer(seat));
            }
        }
    }
    void AdvanceStars(int tick,double clock,double previous){
        var r=frostRules.Flash;
        for(int i=0;i<frozen.Length;i++){
            if(frozen[i]==null)continue;
            if(tick>frozen[i].StartTick && chills[i]!=null)EndChill(i);
            if(!IsAlive(i) || clock+.000001>=frozen[i].End)EndFrozen(i,IsAlive(i)?-1194366619:0);
        }
        for(int i=0;i<stars.Count;){
            var star=stars[i];
            if(!star.Landed && clock+.000001>=star.Released+r.Flight){
                if(FlashObject!=null)FlashObject(star,r.Throw,false);
                StarContact(star,tick,clock,false);
                if(Array.IndexOf(equippedRites[star.Owner],Snowstorm)<0){stars.RemoveAt(i);continue;}
                star.Landed=true;star.AreaStart=previous;
                if(FlashObject!=null)FlashObject(star,r.Area,true);
            }
            while(star.Landed && star.Pulses<r.Pulses && clock+.000001>=star.AreaStart+(star.Pulses+1)*r.Lifetime/r.Pulses){
                StarContact(star,tick,clock,true);star.Pulses++;
            }
            if(star.Pulses==r.Pulses){
                if(FlashObject!=null)FlashObject(star,r.Area,false);
                stars.RemoveAt(i);
            }else i++;
        }
    }
}
