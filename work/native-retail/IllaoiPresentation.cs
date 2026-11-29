using UnityEngine;

public sealed partial class VesperPresentation
{
    internal static readonly string[] IllaoiIcons={
        "idol-strike","call-and-response","spirit-line","breaker-step","stone-brace","undertow","idols-wake","soul-claim","deep-brace"
    };
    enum IllaoiSlot { Primary, Line, Step, Call, Brace, Pull, Wake }
    readonly float[] illaoiReady=new float[7],illaoiFlash=new float[7];
    float noWallUntil,anchorUntil,braceUntil,wakeUntil,soulFlash,deepFlash,wallUntil,wallBusyUntil,mendUntil;
    int lastMend;
    readonly IllaoiTellState tellState=new IllaoiTellState();
    readonly VesperCastFx[] lessonLanes=new VesperCastFx[3];
    VesperCastFx wallAnchor,vessel;
    float vesselEnds,empoweredEnds;
    internal static Transform VesselTarget {
        get {return views[1]!=null && views[1].source!=null && views[1].rig!=null?views[1].Avatar:null;}
    }
    VesperCastFx firstLane,wallLane,spiritAnchor,returningSpirit,spiritBolt,braceShield,wakeWarning;
    Vector3 lastSpiritGround;
    bool haveSpiritGround;
    float undertowRadius=1.5f;
    IllaoiStepMotion stepMotion=new IllaoiStepMotion();

    Vector3 headingSampleStart,straightStart;
    float headingSampleTime,lastReverseSample,straightTravel;
    int reverseSamples;
    bool haveWalkHeading,checkingReverse;

    void ResetIllaoiWalkHeading() {
        haveWalkHeading=false;
        checkingReverse=false;
        straightTravel=0f;reverseSamples=0;
    }

    void FaceIllaoiWalk(Vector3 position,Vector3 delta,float now) {
        float requested=Mathf.Atan2(delta.x,delta.z)*Mathf.Rad2Deg;
        float angle=haveWalkHeading?Mathf.Abs(Mathf.DeltaAngle(yaw,requested)):0f;
        if(haveWalkHeading && angle>115f) {
            if(delta.sqrMagnitude<.024f*.024f) return;
            if(!checkingReverse) {
                headingSampleStart=position-delta;
                headingSampleTime=now;
                lastReverseSample=now-.04f;
                reverseSamples=0;
                checkingReverse=true;
            }
            var travel=position-headingSampleStart;
            travel.y=0f;
            if(now-lastReverseSample>=.025f && delta.sqrMagnitude>.026f*.026f) {
                reverseSamples++;lastReverseSample=now;
            }
            // A single correction, including a large one, cannot trigger the
            // fast pivot. Two separate retreating snapshots after a sustained
            // straight approach can. Keep the normal threshold for shuffles.
            bool deliberate=angle>150f && straightTravel>1.65f && reverseSamples>=2 &&
                now-headingSampleTime>=.040f && travel.sqrMagnitude>.35f*.35f;
            if(!deliberate && travel.sqrMagnitude<.86f*.86f && now-headingSampleTime<.25f) return;
            if(travel.sqrMagnitude>.0001f) requested=Mathf.Atan2(travel.x,travel.z)*Mathf.Rad2Deg;
            rig.BeginFootPlant(now,Avatar.eulerAngles.y,travel.normalized);
            straightStart=headingSampleStart;
            straightTravel=0f;
        } else {
            if(!haveWalkHeading || angle>40f) straightStart=position-delta;
            // Measure net distance on this heading. A small predicted
            // correction neither erases a long run nor accumulates a fake one.
            var flat=new Vector3(delta.x,0f,delta.z).normalized;
            straightTravel=Mathf.Max(0f,Vector3.Dot(position-straightStart,flat));
        }
        yaw=requested;
        haveWalkHeading=true;
        checkingReverse=false;
    }

