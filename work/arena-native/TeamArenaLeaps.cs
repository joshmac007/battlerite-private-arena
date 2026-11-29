using System;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld
{
    internal sealed class LeapCast
    {
        public StockBakkoRules.LeapSkill Skill;
        public int Start,Release,Land,Finish,Ready,FistReady,ReboundStart;
        public Vector2 ReboundOrigin;
        public Vector2 Direction,Origin,Endpoint;
        public float Range;
        public double TravelSeconds,FistProgress;
        public int TravelDurationHundredths {get{return (int)Math.Floor(TravelSeconds*100+1e-7);}}
        public bool Winding,Flying,InterveneEndPending;
        public bool Locked(int tick){return Winding || tick<Finish;}
    }
    sealed class LeapKnockback
    {
        public int Start,End;
        public bool Curved,AllowCast;
        public float? PriorProgress;
        public int? MaceSource;
        public double DurationSeconds;
        public double? StartedSeconds;
        public Vector2 Origin,Endpoint;
    }
    internal LeapCast[] Leaps {get;private set;}
    LeapKnockback[] leapKnockbacks;
    int[] leapSlowUntil,incapUntil,fistSlowUntil;
    static int LeapTicks(double seconds){return (int)Math.Ceiling(seconds*30-1e-7);}
    void ResetLeaps()
    {
        Leaps=new LeapCast[teams.Length];leapKnockbacks=new LeapKnockback[teams.Length];
        leapSlowUntil=new int[teams.Length];incapUntil=new int[teams.Length];
        fistSlowUntil=new int[teams.Length];
        for(int i=0;i<teams.Length;i++)Leaps[i]=new LeapCast();
        Vitals.DirectHealthLost+=BreakIncapacitate;
    }
    void BreakIncapacitate(int target,int tick)
    {
        if(incapUntil[target]<=tick)return;
        incapUntil[target]=tick;
        if(LeapStatusEnded!=null)LeapStatusEnded(bakko.StompIncapacitate,target);
    }
    public event Action<int,int,int,int,int,double,Vector2,Vector2> LeapStatus;
    public event Action<int,int> LeapStatusEnded;
    internal event Action<int,int,Vector2,Vector2> SearingDestination;
    internal event Action<int,bool> FistDashEnded;
    static bool AimSearing(LeapCast cast,NativeTrainingInput input)
    {
        float length=input.Direction.Length();
        if(!(length>.0001f) || float.IsInfinity(length))return false;
        if(input.HasAimLength){
            if(float.IsNaN(input.AimLength) || float.IsInfinity(input.AimLength))return false;
            cast.Range=Math.Max(0,input.AimLength);
        }
        cast.Direction=input.Direction.Normalized;
        return true;
    }
    bool RouteSearing(int seat,int tick,NativeTrainingInput input)
    {
        var c=Leaps[seat];
        if(c.Winding && (input.Pressed&InputFlags.Interrupt)!=0){c.Winding=false;return true;}
        if(c.Locked(tick))return true;
        bool space=(input.Pressed&InputFlags.Ability3)!=0;
        bool ex=(input.Pressed&InputFlags.EXAbility1)!=0 || (space && (input.Held&InputFlags.EX)!=0);
        bool fist=(input.Pressed&InputFlags.Ability5)!=0 && !space && !ex && (input.Held&InputFlags.EX)==0;
        if(!space && !ex && !fist)return false;
        var skill=fist?ashkaRules.Fist:ex?ashkaRules.SearingFire:ashkaRules.Searing;
        if(tick<(fist?c.FistReady:c.Ready) || Vitals.EnergyForPeer(seat)<skill.Cost)return true;
        c.Range=(float)skill.Range;
        if(!AimSearing(c,input))return true;
        Ashka[seat].Cancel();
        Ashka[seat].RecordCommand();
        c.Skill=skill;c.Start=tick;c.Finish=0;c.ReboundStart=0;
        // Molten Fist advances the observed cast timer by .05 per input tick, including the first.
        c.Release=tick+(fist?(int)Math.Ceiling(skill.Cast/.05-1e-7)-1:LeapTicks(skill.Cast));c.Winding=true;
        return true;
    }
    void GrantBlaze(int seat,int tick,int rite,int ability){
        if(Array.IndexOf(equippedRites[seat],rite)<0)return;
        Ashka[seat].EmpowerFireball(tick);
        if(AshkaStatus!=null)AshkaStatus(seat,seat,ashkaRules.BlazeBuff,ability,ashkaRules.BlazeDuration,Movement.OriginForPeer(seat));
    }
    void AdvanceMoltenFist(int seat,int tick,LeapCast c)
    {
        var skill=ashkaRules.Fist;
        if(c.Winding && tick>=c.Release){
            c.Winding=false;c.Flying=true;c.FistReady=tick+LeapTicks(skill.Cooldown);Ashka[seat].RecordRelease();
            c.Origin=Movement.OriginForPeer(seat);c.Endpoint=c.Origin+c.Direction*(float)skill.Range;
            c.Finish=tick+LeapTicks(skill.Flight);c.FistProgress=0;
            if(LeapStatus!=null)LeapStatus(seat,seat,skill.Object,skill.Ability,c.Finish-tick,skill.Flight,c.Endpoint,c.Direction);
        }
        if(!c.Flying || tick<=c.Release)return;
        if(c.ReboundStart!=0){
            float age=(float)((tick-c.ReboundStart)/(30*ashkaRules.FistLaunchDuration));
            Movement.AdvanceFlight(seat,c.ReboundOrigin,c.Origin,age);
            if(tick>=c.Finish)c.Flying=false;
            return;
        }
        double t=Math.Min(1,(tick-c.Release)/(30*skill.Flight));
        double progress=t*t*(3-2*t);
        bool wallStop;
        var position=Movement.AdvanceDash(seat,c.Direction*(float)((progress-c.FistProgress)*skill.Range),
            ashkaRules.FistWallAngle,out wallStop);
        c.FistProgress=progress;
        for(int other=0;other<teams.Length;other++){
            var shield=RadiantShields[other];
            if(shield==null || !shield.Active || teams[other]==teams[seat] || !IsAlive(other))continue;
            var offset=Movement.OriginForPeer(other)-position;
            float distance=offset.Length();
            if(distance>ashkaRules.SpellRadius+Combat[other].Radius || Vector2.Dot(c.Direction,offset)<=0)continue;
            if(Movement.WallDistance(position,offset.Normalized,distance)<distance-Combat[other].Radius)continue;
            if(!shield.AbsorbMelee(offset*-1))continue;
            GrantBlaze(seat,tick,StockAshkaRules.MoltenCoreRite,skill.Ability);
            if(FistDashEnded!=null)FistDashEnded(seat,false);
            c.Flying=false;c.Finish=tick;return;
        }
        bool hit=false;
        double minDot=Math.Cos(ashkaRules.FistAngle*Math.PI/360);
        for(int other=0;other<teams.Length;other++){
            if(teams[other]==teams[seat] || !IsAlive(other) || Untargetable(other))continue;
            var target=Movement.OriginForPeer(other);var delta=target-position;float distance=delta.Length();
            if(distance>ashkaRules.SpellRadius+Combat[other].Radius)continue;
            var radial=distance>.0001f?delta.Normalized:c.Direction;
            if(Vector2.Dot(c.Direction,radial)<minDot || Movement.WallDistance(position,radial,distance)<distance-Combat[other].Radius)continue;
            if(husks[other]!=null){hit=true;continue;}
            var push=target+c.Direction*(float)ashkaRules.FistPushRange;
            leapKnockbacks[other]=new LeapKnockback{Start=tick,End=tick+LeapTicks(ashkaRules.FistPushDuration),
                Origin=target,Endpoint=push,Curved=true,DurationSeconds=ashkaRules.FistPushDuration};
            CancelForDisplacement(other,tick);fistSlowUntil[other]=tick+LeapTicks(ashkaRules.FistSlowDuration);
            if(AshkaStatus!=null){
                AshkaStatus(seat,other,ashkaRules.FistPush,skill.Ability,ashkaRules.FistPushDuration,push);
                AshkaStatus(seat,other,ashkaRules.FistSlow,skill.Ability,ashkaRules.FistSlowDuration,target);
            }
            hit=true;
        }
        if(hit || tick>=c.Finish || wallStop)GrantBlaze(seat,tick,StockAshkaRules.MoltenCoreRite,skill.Ability);
        if(hit){
            Vitals.GainEnergy(seat,ashkaRules.FistGain);
            if(FistDashEnded!=null)FistDashEnded(seat,true);
            c.ReboundStart=tick;c.ReboundOrigin=position;c.Finish=tick+LeapTicks(ashkaRules.FistLaunchDuration);
            if(LeapStatus!=null)LeapStatus(seat,seat,ashkaRules.FistLaunch,skill.Ability,c.Finish-tick,
                ashkaRules.FistLaunchDuration,c.Origin,c.Direction*-1);
        }else if(tick>=c.Finish || wallStop){
            if(FistDashEnded!=null)FistDashEnded(seat,false);
            c.Flying=false;c.Finish=tick;
        }
    }
    void AdvanceSearing(int seat,int tick,LeapCast c)
    {
        var skill=c.Skill;
        if(c.Winding && tick>=c.Release){
            c.Winding=false;
            if(!Vitals.TrySpendEnergy(seat,skill.Cost))return;
            Ashka[seat].RecordRelease();
            c.Flying=true;c.Ready=tick+LeapTicks(skill.Cooldown);
            c.Origin=Movement.OriginForPeer(seat);c.Endpoint=c.Origin+c.Direction*c.Range;
            c.Finish=tick+LeapTicks(skill.Wait+skill.Flight);
            if(LeapStatus!=null)LeapStatus(seat,seat,skill.Object,skill.Ability,c.Finish-tick,skill.Flight,c.Endpoint,c.Direction);
        }
        if(!c.Flying)return;
        int depart=c.Release+LeapTicks(skill.Wait);
        if(tick<depart)return;
        if(tick==depart){
            double distance=Math.Min(skill.Range,Math.Max(ashkaRules.MinFlightRange,c.Range));
            var requested=c.Origin+c.Direction*(float)distance;
            c.Endpoint=Movement.TravelEndpoint(seat,requested);
            if((c.Endpoint-requested).LengthSquared()>.000001f)
                distance=Math.Min(distance,(c.Endpoint-c.Origin).Length());
            double fraction=(distance-ashkaRules.MinFlightRange)/(skill.Range-ashkaRules.MinFlightRange);
            c.TravelSeconds=ashkaRules.MinFlightDuration+fraction*(skill.Flight-ashkaRules.MinFlightDuration);
            c.Finish=c.Land=depart+LeapTicks(c.TravelSeconds);
            if(SearingDestination!=null)SearingDestination(seat,c.Land-tick,c.Endpoint,c.Direction);
        }
        float progress=(float)Math.Min(1,(tick-depart)/(30*c.TravelSeconds));
        var center=Movement.AdvanceFlight(seat,c.Origin,c.Endpoint,progress);
        if(tick>=c.Land){c.Flying=false;LandLeap(seat,tick,c,center);}
    }
    bool RouteLeap(int seat,int tick,NativeTrainingInput input)
    {
        var c=Leaps[seat];
        if(c.Winding && (input.Pressed&InputFlags.Interrupt)!=0){c.Winding=false;return true;}
        bool space=(input.Pressed&InputFlags.Ability3)!=0;
        bool ex=(input.Pressed&InputFlags.EXAbility1)!=0 || (space && (input.Held&InputFlags.EX)!=0);
        if(!space && !ex)return c.Locked(tick);
        if(c.Locked(tick) || tick<c.Ready || Defense[seat].Dashing)return true;
        var skill=ex?bakko.Stomp:bakko.Leap;
        if(Vitals.EnergyForPeer(seat)<skill.Cost)return true;
        float distance=input.HasAimLength?input.AimLength:(float)skill.Range;
        float headingLength=input.Direction.Length();
        if(float.IsNaN(distance) || float.IsInfinity(distance) || float.IsNaN(headingLength) ||
           float.IsInfinity(headingLength) || headingLength<.0001f)return true;
        Combat.Cancel(seat);WarShout.Cancel(seat);Defense[seat].Cancel(tick);
        c.Skill=skill;c.Start=tick;c.Release=tick+LeapTicks(skill.Cast);c.Winding=true;
        c.Direction=input.Direction.Normalized;c.Range=(float)Math.Max(0,Math.Min(distance,skill.Range));
        return true;
    }
    void AdvanceLeaps(int tick)
    {
        for(int seat=0;seat<teams.Length;seat++){
            var push=leapKnockbacks[seat];
            if(push!=null){
                float age=push.DurationSeconds>0?(float)((tick-push.Start)/(30*push.DurationSeconds)):(float)(tick-push.Start)/(push.End-push.Start);
                if(push.StartedSeconds.HasValue)
                    age=push.DurationSeconds>0?(float)((sunriseClock-push.StartedSeconds.Value)/push.DurationSeconds):1;
                float pushProgress=push.Curved?(float)WallKnockbackProgress(age,1):Math.Min(1,age);
                var requested=push.Origin+(push.Endpoint-push.Origin)*pushProgress;
                if(push.PriorProgress.HasValue){
                    requested=Movement.OriginForPeer(seat)+(push.Endpoint-push.Origin)*(pushProgress-push.PriorProgress.Value);
                    push.PriorProgress=pushProgress;
                }
                var actual=Movement.DisplaceTo(seat,requested);
                if(push.MaceSource.HasValue && (actual-requested).LengthSquared()>.0001f){
                    leapKnockbacks[seat]=null;PinMace(push.MaceSource.Value,seat,tick,actual);
                }else if(push.StartedSeconds.HasValue?age>=.999999f:tick>=push.End)leapKnockbacks[seat]=null;
            }
            var c=Leaps[seat];
            if(!IsAlive(seat)){c.Winding=false;c.Flying=false;c.Finish=0;continue;}
            if(Electric[seat]!=null){AdvanceSpring(seat,tick,c);continue;}
            if(Swords[seat]!=null && Swords[seat].Heavenly!=null){AdvanceHeavenly(seat,tick,c);continue;}
            if(Sunrise[seat]!=null || Mirrors[seat]!=null)continue;
            if(Hammers[seat]!=null && c.Skill!=null){AdvanceIntervene(seat,tick,c);continue;}
            if(Ashka[seat]!=null && c.Skill!=null){
                if(c.Skill==ashkaRules.Fist)AdvanceMoltenFist(seat,tick,c);
                else AdvanceSearing(seat,tick,c);
                continue;
            }
            if(c.Winding && tick>=c.Release){
                c.Winding=false;
                if(!Vitals.TrySpendEnergy(seat,c.Skill.Cost))continue;
                c.Flying=true;c.Ready=tick+LeapTicks(c.Skill.Cooldown);
                c.Land=tick+LeapTicks(c.Skill.Flight);
                // Original Valiant Leap persists 37 ticks and War Stomp 30.
                c.Finish=tick+(int)Math.Floor((c.Skill.Flight+c.Skill.Wait)*30+.00001);
                c.Origin=Movement.OriginForPeer(seat);c.Endpoint=c.Origin+c.Direction*c.Range;
                if(LeapStatus!=null)LeapStatus(seat,seat,c.Skill.Object,c.Skill.Ability,c.Finish-tick,
                    c.Skill.Flight,c.Endpoint,c.Direction);
            }
            if(!c.Flying || tick==c.Release)continue;
            // Horizontal progress matches original Mount Araz release 2695:
            // decelerating steps reach 0.563 at +10 and 0.896 at +20.
            double steps=c.Skill.Flight*30,ageTicks=Math.Min(steps,tick-c.Release);
            float progress=(float)Math.Min(1,ageTicks*(2*steps-1-ageTicks)/(steps*(steps-1)));
            var center=Movement.DisplaceTo(seat,c.Origin+(c.Endpoint-c.Origin)*progress);
            if(tick<c.Land)continue;
            c.Flying=false;LandLeap(seat,tick,c,center);
        }
    }
    void LandLeap(int owner,int tick,LeapCast c,Vector2 center)
    {
        bool hit=false;
        bool pure=Ashka[owner]!=null && c.Skill==ashkaRules.SearingFire;
        if(Ashka[owner]!=null)GrantBlaze(owner,tick,StockAshkaRules.BlazeRite,c.Skill.Ability);
        if(Ashka[owner]!=null && Array.IndexOf(equippedRites[owner],StockAshkaRules.FireWardRite)>=0){
            Ashka[owner].GrantWard(tick);
            if(AshkaStatus!=null)AshkaStatus(owner,owner,ashkaRules.WardBuff,c.Skill.Ability,ashkaRules.WardDuration,center);
        }
        if(pure){
            Ashka[owner].EnterPureFire(tick);
            if(AshkaStatus!=null)AshkaStatus(owner,owner,ashkaRules.PureBuff,c.Skill.Ability,ashkaRules.PureDuration,center);
        }
        for(int target=0;target<teams.Length;target++){
            if(teams[target]==teams[owner] || !IsAlive(target) || Untargetable(target))continue;
            var pos=Movement.OriginForPeer(target);
            var delta=pos-center;float range=delta.Length();
            bool damage=range<=c.Skill.Radius+Combat[target].Radius;
            bool push=pure && range<=ashkaRules.PurePushRadius+Combat[target].Radius;
            if(!damage && !push)continue;
            if(range>.0001f && Movement.WallDistance(center,delta.Normalized,range)<range-Combat[target].Radius)continue;
            if(damage){ApplyHit(owner,target,c.Skill.Damage,true,c.Skill.Object);hit=true;}
            if(push && IsAlive(target)){
                var direction=range>.0001f?delta.Normalized:c.Direction;
                AshkaKnockback(owner,target,direction,ashkaRules.PurePush,c.Skill.Ability,ashkaRules.PurePushRange,ashkaRules.PurePushDuration);
            }
            if(Ashka[owner]!=null)continue;
            if(!IsAlive(target) || husks[target]!=null)continue;
            CancelForDisplacement(target,tick);
            if(c.Skill==bakko.Stomp){
                int duration=LeapTicks(bakko.StompIncapacitateDuration);
                incapUntil[target]=tick+duration;
                if(LeapStatus!=null)LeapStatus(owner,target,bakko.StompIncapacitate,c.Skill.Ability,duration,
                    bakko.StompIncapacitateDuration,pos,c.Direction);
            }else{
                var dir=range>.0001f?delta.Normalized:c.Direction;
                var end=pos+dir*(float)bakko.LeapPushRange;
                int pushTicks=LeapTicks(bakko.LeapPushDuration),slow=LeapTicks(bakko.LeapSlowDuration);
                leapKnockbacks[target]=new LeapKnockback{Start=tick,End=tick+pushTicks,Origin=pos,Endpoint=end};
                leapSlowUntil[target]=tick+slow;
                if(LeapStatus!=null){
                    LeapStatus(owner,target,bakko.LeapPush,c.Skill.Ability,pushTicks,bakko.LeapPushDuration,end,dir);
                    LeapStatus(owner,target,bakko.LeapSlow,c.Skill.Ability,slow,bakko.LeapSlowDuration,pos,dir);
                }
            }
        }
        if(hit && c.Skill==bakko.Leap)Vitals.GainEnergy(owner,bakko.LeapEnergy);
        if(hit && ashkaRules!=null && c.Skill==ashkaRules.Searing)Vitals.GainEnergy(owner,ashkaRules.FlightGain);
    }
}
