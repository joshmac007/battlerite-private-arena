using System;
using MathCore;

internal static class IllaoiStepMotionRegression
{
    static void Need(bool value,string reason) {if(!value) throw new Exception("Step motion: "+reason);}
    public static void Run()
    {
        const float frame=1f/30f;
        Vector2 start=new Vector2(-2,1),end=new Vector2(2,1);
        foreach(int snapshotOffset in new[]{-1,0,1}) {
            var motion=new IllaoiStepMotion();
            Vector2 drawn=start;
            if(snapshotOffset<0) {
                drawn=motion.Sample(100,1f-frame,frame,drawn,end);
                Need(drawn.X==start.X,"snapshot cannot expose an endpoint one frame before its cue");
            }
            Need(motion.Confirm(100,100-snapshotOffset,1f,drawn,start,end)==0,"fresh cast starts at takeoff");
            bool earlyMiddle=false,lateMiddle=false;
            for(int i=0;i<=7;i++) {
                bool arrived=i>=snapshotOffset;
                var native=arrived?end:start;
                var bar=motion.HudAnchor(1f+i*frame,drawn,native);
                var next=motion.Sample(arrived?100+i:99,1f+i*frame,frame,drawn,native);
                Need(next.X>=drawn.X && next.X<=end.X && next.Y==1f,"path remains monotonic and aligned");
                Need((bar-next).Length()<.01f,"overhead bar follows the render frame even when the native endpoint arrives first");
                float fraction=(next.X-start.X)/(end.X-start.X);
                earlyMiddle|=fraction>.15f && fraction<.45f;
                lateMiddle|=fraction>.55f && fraction<.85f;
                if(i==1) motion.Confirm(100,101,1f+i*frame,next,start,end);
                drawn=next;
            }
            Need(earlyMiddle && lateMiddle && drawn.X==end.X,"both halves of the travel are visibly represented at 30 FPS");
        }
        var late=new IllaoiStepMotion();
        Need(late.Sample(100,0,frame,start,end).X==start.X &&
             late.Sample(103,.1f,frame,start,end).X==end.X,"uncued authoritative correction settles within 100 ms");
        var beyond=end+new Vector2(.18f,0);
        Need(late.Confirm(100,106,.2f,beyond,start,end)>=.115f &&
             late.Sample(106,.2f,frame,beyond,beyond).X==beyond.X,"late cue cannot rewind intervening walking");
        var delayedTakeoff=new IllaoiStepMotion();
        Need(delayedTakeoff.Confirm(100,105,0f,start,start,end)==0f,"five ticks late can start from visible takeoff");
        var earlyPath=delayedTakeoff.Sample(105,frame,frame,start,start);
        var latePath=delayedTakeoff.Sample(108,3*frame,frame,earlyPath,end);
        Need(start.X<earlyPath.X && earlyPath.X<latePath.X && latePath.X<end.X,
             "late takeoff crosses both halves without jumping");
        var delayedLanding=new IllaoiStepMotion();
        Need(delayedLanding.Confirm(100,105,0f,end,start,end)>=.16f &&
             delayedLanding.Sample(105,frame,frame,end,end).X==end.X,"five ticks late cannot move a landed actor");
        var stale=new IllaoiStepMotion();
        Need(stale.Confirm(100,110,0f,start,start,end)>=.32f &&
             stale.Sample(110,frame,frame,start,start).X==start.X,"expired cue cannot start an obsolete dash");
        var early=new IllaoiStepMotion();
        early.Confirm(100,98,0f,start,start,end);
        Need(early.Sample(99,.19f,frame,start,start).X==end.X,"late pre-cast snapshot cannot reverse an arrived dash");
        Need(early.Sample(101,.23f,frame,end,beyond).X>end.X,"walking resumes from the landing");
        var steer=new IllaoiStepMotion();steer.Confirm(100,100,0f,start,start,end);
        var moving=end+new Vector2(0,.15f);
        var nextTick=steer.Sample(101,frame,frame,start,moving);
        Need(nextTick.Y>start.Y && (nextTick-steer.HudAnchor(frame,start,moving)).Length()<.001f,
            "next-tick sideways steering is visible before the animation lands");
        Console.WriteLine("PASS: Step presentation preserves intermediate frames in both network orders, no replay or rewind.");
    }
}
