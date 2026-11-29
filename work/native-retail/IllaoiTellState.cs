using System;

// Host tick deadlines for the private Illaoi matchup. The same cue history is
// applied on both peers, regardless of which champion the local player owns.
internal sealed class IllaoiTellState
{
    internal const int Vessel=1, Empowered=2;
    internal int VesselUntil, EmpoweredUntil, RootUntil, StepReady;

    internal static float SecondsLeft(int deadline,int latest) {
        return Math.Max(0,deadline-latest)/30f;
    }
    internal static int LaneStyle(VesperCue cue) {
        return cue.Marks==Vessel || cue.Marks==Empowered?cue.Marks:0;
    }
    internal static bool UsesHostClock(VesperCue.Action kind) {
        return kind==VesperCue.Action.IdolStrike || kind==VesperCue.Action.IdolImpact ||
            kind==VesperCue.Action.SpiritAnchor || kind==VesperCue.Action.SpiritSpent ||
            kind==VesperCue.Action.WallAnchor || kind==VesperCue.Action.LessonCall ||
            kind==VesperCue.Action.LessonSlam || kind==VesperCue.Action.IdolCall ||
            kind==VesperCue.Action.IdolSlam || kind==VesperCue.Action.TentacleCall ||
            kind==VesperCue.Action.TentacleCoil || kind==VesperCue.Action.TentacleSlam ||
            kind==VesperCue.Action.SpiritLine || kind==VesperCue.Action.SoulClaim ||
            kind==VesperCue.Action.IdolsWake || kind==VesperCue.Action.WakeInner ||
            kind==VesperCue.Action.WakeOuter || kind==VesperCue.Action.BreakerStep;
    }
    internal void Observe(VesperCue cue) {
        switch(cue.Kind) {
            case VesperCue.Action.SpiritSpent:
                if(cue.Marks==Vessel) VesselUntil=cue.Tick+cue.DurationTicks;
                break;
            case VesperCue.Action.LessonCall:
                if(cue.Marks==Vessel) VesselUntil=0;
                break;
            case VesperCue.Action.WallAnchor:
                if(cue.Marks==Empowered) {
                    EmpoweredUntil=cue.Tick+cue.DurationTicks;
                    RootUntil=Math.Max(RootUntil,EmpoweredUntil);
                    StepReady=Math.Min(StepReady,cue.Tick+45);
                } else {
                    RootUntil=cue.Tick+cue.DurationTicks;
                    EmpoweredUntil=0;
                }
                break;
            case VesperCue.Action.BreakerStep:
                StepReady=cue.Tick+(cue.Tick<EmpoweredUntil?45:120);
                break;
        }
    }
    internal void Clear() {VesselUntil=EmpoweredUntil=RootUntil=StepReady=0;}
}