    static MathCore.Vector2 StepPlane(Vector3 world) {return new MathCore.Vector2(world.x,world.z);}
    float hudAnchorTime=-100;
    MathCore.Vector2 hudAnchor;
    public static Vector3 IllaoiHudAnchor(Vector3 native,BloodGUI.UIGameObjectId id) {
        if(!Private || id.Index!=200 || id.Generation!=1 || (visibility&1)==0) return native;
        var view=views[0];
        if(view==null || view.source==null || view.rig==null || !view.IsIllaoi) return native;
        var ground=view.stepMotion.HudAnchor(Time.unscaledTime,StepPlane(view.Avatar.position),StepPlane(native));
        if(Capture) {view.hudAnchor=ground;view.hudAnchorTime=Time.unscaledTime;}
        return new Vector3(ground.X,native.y,ground.Y);
    }
    Vector3 IllaoiRenderPosition(Vector3 ground,int tick) {
        var rendered=stepMotion.Sample(tick,Time.unscaledTime,Time.unscaledDeltaTime,StepPlane(Avatar.position),StepPlane(ground));
        return new Vector3(rendered.X,ground.y,rendered.Y);
    }
    void SampleIllaoiMotion(int tick,Vector3 native) {
        var path=Result("illaoi-motion.csv");
        if(path==null) return;
        var header=System.IO.File.Exists(path)?"":"tick,time,clip,blend,yaw,x,z,groundX,groundZ,desiredYaw,reversePending,plantSide,plantWeight,plantX,plantY,plantZ,toeX,toeY,toeZ,swingLift,hudTime,hudX,hudZ\n";
        System.IO.File.AppendAllText(path,header+string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0},{1:R},{2},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9:R},{10},{11},{12:R},{13:R},{14:R},{15:R},{16:R},{17:R},{18:R},{19:R},{20:R},{21:R},{22:R}\n",tick,Time.unscaledTime,rig.Playing,
            rig.BlendWeight,Avatar.eulerAngles.y,Avatar.position.x,Avatar.position.z,native.x,native.z,yaw,checkingReverse?1:0,rig.PlantSide,rig.PlantWeight,rig.GroundAnchor.x,rig.GroundAnchor.y,rig.GroundAnchor.z,rig.PlantedSole.x,rig.PlantedSole.y,rig.PlantedSole.z,rig.SwingLift,hudAnchorTime,hudAnchor.X,hudAnchor.Y));
    }

    void IllaoiCast(IllaoiSlot slot,string clip,float heading,int cooldown,int flash,float age=0f) {
        float now=Time.unscaledTime;
        illaoiReady[(int)slot]=now+Mathf.Max(0f,cooldown/30f-age);illaoiFlash[(int)slot]=now+Mathf.Max(0f,flash/30f-age);
        ResetIllaoiWalkHeading();
        rig.EndFootPlant();
        yaw=heading;rig.PlayIllaoiEvent(clip,age);
    }
    void ClearIllaoi() {
        stepMotion=new IllaoiStepMotion();
        if(rig!=null) rig.EndFootPlant();
        ResetIllaoiWalkHeading();
        Remove(ref firstLane);Remove(ref wallLane);Remove(ref spiritAnchor);Remove(ref returningSpirit);
        Remove(ref spiritBolt);Remove(ref braceShield);Remove(ref wakeWarning);
        Remove(ref wallAnchor);Remove(ref vessel);
        for(int i=0;i<lessonLanes.Length;i++) Remove(ref lessonLanes[i]);
        tellState.Clear();vesselEnds=empoweredEnds=0;haveSpiritGround=false;
        wallUntil=wallBusyUntil=anchorUntil=braceUntil=wakeUntil=noWallUntil=mendUntil=0f;
    }
    void IllaoiCue(VesperCue cue,Vector3 point,float direction) {
        float now=Time.unscaledTime;
        int snapshot;lock(groundPositions) snapshot=groundTicks[slot];
        int latest=System.Math.Max(cue.Tick,snapshot);
        int variant=IllaoiTellState.LaneStyle(cue);
        float age=IllaoiTellState.UsesHostClock(cue.Kind)?(latest-cue.Tick)/30f:0f;
        float remaining=IllaoiTellState.SecondsLeft(cue.Tick+cue.DurationTicks,latest);
        tellState.Observe(cue);
        switch(cue.Kind) {
            case VesperCue.Action.NoAnsweringWall:
                noWallUntil=now+1.35f;return;
            case VesperCue.Action.IdolStrike:
                IllaoiCast(IllaoiSlot.Primary,"Idol Strike",direction,15,cue.DurationTicks,age);break;
            case VesperCue.Action.IdolCall:
                Remove(ref firstLane);IllaoiCast(IllaoiSlot.Call,"Call and Response",direction,120,30,age);break;
            case VesperCue.Action.IdolSlam:
                Remove(ref firstLane);
                if(rig.Playing=="Call and Response") rig.PlayIllaoiEvent("Slam Recovery",age);
                break;
            case VesperCue.Action.TentacleCall:
            case VesperCue.Action.TentacleCoil:
            case VesperCue.Action.TentacleSlam:
                Remove(ref wallLane);
                wallBusyUntil=Mathf.Max(wallBusyUntil,now+(cue.Kind==VesperCue.Action.TentacleCall?1.38f:cue.Kind==VesperCue.Action.TentacleCoil?.98f:.38f));
                if(wallAnchor!=null) wallAnchor.HiddenUntil=wallBusyUntil;
                break;
            case VesperCue.Action.SpiritLine:
                Remove(ref spiritBolt);IllaoiCast(IllaoiSlot.Line,"Spirit Line",direction,150,cue.DurationTicks,age);soulFlash=0;break;
            case VesperCue.Action.SoulClaim:
                Remove(ref spiritBolt);IllaoiCast(IllaoiSlot.Line,"Soul Claim",direction,180,cue.DurationTicks,age);soulFlash=now+remaining+.2f;break;
            case VesperCue.Action.SpiritAnchor:
                Remove(ref spiritBolt);Remove(ref spiritAnchor);anchorUntil=now+remaining;
                lastSpiritGround=point;haveSpiritGround=true;
                if(rig.Playing=="Spirit Line" || rig.Playing=="Soul Claim") rig.PlayIllaoiEvent("Spirit Haul",age);
                break;
            case VesperCue.Action.SpiritSpent:
                if(spiritAnchor!=null) {
                    Remove(ref returningSpirit);returningSpirit=spiritAnchor;spiritAnchor=null;
                    returningSpirit.BeginSpiritReturn();
                }
                anchorUntil=0;
                if(variant==IllaoiTellState.Vessel) {
                    Remove(ref vessel);vesselEnds=now+remaining;
                    if(wallAnchor!=null) wallAnchor.ProximityUntil=vesselEnds;
                }
                break;
            case VesperCue.Action.BreakerStep:
                var takeoff=point-Quaternion.Euler(0,direction,0)*Vector3.forward*(cue.DurationTicks*.1f);
                age=stepMotion.Confirm(cue.Tick,snapshot,now,StepPlane(Avatar.position),StepPlane(takeoff),StepPlane(point));
                IllaoiCast(IllaoiSlot.Step,cue.Flags>0 || cue.Marks==1?"Harsh Lesson Hit":"Harsh Lesson Miss",direction,tellState.StepReady-cue.Tick,12,age);
                illaoiReady[(int)IllaoiSlot.Step]=now+IllaoiTellState.SecondsLeft(tellState.StepReady,latest);
                break;
            case VesperCue.Action.StoneBrace:
                Remove(ref braceShield);IllaoiCast(IllaoiSlot.Brace,"Stone Brace",direction,180,12);
                deepFlash=0;braceUntil=now+cue.DurationTicks/30f;break;
            case VesperCue.Action.DeepBrace:
                Remove(ref braceShield);IllaoiCast(IllaoiSlot.Brace,"Deep Brace",direction,180,12);
                deepFlash=now+.85f;braceUntil=now+cue.DurationTicks/30f;break;
            case VesperCue.Action.BraceCaught:
                Remove(ref braceShield);braceUntil=0;
                if(rig.Playing=="Stone Brace" || rig.Playing=="Deep Brace" || rig.Playing=="Idle" || rig.Playing=="Run")
                    rig.Play("Brace Counter",false);
                break;
            case VesperCue.Action.Undertow:
                undertowRadius=cue.Flags*.1f;
                IllaoiCast(IllaoiSlot.Pull,"Undertow",direction,180,15);break;
            case VesperCue.Action.IdolsWake:
                Remove(ref wakeWarning);IllaoiCast(IllaoiSlot.Wake,"Idol's Wake",direction,33,33,age);
                wakeUntil=now+cue.DurationTicks/30f;break;
            case VesperCue.Action.WakeOuter:
                Remove(ref wakeWarning);wakeUntil=0;break;
            case VesperCue.Action.WallAnchor:
                Remove(ref wallAnchor);
                wallUntil=now+IllaoiTellState.SecondsLeft(tellState.RootUntil,latest);
                empoweredEnds=now+IllaoiTellState.SecondsLeft(tellState.EmpoweredUntil,latest);
                if(variant==IllaoiTellState.Empowered)
                    illaoiReady[(int)IllaoiSlot.Step]=now+IllaoiTellState.SecondsLeft(tellState.StepReady,latest);
                break;
            case VesperCue.Action.LessonCall:
            case VesperCue.Action.LessonSlam:
                Remove(ref lessonLanes[variant]);
                if(cue.Kind==VesperCue.Action.LessonCall && variant==IllaoiTellState.Vessel) {
                    Remove(ref vessel);vesselEnds=0;
                    if(wallAnchor!=null) wallAnchor.ProximityUntil=0;
                }
                // A transient Vessel root may be on a different wall.
                if(wallAnchor!=null && (point-wallAnchor.transform.position).sqrMagnitude<.04f)
                    wallBusyUntil=Mathf.Max(wallBusyUntil,now+(cue.Kind==VesperCue.Action.LessonCall?remaining+.34f:Mathf.Max(0f,.34f-age)));
                if(wallAnchor!=null) wallAnchor.HiddenUntil=wallBusyUntil;
                break;
            case VesperCue.Action.TentacleMend:
                lastMend=cue.Flags;mendUntil=now+.75f;break;
        }
        var other=views[1-slot];
        Vector3 stepAt=point;
        float crossing=0f,delay=0f;
        bool hook=cue.Kind==VesperCue.Action.SpiritLine || cue.Kind==VesperCue.Action.SoulClaim;
        if(hook) {
            delay=remaining;
            if(remaining>.06f) IllaoiAudio.SpiritIntake(cue.Kind==VesperCue.Action.SoulClaim,point);
        } else if(cue.Kind==VesperCue.Action.IdolStrike) {
            // The sharp swish follows the final three ticks of the downswing.
            delay=Mathf.Max(0f,remaining-.10f);
        } else if(cue.Kind==VesperCue.Action.BreakerStep) {
            float span=cue.DurationTicks*.1f;
            var aim=Quaternion.Euler(0,direction,0)*Vector3.forward;
            bool contact=cue.Flags>0 || cue.Marks==1;
            if(contact && other!=null && other.rig!=null) {
                stepAt=other.Avatar.position;
                float fraction=span>.01f?Mathf.Clamp01(1f+Vector3.Dot(stepAt-point,aim)/span):1f;
                crossing=IllaoiStepMotion.TravelSeconds(span)*fraction;
                delay=Mathf.Max(0f,crossing-age);
                if(cue.Flags>0) other.rig.MarkStepImpact(cue.Tick,cue.Flags,aim,delay);
            } else if(!contact) stepAt=point-aim*span;
            if(Capture) Note("step audio tick="+cue.Tick+" delay="+delay.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
        }
        if(Capture && (hook || cue.Kind==VesperCue.Action.IdolStrike || cue.Kind==VesperCue.Action.IdolImpact || cue.Kind==VesperCue.Action.SpiritAnchor))
            Note(string.Format(System.Globalization.CultureInfo.InvariantCulture,"cast timing kind={0} tick={1} snapshot={2} at={3:R} delay={4:R}",cue.Kind,cue.Tick,snapshot,now,delay));
        IllaoiAudio.Play(cue.Kind,cue.Kind==VesperCue.Action.BreakerStep?stepAt:point,cue.Flags,cue.Marks,delay);
        var effect=VesperCastFx.Cast(Avatar,point,direction,cue.Kind);
        if(effect!=null) {
            effect.LaneLength=cue.Kind==VesperCue.Action.UndertowPull?undertowRadius:(cue.Flags&127)/10f;
            effect.ImpactMode=cue.Flags;effect.CueDuration=cue.DurationTicks;
            effect.SetupTell(variant,age,!IsLocal);effect.ConfigureIllaoiLayers();
            if(other!=null && other.rig!=null) effect.Opponent=other.Avatar;
            if(cue.Kind==VesperCue.Action.BreakerStep && cue.Flags>0 && other!=null && other.rig!=null)
                effect.SetStepVictim(stepAt,crossing);
            if(cue.Kind==VesperCue.Action.WakeInner || cue.Kind==VesperCue.Action.WakeOuter) {
                if(cue.Marks==2 && haveSpiritGround) effect.SetWakeContact(2,lastSpiritGround);
                else if((cue.Marks==1 || cue.Flags>0) && effect.Opponent!=null)
                    effect.SetWakeContact(1,effect.Opponent.position);
            }
            switch(cue.Kind) {
                case VesperCue.Action.IdolCall:firstLane=effect;break;
                case VesperCue.Action.TentacleCall:
                case VesperCue.Action.TentacleCoil:wallLane=effect;break;
                case VesperCue.Action.SpiritLine:
                case VesperCue.Action.SoulClaim:spiritBolt=effect;break;
                case VesperCue.Action.SpiritAnchor:
                    spiritAnchor=effect;
                    int vertices=effect.CaptureSpiritPose(effect.Opponent);
                    if(Capture) Note("spirit likeness vertices="+vertices+" tick="+cue.Tick);
                    break;
                case VesperCue.Action.SpiritSpent:
                    if(variant==IllaoiTellState.Vessel) vessel=effect;
                    break;
                case VesperCue.Action.StoneBrace:
                case VesperCue.Action.DeepBrace:braceShield=effect;break;
                case VesperCue.Action.IdolsWake:wakeWarning=effect;break;
                case VesperCue.Action.WallAnchor:
                    wallAnchor=effect;effect.HiddenUntil=wallBusyUntil;effect.ProximityUntil=vesselEnds;
                    effect.CueDuration=tellState.RootUntil-cue.Tick;
                    effect.EmpowerUntil=empoweredEnds;break;
                case VesperCue.Action.LessonCall:lessonLanes[variant]=effect;break;
            }
        }
        if(IsLocal && CaptureImages && (cue.Kind==VesperCue.Action.SpiritAnchor || cue.Kind==VesperCue.Action.DeepBrace ||
            cue.Kind==VesperCue.Action.IdolsWake)) {
            shotAt=now+.15f;shotName="illaoi-owner-"+cue.Kind+".png";
        }
    }
    void IllaoiButton(IllaoiSlot slot,string slug,string key,string label,int cost) {
        const float width=47f;
        float x=-252f+(int)slot*76f;
        var rect=new Rect(x,-78f,width,width);
        float now=Time.unscaledTime,ready=illaoiReady[(int)slot];
        bool funded=localEnergy>=cost;
        Slot(rect,slug,key,"",now>=ready && funded,illaoiFlash[(int)slot],ready);
        if(cost>0) {
            var badge=new Rect(x+2f,-76f,20f,13f);
            Fill(badge,funded?new Color(.035f,.18f,.18f,.92f):new Color(.32f,.10f,.08f,.94f));
            text.fontSize=9;text.alignment=TextAnchor.MiddleCenter;
            GUI.Label(badge,cost.ToString(),text);
        }
        text.fontSize=10;text.alignment=TextAnchor.UpperCenter;
        GUI.Label(new Rect(x-14f,-29f,width+28f,28f),label,text);
    }
    void IllaoiHud() {
        float now=Time.unscaledTime;
        Fill(new Rect(-266,-105,532,106),new Color(.026f,.053f,.058f,.96f));
        Fill(new Rect(-266,-105,532,2),new Color(.30f,.68f,.60f));
        text.fontSize=11;text.alignment=TextAnchor.MiddleLeft;
        GUI.Label(new Rect(-252,-102,145,20),"ILLAOI    "+LocalHealth+" / "+LocalMaxHealth+" HP",text);
        GUI.Label(new Rect(-89,-102,92,20),"ENERGY  "+localEnergy,text);
        for(int i=0;i<4;i++) {
            var rect=new Rect(-13f+21f*i,-96,18,5);
            Fill(rect,new Color(.15f,.24f,.26f));
            rect.width*=Mathf.Clamp01((localEnergy-25f*i)/25f);
            if(rect.width>0) Fill(rect,new Color(.35f,.91f,.76f));
        }
        string status=now<mendUntil?"+"+lastMend+" HP":now<noWallUntil?"Aim near a side wall":now<wakeUntil?"WAKE":now<braceUntil?"GUARD":
            now<vesselEnds?"VESSEL   "+(vesselEnds-now).ToString("0.0")+"s":now<empoweredEnds?"EMPOWERED   "+(empoweredEnds-now).ToString("0.0")+"s":now<anchorUntil?"SPIRIT   "+(anchorUntil-now).ToString("0.0")+"s":now<wallUntil?"WALL TENTACLE   "+(wallUntil-now).ToString("0.0")+"s":exHeld?"EX":"";
        if(now>=noWallUntil && now>=mendUntil && now<vesselEnds && now<empoweredEnds)
            status="VESSEL "+(vesselEnds-now).ToString("0.0")+"s   WAKE "+(empoweredEnds-now).ToString("0.0")+"s";
        text.alignment=TextAnchor.MiddleRight;GUI.Label(new Rect(80,-102,170,20),status,text);
        bool soul=exHeld || now<soulFlash,deep=exHeld || now<deepFlash;
        IllaoiButton(IllaoiSlot.Primary,"idol-strike","M1","IDOL STRIKE",0);
        IllaoiButton(IllaoiSlot.Line,soul?"soul-claim":"spirit-line",soul?"EX M2":"M2",soul?"SOUL CLAIM":"SPIRIT LINE",soul?25:0);
        IllaoiButton(IllaoiSlot.Step,"breaker-step","SPACE","BREAKER STEP",0);
        IllaoiButton(IllaoiSlot.Call,"call-and-response","Q","CALL AND\nRESPONSE",0);
        IllaoiButton(IllaoiSlot.Brace,deep?"deep-brace":"stone-brace",deep?"EX E":"E",deep?"DEEP BRACE":"STONE BRACE",deep?25:0);
        IllaoiButton(IllaoiSlot.Pull,"undertow","R","UNDERTOW",25);
        IllaoiButton(IllaoiSlot.Wake,"idols-wake","F","IDOL'S WAKE",100);
    }
}

