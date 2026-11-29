using System;
using MathCore;

// The game world moves the actor at acceptance. Keep a short visual path between
// its last rendered location and that exact destination, independent of packet order.
sealed class IllaoiStepMotion
{
    const float HoldSeconds=.070f;
    int lastCast=-1;
    bool pending,travelling;
    float holdAt,startAt,duration;
    Vector2 start,end;

    internal static float TravelSeconds(float length) {return Math.Min(.180f,length*.048f);}
    internal static float Progress(float elapsed,float duration) {return Math.Max(0f,Math.Min(1f,elapsed/Math.Max(.001f,duration)));}

    Vector2 OnPath(float now,Vector2 native)
    {
        float t=Progress(now-startAt,duration);
        // New walking samples after the instant gameplay landing can already
        // steer the sightline, including sideways during visual travel.
        Vector2 offset=native-end;
        bool nearLanding=offset.Length()<=1f && offset.Length()<(native-start).Length();
        return start+(end-start)*t+(nearLanding?offset*t:Vector2.Zero);
    }

    internal Vector2 HudAnchor(float now,Vector2 drawn,Vector2 native)
    {
        if(travelling) return OnPath(now,native);
        if(pending || (native-drawn).Length()>1f) return drawn;
        return native;
    }

    internal float Confirm(int tick,int latest,float now,Vector2 drawn,Vector2 origin,Vector2 endpoint)
    {
        float age=Math.Max(0,latest-tick)/30f;
        if(tick<=lastCast) return age;
        lastCast=tick;
        Vector2 line=endpoint-origin;
        float length=line.Length();
        float travel=TravelSeconds(length);
        float along=length>.01f?Vector2.Dot(drawn-origin,line)/(length*length):1f;
        Vector2 closest=origin+line*Math.Max(0f,Math.Min(1f,along));
        // The cue packs travel in tenths, so its reconstructed takeoff can
        // differ by up to .05 units from the drawn actor. A delayed snapshot
        // can advance the world clock while the body is still at takeoff.
        int lateTicks=latest-tick;
        bool lateAtTakeoff=lateTicks<=7 && (drawn-origin).Length()<=.10f;
        if((lateTicks>4 && !lateAtTakeoff) || travel<.01f || (drawn-closest).Length()>.65f ||
           along>1f || (drawn-endpoint).Length()<=.075f) return Math.Max(age,travel);

        float fraction=Math.Max(0f,Math.Min(1f,along));
        start=drawn;end=endpoint;
        duration=travel*(1f-fraction);
        startAt=now;travelling=true;pending=false;
        return travel*fraction;
    }

    internal Vector2 Sample(int groundTick,float now,float dt,Vector2 drawn,Vector2 ground)
    {
        if(travelling) {
            float t=Progress(now-startAt,duration);
            if(t<1f) return OnPath(now,ground);
            // The original ground sample can remain visible for a few render
            // frames. Once the landing sample arrives, resume normal walking.
            if(now-startAt<.35f && (groundTick<lastCast ||
               (ground-start).Length()<.5f && (end-start).Length()>1f)) return end;
            travelling=false;
            drawn=end;
        }
        float delta=(ground-drawn).Length();
        if(delta>1f) {
            if(!pending) {pending=true;holdAt=now;}
            if(now-holdAt<HoldSeconds) return drawn;
            pending=false;return ground;
        }
        pending=false;
        if(delta<.002f) return ground;
        return drawn+(ground-drawn)*(1f-(float)Math.Exp(-64f*dt));
    }
}
