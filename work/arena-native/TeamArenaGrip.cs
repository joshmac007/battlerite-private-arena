using System;
using MathCore;

internal sealed partial class TeamArenaWorld
{
    internal sealed class GripMotion {
        internal Vector2 Start,End;
        internal double Clock,Duration,Blend,Previous;
    }
    readonly RetailCurve gripCurve,gripCurve2;
    GripMotion[] championGrips;
    internal event Action<int,int,GripMotion> GripStarted;
    internal event Action<int,bool> GripEnded;
    internal bool BeingGripped(int seat){return championGrips[seat]!=null;}

    GripMotion MakeGrip(int caster,Vector2 position,double targetRadius,double clock){
        var delta=Movement.OriginForPeer(caster)-position;
        double gap=delta.Length();
        var heading=gap>.00001?delta.Normalized:-ToNative(Thorn[caster].Heading);
        double distance=Math.Min(thornRules.GripMaxRange,gap-thornRules.MapRadius-targetRadius);
        if(distance<0)heading=-heading;
        double travel=Math.Min(Math.Abs(distance),Combat.Terrain(FromNative(position),FromNative(heading),Math.Abs(distance)));
        double signed=distance<0?-travel:travel;
        return new GripMotion{Start=position,End=position+heading*(float)travel,Clock=clock,
            Duration=thornRules.GripBaseSeconds+signed*thornRules.GripSecondsPerUnit,
            Blend=Math.Min(1,signed/Thorn[caster].Current.GripBlendDistance)};
    }
    double GripProgress(double ageFraction,double blend){
        return gripCurve.At(ageFraction)*blend+gripCurve2.At(ageFraction)*(1-blend);
    }
    void StartChampionGrip(int caster,int target,double clock){
        if(!IsAlive(target) || husks[target]!=null)return;
        if(BeingGripped(target))EndChampionGrip(target,false);
        var grip=MakeGrip(caster,Movement.OriginForPeer(target),Movement.RadiusForPeer(target),clock);
        championGrips[target]=grip;
        if(GripStarted!=null)GripStarted(caster,target,grip);
    }
    void EndChampionGrip(int target,bool natural){
        championGrips[target]=null;
        if(GripEnded!=null)GripEnded(target,natural);
    }
    void AdvanceChampionGrips(double clock){
        for(int seat=0;seat<championGrips.Length;seat++){
            var grip=championGrips[seat];if(grip==null)continue;
            if(!IsAlive(seat)){EndChampionGrip(seat,false);continue;}
            double elapsed=clock-grip.Clock,progress=GripProgress(elapsed/grip.Duration,grip.Blend);
            // Apply the motion increment so a target's own travel can run on the same tick.
            var from=Movement.OriginForPeer(seat);
            Movement.DisplaceTo(seat,from+(grip.End-grip.Start)*(float)(progress-grip.Previous));
            grip.Previous=progress;
            if(elapsed+.000001>=grip.Duration)EndChampionGrip(seat,true);
        }
    }
}