internal sealed partial class VesperCastFx
{
    internal float LaneLength;
    internal int ImpactMode,CueDuration;
    internal float HiddenUntil;
    internal Transform Opponent;
    static readonly Color sea=new Color(.15f,.77f,.67f);
    static readonly Color pearl=new Color(.63f,1f,.77f);
    static readonly Color copper=new Color(1f,.45f,.19f);

    internal void ConfigureIllaoiLayers() {
        // Opaque-colour strokes retain hue where multiple private cues overlap.
        if(kind==VesperCue.Action.IdolStrike || kind==VesperCue.Action.SpiritLine || kind==VesperCue.Action.SoulClaim ||
            kind==VesperCue.Action.IdolCall || kind==VesperCue.Action.IdolSlam ||
            kind==VesperCue.Action.BreakerStep || kind==VesperCue.Action.SpiritAnchor ||
            kind==VesperCue.Action.StoneBrace || kind==VesperCue.Action.DeepBrace ||
            kind==VesperCue.Action.Undertow || kind==VesperCue.Action.UndertowPull ||
            kind==VesperCue.Action.IdolsWake || kind==VesperCue.Action.WakeInner || kind==VesperCue.Action.WakeOuter) {
            var shader=Shader.Find("Sprites/Default") ?? Shader.Find("Particles/Alpha Blended");
            if(shader!=null) material.shader=shader;
        }

    }
    static readonly Color brassRim=new Color(.95f,.63f,.21f);
    static readonly Color rustRim=new Color(.43f,.23f,.09f);
    static readonly Color dashRim=new Color(.96f,.82f,.57f);
    void FloorStroke(Vector3 start,Vector3 end,float halfWidth,Color tint,float opacity) {
        if(opacity<=0f || halfWidth<=0f) return;
        var normal=Vector3.Cross(Vector3.up,end-start);
        if(normal.sqrMagnitude<.000001f) return;
        var off=normal.normalized*halfWidth;
        int n=positions.Count;
        Vertex(start-off,tint,opacity);Vertex(start+off,tint,opacity);
        Vertex(end-off,tint,opacity);Vertex(end+off,tint,opacity);
        Triangle(n,n+2,n+1);Triangle(n+1,n+2,n+3);
    }
    void IdolLane(bool impact,float t) {
        var floor=Vector3.up*.105f;
        var end=Vector3.forward*LaneLength;
        float opacity=impact?Mathf.Clamp01(1f-t/.22f):1f;
        // Two copper rails define the entire one-unit hit width. Keep the
        // center open under the idol and the incoming dash.
        for(int s=-1;s<=1;s+=2) {
            var edge=floor+Vector3.right*(s*.50f);
            FloorStroke(edge,edge+end,.040f,rustRim,opacity);
            FloorStroke(edge+Vector3.up*.004f,edge+end+Vector3.up*.004f,.018f,brassRim,opacity);
            FloorStroke(edge+end,edge+end-Vector3.right*(s*.15f),.025f,brassRim,opacity);
        }
        if(impact) {
            float head=LaneLength*Mathf.Clamp01(t/.065f);
            var foot=IdolGround();
            Ring(foot,Vector3.right,Vector3.forward,.16f+.49f*Mathf.Clamp01(t/.18f),.042f,brassRim,opacity);
            Vector3 last=floor;
            for(float z=.22f;z<=head;z+=.22f) {
                var next=floor+Vector3.forward*z+Vector3.right*(.093f*Mathf.Sin(z*11f));
                FloorStroke(last,next,.027f,copper,opacity*.83f);
                last=next;
            }
        } else for(float z=.63f;z<LaneLength-.14f;z+=1.22f) {
            var tip=floor+Vector3.forward*z;
            for(int side=-1;side<=1;side+=2)
                FloorStroke(tip-Vector3.forward*.17f+Vector3.right*(side*.09f),tip,.018f,brassRim,.73f);
        }
    }
    void DashWake(float t) {
        float span=CueDuration/10f;
        float travel=IllaoiStepMotion.TravelSeconds(span);
        float u=IllaoiStepMotion.Progress(t,travel);
        float head=-span*(1f-u);
        float opacity=1f-Mathf.Clamp01((t-travel)/.19f);
        var floor=Vector3.up*.119f;
        float tail=Mathf.Max(-span,head-Mathf.Min(1.25f,span)*opacity);
        for(int side=-1;side<=1;side+=2) {
            var a=floor+Vector3.forward*tail+Vector3.right*(side*.10f);
            var b=floor+Vector3.forward*head+Vector3.right*(side*.24f);
            FloorStroke(a,b,.046f,deepWater,opacity);
            FloorStroke(a+Vector3.up*.005f,b+Vector3.up*.005f,.023f,waveGreen,opacity);
        }
        if(u>.45f && span>1f) {
            for(int j=0;j<3;j++) {
                float rear=-span*(.86f-.19f*j);
                float remaining=Mathf.Clamp01(1f-t/(.15f+.045f*j));
                if(remaining<=0f || rear>head) continue;
                var heel=floor+Vector3.forward*rear+Vector3.right*((j%2==0?-.11f:.11f));
                FloorStroke(heel,heel+Vector3.forward*(.27f+.08f*j),.025f,waveGreen,remaining);
            }
        }
        if(ImpactMode>0) DrawStepContact(t,span,travel);
        else if(Variant==0) MissAirRibbon(head,span,t,travel);
    }

