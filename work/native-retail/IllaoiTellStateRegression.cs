using System;
using System.Collections.Generic;

internal static class IllaoiTellStateRegression
{
    static VesperCue Cue(VesperCue.Action action,int tick,int marks,int duration,int sequence) {
        return new VesperCue{Actor=200,Kind=action,Tick=tick,Marks=marks,DurationTicks=duration,Sequence=sequence,Floor=1};
    }
    static void Check(bool condition,string detail) {
        if(!condition) throw new InvalidOperationException(detail);
    }
    static void Main() {
        var state=new IllaoiTellState();
        state.Observe(Cue(VesperCue.Action.WallAnchor,90,0,240,1));
        state.Observe(Cue(VesperCue.Action.BreakerStep,100,0,34,2));
        Check(state.StepReady==220,"regular Step lasts 120");
        state.Observe(Cue(VesperCue.Action.WallAnchor,111,2,120,3));
        Check(state.EmpoweredUntil==231 && state.RootUntil==330 && state.StepReady==156,"Wake preserves root and clamps previous Step");
        state.Observe(Cue(VesperCue.Action.BreakerStep,156,0,34,4));
        Check(state.StepReady==201,"empowered Step lasts 45");
        state.Observe(Cue(VesperCue.Action.BreakerStep,231,0,34,5));
        Check(state.StepReady==351,"Step sampled at exact buff expiry");
        state.Observe(Cue(VesperCue.Action.WallAnchor,234,2,120,6));
        state.Observe(Cue(VesperCue.Action.WallAnchor,250,0,240,7));
        Check(state.EmpoweredUntil==0 && state.RootUntil==490,"Q replaces old empowered root");
        state.Observe(Cue(VesperCue.Action.SpiritSpent,260,0,0,8));
        Check(state.VesselUntil==0,"legacy SpiritSpent does not create Vessel");
        var spent=Cue(VesperCue.Action.SpiritSpent,261,1,90,9);
        spent.Flags=0;state.Observe(spent);
        Check(state.VesselUntil==351,"voluntary tether break creates Vessel without damage");
        state.Observe(Cue(VesperCue.Action.LessonCall,263,2,12,10));
        Check(state.VesselUntil==351,"empowered warning cannot spend the separate Vessel");
        state.Observe(Cue(VesperCue.Action.SpiritSpent,266,1,90,11));
        Check(state.VesselUntil==356,"new Vessel refreshes duration");
        state.Observe(Cue(VesperCue.Action.LessonCall,268,1,18,12));
        Check(state.VesselUntil==0,"Vessel is consumed on lock, not after impact");
        Check(IllaoiTellState.SecondsLeft(286,280)==.2f && IllaoiTellState.SecondsLeft(286,296)==0f,
              "delayed warnings retain only unelapsed time");
        var owner=new IllaoiTellState();var guest=new IllaoiTellState();
        var receiver=new VesperCueReceiveWindow();
        var stream=new[]{Cue(VesperCue.Action.SpiritSpent,200,1,90,1),Cue(VesperCue.Action.WallAnchor,204,2,120,2),
                         Cue(VesperCue.Action.LessonCall,210,1,18,3),Cue(VesperCue.Action.LessonSlam,228,1,0,4)};
        var observed=new List<int>();
        Action<VesperCue> apply=delegate(VesperCue c) {guest.Observe(c);observed.Add(c.Sequence);};
        foreach(var cue in stream) owner.Observe(cue);
        foreach(int index in new[]{1,0,0,3,2,3}) receiver.Receive(stream[index],apply);
        Check(observed.Count==4 && receiver.Acknowledged==4 && owner.VesselUntil==guest.VesselUntil &&
            owner.EmpoweredUntil==guest.EmpoweredUntil,"remote reordered, repeated cues");
        Console.WriteLine("PASS host-time cooldowns, root replacement, Vessel refresh/consumption, owner/guest sequenced status");
    }
}
