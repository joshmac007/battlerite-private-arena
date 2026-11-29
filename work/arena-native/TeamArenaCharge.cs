using System;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld
{
    internal sealed class ChargeCast
    {
        public bool Winding,Travelling,Waiting,Impacted;
        public int Start,Release,Impact,Finish,Ready,Companion=-1;
        public Vector2 Origin,Direction;
        public bool Active {get{return Winding || Travelling || Waiting;}}
    }
    internal ChargeCast[] Charges {get;private set;}
    public event Action<int,int,double> ChargeStopped;
    public event Action<int,int> ChargeGrabbed;

    // Cumulative distances for the unobstructed 14-unit original cast in
    // 240402-053145 at tick 11077, including the last fractional step.
    static readonly float[] chargeDistance={0,.6538f,1.3463f,2.0719f,2.8246f,3.5986f,4.3869f,
        5.1861f,5.9892f,6.7919f,7.5872f,8.3704f,9.1365f,9.8792f,10.5922f,11.2696f,
        11.9032f,12.4277f,12.8470f,13.1875f,13.4724f,13.7261f,13.9723f,14};

    bool RouteCharge(int seat,int tick,NativeTrainingInput sample)
    {
        var c=Charges[seat];
        if(c.Winding){
            if((sample.Pressed&InputFlags.Interrupt)!=0)c.Winding=false;
            else if(ValidChargeAim(sample.Direction))c.Direction=sample.Direction.Normalized;
            return true;
        }
        if(c.Active)return true;
        if((sample.Pressed&InputFlags.Ability7)==0)return false;
        if(tick<c.Ready || Leaps[seat].Locked(tick) || Defense[seat].Dashing ||
           Vitals.EnergyForPeer(seat)<bakko.ChargeCost || !ValidChargeAim(sample.Direction))return true;
        Combat.Cancel(seat);WarShout.Cancel(seat);Defense[seat].Cancel(tick);
        c.Winding=true;c.Impacted=false;c.Start=tick;c.Release=tick+LeapTicks(bakko.ChargeCast);
        c.Direction=sample.Direction.Normalized;
        return true;
    }
    static bool ValidChargeAim(Vector2 direction){
        float length=direction.Length();
        return length>.00001f && !float.IsInfinity(length);
    }
    void ChargeStatus(int owner,int target,int type,int ticks,double duration,Vector2 end)
    {
        if(LeapStatus!=null)
            LeapStatus(owner,target,type,bakko.ChargeAbility,ticks,duration,end,Charges[owner].Direction);
    }
    void EndChargeStatus(int type,int target){
        if(LeapStatusEnded!=null)LeapStatusEnded(type,target);
    }
    void ReleaseChargeTarget(ChargeCast c){
        if(c.Companion<0)return;
        EndChargeStatus(bakko.CarryObject,c.Companion);c.Companion=-1;
    }
    void AdvanceCharge(int owner,int tick)
    {
        var c=Charges[owner];
        if(!c.Active)return;
        if(!IsAlive(owner)){
            ReleaseChargeTarget(c);
            if(!c.Winding)EndChargeStatus(bakko.ChargeObject,owner);
            c.Winding=c.Travelling=c.Waiting=false;return;
        }
        if(c.Winding){
            if(tick<c.Release)return;
            c.Winding=false;
            if(!Vitals.TrySpendEnergy(owner,bakko.ChargeCost))return;
            c.Travelling=true;c.Ready=tick+LeapTicks(bakko.ChargeCooldown);
            c.Origin=Movement.OriginForPeer(owner);
            c.Finish=tick+(int)Math.Round((bakko.ChargeDuration+bakko.ChargeWait)*30);
            ChargeStatus(owner,owner,bakko.ChargeObject,c.Finish-tick,bakko.ChargeDuration,
                         c.Origin+c.Direction*(float)bakko.ChargeRange);
            return;
        }
        if(c.Waiting){
            if(!c.Impacted && tick>=c.Impact){ImpactCharge(owner,tick,c);c.Impacted=true;}
            if(tick>=c.Finish)c.Waiting=false;
            return;
        }
        var start=Movement.OriginForPeer(owner);
        int age=tick-c.Release;
        float distance=chargeDistance[Math.Min(age,chargeDistance.Length-1)]*(float)(bakko.ChargeRange/14);
        var wanted=c.Origin+c.Direction*distance;
        var end=Movement.DisplaceTo(owner,wanted);
        bool stop=(wanted-end).Length()>.003f;
        if(c.Companion>=0 && !IsAlive(c.Companion))ReleaseChargeTarget(c);
        bool alreadyCarrying=c.Companion>=0;
        var target=FirstChargeTarget(owner,c,start,end);
        if(target>=0){
            if(alreadyCarrying)stop=true;
            else{
                ApplyHit(owner,target,bakko.ChargeDamage,true,bakko.ChargeObject);
                if(IsAlive(target) && husks[target]==null){
                    c.Companion=target;CancelForDisplacement(target,tick);
                    double remainingCarry=bakko.ChargeDuration+bakko.ChargeDelay-age/30.0;
                    ChargeStatus(owner,target,bakko.CarryObject,c.Finish-tick,Math.Max(0,remainingCarry),end);
                    if(ChargeGrabbed!=null)ChargeGrabbed(owner,target);
                }else stop=true;
            }
        }
        if(c.Companion>=0){
            var hold=end+c.Direction*(float)bakko.ChargeOffset;
            var actual=Movement.DisplaceTo(c.Companion,hold);
            stop|=(hold-actual).Length()>.003f;
        }
        if(!stop && age<chargeDistance.Length-1)return;
        c.Travelling=false;c.Waiting=true;c.Impact=tick+LeapTicks(bakko.ChargeDelay);
        if(age<chargeDistance.Length-1){
            c.Finish=tick+LeapTicks(bakko.ChargeWait);
            if(ChargeStopped!=null)ChargeStopped(owner,c.Finish-tick,age/30.0);
        }
    }
    int FirstChargeTarget(int owner,ChargeCast c,Vector2 start,Vector2 end)
    {
        double span=(end-start).Length()+bakko.ChargeGrab;
        if(c.Companion>=0){start+=c.Direction*(float)bakko.ChargeOffset;}
        int found=-1;double best=double.PositiveInfinity;
        for(int i=0;i<teams.Length;i++){
            if(i==c.Companion || teams[i]==teams[owner] || !IsAlive(i) || Untargetable(i))continue;
            var offset=Movement.OriginForPeer(i)-start;
            double along=Vector2.Dot(offset,c.Direction),radius=bakko.ChargeRadius+Combat[i].Radius;
            double disc=radius*radius-Vector2.Dot(offset,offset)+along*along;
            if(disc<0)continue;
            double half=Math.Sqrt(disc),contact=Math.Max(0,along-half);
            if(along+half>=0 && contact<=span && contact<best){best=contact;found=i;}
        }
        return found;
    }
    void ImpactCharge(int owner,int tick,ChargeCast c)
    {
        int held=c.Companion;
        var center=Movement.OriginForPeer(owner);
        ReleaseChargeTarget(c);
        bool mammoth=Array.IndexOf(equippedRites[owner],StockBakkoRules.MammothStompRite)>=0;
        double stun=mammoth?bakko.MammothStun:bakko.ChargeStun;
        for(int i=0;i<teams.Length;i++){
            if(teams[i]==teams[owner] || !IsAlive(i) || Untargetable(i))continue;
            var pos=Movement.OriginForPeer(i);var delta=pos-center;float range=delta.Length();
            if(range>bakko.ChargeAreaRadius+Combat[i].Radius)continue;
            if(range>.0001f && Movement.WallDistance(center,delta.Normalized,range)<range-Combat[i].Radius)continue;
            ApplyHit(owner,i,bakko.ChargeAreaDamage,true,bakko.ChargeObject);
            if(!IsAlive(i) || husks[i]!=null)continue;
            CancelForDisplacement(i,tick);int duration=LeapTicks(stun);
            stunnedUntil[i]=Math.Max(stunnedUntil[i],tick+duration);
            ChargeStatus(owner,i,bakko.StunObject,duration,stun,pos);
            if(i==held)continue;
            var dir=range>.0001f?delta.Normalized:c.Direction;
            var endpoint=pos+dir*(float)bakko.ChargePushRange;
            int push=LeapTicks(bakko.ChargePushDuration);
            leapKnockbacks[i]=new LeapKnockback{Origin=pos,Endpoint=endpoint,Start=tick,End=tick+push,Curved=true};
            ChargeStatus(owner,i,bakko.LeapPush,push,bakko.ChargePushDuration,endpoint);
        }
    }
}