    // Both rails and their end caps are placed from the replicated attack rectangle.
    void FloorLane(float width,Color rim,float pressure,float arrowProgress) {
        float length=LaneLength;
        var near=Vector3.up*.115f;
        var left=Vector3.left*width*.5f;
        var far=near+Vector3.forward*length;
        // A full translucent quad blooms into a cyan slab on bright Training
        // tiles and obscures the first impact. Keep the actionable area open.
        Color line=Color.Lerp(deepWater,rim,Mathf.Clamp01(.18f+pressure*1.6f));
        for(int s=-1;s<=1;s+=2) {
            var edge=left*s;
            FloorStroke(near+edge,far+edge,.036f,deepWater,.82f);
            FloorStroke(near+edge+Vector3.up*.006f,far+edge+Vector3.up*.006f,.017f,line,.89f);
        }
        FloorStroke(far+left,far-left,.022f,line,.84f);
        for(float z=.42f+Mathf.Repeat(arrowProgress,.97f);z<length;z+=.97f) {
            var middle=near+Vector3.forward*z+Vector3.up*.030f;
            var back=middle-Vector3.forward*.18f;
            FloorStroke(back+left*.36f,middle,.021f,line,.74f);FloorStroke(back-left*.36f,middle,.021f,line,.74f);
        }
    }

    bool DrawIllaoi(float t) {
        var floor=Vector3.up*.14f;
        switch(kind) {
            case VesperCue.Action.IdolStrike:
                float windup=CueDuration/30f;
                if(t>=windup) return false;
                float swing=Mathf.Clamp01(t/Mathf.Max(.001f,windup));
                var prev=floor;
                for(int j=0;j<=17;j++) {
                    var ray=Quaternion.Euler(0,-50f+j*100f/17f,0)*Vector3.forward;
                    var edge=floor+ray*2.75f;
                    if(j==0 || j==17) FloorStroke(floor,edge,.026f,copper,.85f);
                    if(j>0) FloorStroke(prev,edge,.034f,j/17f<=swing?gold:copper,j/17f<=swing?1f:.70f);
                    prev=edge;
                }
                break;
            case VesperCue.Action.IdolImpact:
                if(t>.32f) return false;
                var hue=ImpactMode==2?pearl:ImpactMode==1?gold:copper;
                Ring(floor,Vector3.right,Vector3.forward,.15f+t*2,.048f,hue,1f-t/.32f);
                if(ImpactMode>0) Spark(floor+Vector3.up*.52f,.17f,.34f,hue,1-t/.32f);
                break;
            case VesperCue.Action.IdolCall:
                if(t>.45f) return false;
                IdolLane(false,t);break;
            case VesperCue.Action.IdolSlam:
                if(t>.22f) return false;
                IdolLane(true,t);break;
            case VesperCue.Action.TentacleCall:
                if(t>.45f) return false;
                FloorLane(1.2f,sea,.025f,t*.7f);
                Tentacle(Mathf.SmoothStep(.055f,.66f,t/.4f),0,Time.unscaledTime*.42f);break;
            case VesperCue.Action.TentacleCoil:
                if(t>.63f) return false;
                FloorLane(1.2f,sea,.10f+t*.1f,t*1.8f);
                Ring(floor,Vector3.right,Vector3.forward,.56f,.09f,pearl,.85f);
                Tentacle(.66f+.57f*Mathf.SmoothStep(0,1,t/.38f),
                    Mathf.SmoothStep(0,1,(t-.39f)/.21f),Time.unscaledTime*.42f);break;
            case VesperCue.Action.TentacleSlam:
                if(t>.38f) return false;
                float recoil=Mathf.SmoothStep(0,1,(t-.07f)/.31f);
                float lash=1f-recoil;
                // The flash marks contact. Let the opaque arm carry the rest
                // of the recovery once the dangerous instant has passed.
                float contactLight=1f-Mathf.SmoothStep(0f,1f,t/.16f);
                if(contactLight>0f) FloorLane(1.2f,pearl,.21f*contactLight,.3f);
                Tentacle(Mathf.Lerp(1f,.42f,recoil),lash,Time.unscaledTime*.42f);
                for(float z=.23f;contactLight>0f && z<LaneLength*lash;z+=.53f) {
                    var off=Vector3.right*(.32f*Mathf.Sin(z*5));
                    Spark(floor+off+Vector3.forward*z+Vector3.up*(.25f*Mathf.Sin(t*8f)),.06f,.17f,pearl,contactLight);
                }
                break;
            default:return DrawIllaoiKit(t);
        }
        return true;
    }
}
internal sealed partial class VesperCastFx
{
    static readonly Color soulColor=new Color(.73f,.40f,1f);
    const float floorHeight=.14f;
    void Arc(Vector3 origin,float radius,float from,float to,float width,Color color) {
        int segments=Mathf.Max(5,Mathf.CeilToInt((to-from)/10f));
        var last=origin+Quaternion.Euler(0,from,0)*Vector3.forward*radius;
        for(int i=1;i<=segments;i++) {
            float angle=Mathf.Lerp(from,to,(float)i/segments);
            var next=origin+Quaternion.Euler(0,angle,0)*Vector3.forward*radius;
            Rod(last,next,width,color);last=next;
        }
    }
    static readonly Color spiritInk=new Color(.17f,.10f,.27f);
    static readonly Color spiritSilk=new Color(.62f,.43f,.94f);
    static readonly Color spiritLight=new Color(.93f,.81f,1f);
    void SpiritFigure(float t) {
        var ground=Vector3.up*floorHeight;
        var trim=ImpactMode>=12?brassRim:spiritLight;
        float hover=.14f+.048f*Mathf.Sin(t*4.1f);
        var peel=SpiritPeel(t);
        var waist=ground+peel+Vector3.up*(.58f+hover);
        if(spiritModel!=null) {
            spiritModel.localPosition=ground+Vector3.up*hover+peel;
        } else {
            DrawSpiritFallback(ground+peel,waist,hover,t,trim);
        }
        if(t<.52f) {
            var n=ground+Vector3.up*.75f;
            var edge=waist+Vector3.up*.12f;
            for(int i=-1;i<=1;i+=2) {
                var bend=Vector3.Lerp(n,edge,.50f)+Vector3.right*(i*.18f)+Vector3.up*.13f;
                Rod(n,bend,.017f,spiritSilk);Rod(bend,edge,.024f,spiritLight);
            }
        }
        DrawSpiritTether(ground,waist,t,trim);
    }
    void DrawSpiritFallback(Vector3 ground,Vector3 waist,float hover,float t,Color trim) {
        for(int i=0;i<8;i++) {
            var a=Quaternion.Euler(0,45*i,0)*Vector3.forward;
            var b=Quaternion.Euler(0,45*(i+1),0)*Vector3.forward;
            var aShoulder=ground+Vector3.up*(1.08f+hover)+a*.32f;
            var bShoulder=ground+Vector3.up*(1.08f+hover)+b*.32f;
            var aWaist=waist+a*.16f;
            var bWaist=waist+b*.16f;
            int n=positions.Count;
            Vertex(aShoulder,i%2==0?spiritSilk:spiritInk,.93f);
            Vertex(bShoulder,spiritInk,.96f);Vertex(aWaist,spiritSilk,.87f);
            Vertex(bWaist,spiritInk,.89f);Vertex(ground+Vector3.up*hover,spiritInk,.78f);
            Triangle(n,n+1,n+2);Triangle(n+2,n+1,n+3);Triangle(n+2,n+3,n+4);
            if(i%2==0) Rod(aShoulder,aWaist,.027f,spiritLight);
        }
        // The cut-crystal mask can be read from the overhead match camera.
        var face=ground+Vector3.up*(1.29f+hover);
        int top=positions.Count;
        Vertex(face+Vector3.up*.25f,trim,1);Vertex(face-Vector3.up*.22f,spiritInk,1);
        for(int i=0;i<6;i++) {
            var radial=Quaternion.Euler(0,60*i+t*17,0)*Vector3.forward;
            Vertex(face+radial*.20f,i%2==0?spiritLight:spiritSilk,.99f);
        }
        for(int i=0;i<6;i++) {
            int a=top+2+i,b=top+2+(i+1)%6;
            Triangle(top,a,b);Triangle(top+1,b,a);
        }
    }
    void DrawSpiritTether(Vector3 ground,Vector3 waist,float t,Color trim) {
        // A hollow diamond at its feet denotes a strikeable immobile target.
        for(int i=0;i<4;i++) {
            var a=Quaternion.Euler(0,45+90*i,0)*Vector3.forward*.55f;
            var b=Quaternion.Euler(0,135+90*i,0)*Vector3.forward*.55f;
            FloorStroke(ground+a,ground+b,.043f,spiritInk,1);
            FloorStroke(ground+a+Vector3.up*.01f,ground+b+Vector3.up*.01f,.021f,trim,1);
        }
        if(Opponent==null) Opponent=VesperPresentation.VesselTarget;
        if(Opponent==null) return;
        var body=transform.InverseTransformPoint(Opponent.position+Vector3.up*.66f);
        SpiritLimit(body);
        float d=body.x*body.x+body.z*body.z;
        if(d>.08f && d<=36f) {
            Vector3 last=waist;
            for(int j=1;j<=16;j++) {
                float u=j/16f;
                var next=Vector3.Lerp(waist,body,u)+Vector3.up*(Mathf.Sin(u*Mathf.PI)*(.18f+.055f*Mathf.Sin(t*4.5f-u*7f)));
                bool glint=Mathf.Repeat(u-t*.64f,1f)<.16f;
                Rod(last,next,glint?.045f:.027f,glint?trim:spiritSilk);last=next;
            }
        }
    }
    void GuardSurface(float t,bool omni) {
        if(caster!=null) transform.position=caster.position;
        var floor=Vector3.up*floorHeight;
        Color c=omni?spiritSilk:brassRim;
        float from=omni?-180f:-90f,to=omni?180f:90f;
        Arc(floor,.72f,from,to,.025f,c);
        GuardShells(omni,t);
    }
    void PullArrows(float radius,float fraction,Color c) {
        var floor=Vector3.up*floorHeight;
        for(int i=0;i<3;i++) {
            float turn=i*120f+fraction*19f;
            Vector3 previous=Vector3.zero;
            for(int j=0;j<=10;j++) {
                float u=j*.1f;
                float angle=(turn+u*59f)*Mathf.Deg2Rad;
                var radial=new Vector3(Mathf.Sin(angle),0f,Mathf.Cos(angle));
                float d=radius*Mathf.Lerp(.93f-.17f*fraction,.58f-.42f*fraction,u);
                var at=floor+radial*d;
                if(j>0) {
                    FloorStroke(previous,at,.028f,deepWater,.78f);
                    FloorStroke(previous+Vector3.up*.007f,at+Vector3.up*.007f,.013f,c,.78f);
                }
                if(j==10) {
                    var outgoing=(previous-at).normalized;
                    var cross=Vector3.Cross(Vector3.up,outgoing);
                    for(int s=-1;s<=1;s+=2)
                        FloorStroke(at,at+outgoing*.17f+cross*(.075f*s),.022f,c,.90f);
                }
                previous=at;
            }
        }
    }
    void Wave(float radius,float t,Color hue) {
        var floor=Vector3.up*floorHeight;
        for(int i=0;i<12;i++) {
            var radial=Quaternion.Euler(0,i*30,0)*Vector3.forward;
            var rise=Mathf.Sin(t*Mathf.PI)*.86f;
            var foot=floor+radial*(radius-.12f);
            var foam=floor+radial*(radius+.06f)+Vector3.up*rise;
            Rod(foot,foam,.075f,hue);
            Spark(foam,.07f,.10f,pearl,1f-t);
        }
    }
    bool DrawIllaoiKit(float t) {
        var floor=Vector3.up*floorHeight;
        switch(kind) {
            case VesperCue.Action.SpiritLine:
            case VesperCue.Action.SoulClaim: {
                float lead=CueDuration/30f;
                if(t>lead+LaneLength/18f) return false;
                Color color=kind==VesperCue.Action.SoulClaim?soulColor:sea;
                var start=Vector3.up*.91f;
                if(t<lead) {
                    float draw=Mathf.Clamp01(t/Mathf.Max(.01f,lead));
                    Ring(start,Vector3.right,Vector3.up,.43f-.18f*draw,.050f,color,.98f);
                    var tip=floor+Vector3.forward*2.05f;
                    for(int side=-1;side<=1;side+=2) {
                        var wing=tip-Vector3.forward*.46f+Vector3.right*(side*(.25f-.13f*draw));
                        FloorStroke(wing,tip,.043f,spiritInk,.98f);
                        FloorStroke(wing+Vector3.up*.009f,tip+Vector3.up*.009f,.023f,color,1f);
                    }
                    if(kind==VesperCue.Action.SoulClaim)
                        Ring(start,Vector3.right,Vector3.up,.55f-.14f*draw,.029f,soulColor,.88f);
                    break;
                }
                // The server sweeps its first .6-unit segment on the release tick.
                float z=Mathf.Min(LaneLength,.6f+(t-lead)*18f);
                var orb=start+Vector3.forward*z;
                Rod(start+Vector3.forward*Mathf.Max(0,z-1.3f),orb,.042f,color);
                Spark(orb,.10f,.15f,spiritLight,.91f);
                for(int j=-1;j<=1;j+=2) {
                    var hook=orb+Vector3.right*(j*.27f)-Vector3.forward*.29f;
                    var point=hook+Vector3.forward*.22f-Vector3.right*(j*.04f)+Vector3.up*.06f;
                    Rod(orb,hook,.054f,spiritSilk);Rod(hook,point,.050f,spiritLight);
                    Rod(hook,orb-Vector3.forward*.46f,.028f,spiritInk);
                }
                break;
            }
            case VesperCue.Action.SpiritAnchor:
                if(t>=CueDuration/30f) BeginSpiritReturn();
                if(spiritReturningAt>=0f) return DrawSpiritReturn();
                SpiritFigure(t);break;
            case VesperCue.Action.SpiritSpent:
                if(Variant==IllaoiTellState.Vessel) return DrawVessel(t);
                if(t>.32f) return false;
                Ring(floor+Vector3.up*t*1.5f,Vector3.right,Vector3.forward,.14f+.86f*t,.068f,soulColor,1f-t/.32f);break;
            case VesperCue.Action.BreakerStep:
                if(t>.49f) return false;
                DashWake(t);break;
            case VesperCue.Action.StoneBrace:
            case VesperCue.Action.DeepBrace:
                if(t>CueDuration/30f) return false;
                GuardSurface(t,kind==VesperCue.Action.DeepBrace);break;
            case VesperCue.Action.BraceCaught:
                if(t>CueDuration/30f) return false;
                if(caster!=null) transform.position=caster.position;
                Ring(floor,Vector3.right,Vector3.forward,3f,.077f,gold,.94f);
                Ring(floor,Vector3.right,Vector3.forward,.36f+2.6f*Mathf.Clamp01(t/.2f),.043f,copper,.82f);break;
            case VesperCue.Action.BraceCounter:
                if(t>.36f) return false;
                Ring(floor,Vector3.right,Vector3.forward,.28f+2.72f*Mathf.Clamp01(t/.21f),.115f,gold,1-t/.36f);
                Wave(3f,t/.36f,copper);break;
            case VesperCue.Action.Undertow:
                if(t>CueDuration/30f) return false;
                Ring(floor,Vector3.right,Vector3.forward,LaneLength,.055f,waveGreen,1f);
                PullArrows(LaneLength,Mathf.Clamp01(t*30f/Mathf.Max(1,CueDuration)),paleFoam);break;
            case VesperCue.Action.UndertowPull:
                if(t>.32f) return false;
                PullArrows(LaneLength*(1f-.79f*Mathf.SmoothStep(0f,1f,t/.32f)),1f,paleFoam);
                Ring(floor,Vector3.right,Vector3.forward,.19f+.39f*Mathf.Sin(Mathf.Clamp01(t/.32f)*Mathf.PI),.08f,sea,1f-t/.32f);break;
            case VesperCue.Action.IdolsWake: {
                float split=.5f,end=CueDuration/30f;
                if(t>end) return false;
                bool inner=t<split;
                Ring(floor,Vector3.right,Vector3.forward,2f,.054f,inner?brassRim:deepWater,inner?.90f:.64f);
                Ring(floor,Vector3.right,Vector3.forward,4f,inner?.026f:.064f,waveGreen,inner?.45f:1f);
                if(!inner) {
                    float wave=Mathf.Lerp(2f,4f,(t-split)/Mathf.Max(.01f,end-split));
                    Ring(floor+Vector3.up*.018f,Vector3.right,Vector3.forward,wave,.045f,paleFoam,.82f);
                }
                if(!inner) for(int i=0;i<12;i++) {
                    var n=Quaternion.Euler(0,i*30f,0)*Vector3.forward;
                    Rod(floor+n*3.60f,floor+n*3.85f,.052f,sea);
                }
                break;
            }
            case VesperCue.Action.WakeInner:
            case VesperCue.Action.WakeOuter: {
                bool inner=kind==VesperCue.Action.WakeInner;
                if(t>(inner?.35f:.31f)) return false;
                GroundBreak(t,inner);break;
            }
            case VesperCue.Action.WallAnchor:
                if(t>CueDuration/30f) return false;
                DrawRootStatus(t);
                if(Time.unscaledTime>=HiddenUntil) {
                    Ring(floor,Vector3.right,Vector3.forward,.43f,.044f,sea,.78f);
                    float emerge=Mathf.SmoothStep(0f,1f,t/.36f);
                    Tentacle(.055f+emerge*(.225f+.030f*Mathf.Sin(t*3.6f)),0f,Time.unscaledTime*.42f);
                }
                break;
            case VesperCue.Action.LessonCall:
                if(Variant!=0) return DrawConditionalLane(t,false,Time.unscaledTime*.42f);
                if(t>CueDuration/30f) return false;
                FloorLane(1.2f,sea,.095f+t*.1f,t*2f);
                Tentacle(.42f+.78f*Mathf.SmoothStep(0,1,t/.36f),
                    Mathf.SmoothStep(0,1,(t-.39f)/.11f),Time.unscaledTime*.42f);break;
            case VesperCue.Action.LessonSlam:
                if(Variant!=0) return DrawConditionalLane(t,true,Time.unscaledTime*.42f);
                if(t>.34f) return false;
                FloorLane(1.2f,pearl,.14f*(1-t/.34f),.34f);
                float retract=Mathf.SmoothStep(0,1,(t-.06f)/.28f);
                Tentacle(Mathf.Lerp(1.2f,.42f,retract),1f-retract,Time.unscaledTime*.42f);break;
            case VesperCue.Action.TentacleMend:
                if(t>.56f) return false;
                if(caster!=null) transform.position=caster.position;
                float progress=t/.56f;
                for(int k=0;k<4;k++) {
                    var radial=Quaternion.Euler(0,k*90+progress*95f,0)*Vector3.forward;
                    var seed=floor+radial*(.42f-.18f*progress)+Vector3.up*(progress*1.31f);
                    Rod(seed-Vector3.up*.08f,seed+Vector3.up*.08f,.034f,pearl);
                    Rod(seed-Vector3.right*.08f,seed+Vector3.right*.08f,.034f,pearl);
                }
                break;
            default:return false;
        }
        return true;
    }
}

public sealed class IllaoiSpiritLabel : MonoBehaviour
{
    GUIStyle label;
    internal string Caption="SPIRIT";
    internal float Width=50f;
    internal Color Edge=new Color(.74f,.56f,.95f);
    internal float VisibleUntil=float.PositiveInfinity;
    internal Vector3 LocalOffset=Vector3.up*1.72f;
    void OnGUI() {
        if(VesperPresentation.HideReviewLabels || Time.unscaledTime>=VisibleUntil) return;
        var camera=Camera.main;if(camera==null) return;
        var screen=camera.WorldToScreenPoint(transform.TransformPoint(LocalOffset));
        if(screen.z<=0 || screen.x<0 || screen.x>Screen.width || screen.y<0 || screen.y>Screen.height) return;
        if(label==null) {
            label=new GUIStyle(GUI.skin.label);
            label.alignment=TextAnchor.MiddleCenter;label.fontStyle=FontStyle.Bold;
            label.normal.textColor=new Color(.97f,.91f,1f);
            label.padding=new RectOffset(1,1,0,0);
        }
        float scale=Mathf.Clamp(Screen.height/760f,.8f,1.7f);
        label.fontSize=Mathf.RoundToInt(10*scale);
        float x=screen.x+18f*scale,y=Screen.height-screen.y-12f*scale;
        var rect=new Rect(Mathf.Clamp(x,0,Screen.width-Width*scale),y,Width*scale,15*scale);
        var before=GUI.color;int depth=GUI.depth;
        GUI.depth=-35;
        GUI.color=new Color(.15f,.085f,.23f,.93f);
        GUI.DrawTexture(rect,Texture2D.whiteTexture);
        GUI.color=Edge;
        GUI.DrawTexture(new Rect(rect.x,y,2*scale,rect.height),Texture2D.whiteTexture);
        GUI.color=Color.white;GUI.Label(rect,Caption,label);
        GUI.color=before;GUI.depth=depth;
    }
}
