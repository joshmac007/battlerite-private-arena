using UnityEngine;

public sealed partial class VesperPresentation
{
    VesperCastFx gate,guard,bell,disc,warning;
    float gateReady,guardReady,canticleReady,flashGate,flashGuard,flashCanticle,flashDiscord,flashSanctuary;

    static void Remove(ref VesperCastFx effect) {
        if(effect!=null) Destroy(effect.gameObject);
        effect=null;
    }
    void ClearArenaEffects() {Remove(ref gate);Remove(ref guard);Remove(ref bell);Remove(ref disc);Remove(ref warning);}
    void ArenaCue(VesperCue cue,Vector3 point,float direction) {
        float now=Time.unscaledTime;
        var kind=cue.Kind;
        string cast=null;
        switch(kind) {
            case VesperCue.Action.DuelWon:
                duelWinner=cue.Actor;duelLoser=cue.Flags;break;
            case VesperCue.Action.Tollgate:
                cast="Tollgate";gateReady=now+7f;flashGate=now+.55f;
                Remove(ref gate);gate=VesperCastFx.Cast(Avatar,point,direction,kind);
                break;
            case VesperCue.Action.GateSpent:
                Remove(ref gate);VesperCastFx.Cast(Avatar,point,direction,kind);break;
            case VesperCue.Action.Hush:
            case VesperCue.Action.Sanctuary:
                bool pair=kind==VesperCue.Action.Sanctuary;
                cast=pair?"Sanctuary":"Hush";
                guardReady=now+8f;flashGuard=now+.65f;if(pair) flashSanctuary=flashGuard;
                Remove(ref guard);guard=VesperCastFx.Cast(Avatar,point,direction,kind);
                int idx=System.Array.IndexOf(actorIds,cue.Flags);
                if(guard!=null && idx>=0) {
                    Transform first=views[idx]==null || views[idx].rig==null ? null : views[idx].Avatar;
                    Transform second=views[1-idx]==null || views[1-idx].rig==null ? null : views[1-idx].Avatar;
                    if(!pair || first==null || second==null || Vector3.Distance(first.position,second.position)>3.02f) second=null;
                    guard.FollowGuard(first,second);
                }
                break;
            case VesperCue.Action.BellDrop:
                Remove(ref guard);Remove(ref bell);bell=VesperCastFx.Cast(Avatar,point,direction,kind);break;
            case VesperCue.Action.BellSpent:
                Remove(ref bell);VesperCastFx.Cast(Avatar,point,direction,kind);break;
            case VesperCue.Action.Canticle:
                cast="Canticle";canticleReady=now+6f;flashCanticle=now+.75f;
                VesperCastFx.Cast(Avatar,point,direction,kind);break;
            case VesperCue.Action.CanticleHeal:
                VesperCastFx.Cast(Avatar,point,direction,kind);break;
            case VesperCue.Action.Discord:
                cast="Discord";undertoneReady=now+6f;flashDiscord=now+.78f;
                VesperCastFx.Cast(Avatar,point,direction,kind);break;
            case VesperCue.Action.DiscordDisc:
                Remove(ref disc);disc=VesperCastFx.Cast(Avatar,point,direction,kind);break;
            case VesperCue.Action.DiscordPulse:
                Remove(ref disc);VesperCastFx.Cast(Avatar,point,direction,kind);break;
            case VesperCue.Action.DummyWindup:
                Remove(ref warning);warning=VesperCastFx.Cast(Avatar,point,0f,kind);
                if(Capture && IsLocal) CaptureEcho("dummy-warning",now+.65f);
                break;
            case VesperCue.Action.DummyImpact:
                Remove(ref warning);
                var impact=VesperCastFx.Cast(Avatar,point,0f,kind);
                if(impact!=null) impact.Struck=cue.Flags!=0;
                break;
        }
        if(cast!=null) {
            yaw=direction;rig.Play(cast,false);
            CaptureEcho(cast.ToLowerInvariant(),now+.37f);
        }
    }
    void ArenaSlots(float now) {
        Slot(new Rect(-24,-73,49,49),"tollgate","Q","TOLLGATE",now>=gateReady,flashGate,gateReady);
        bool sanctuary=exHeld || now<flashSanctuary;
        Slot(new Rect(51,-73,49,49),sanctuary?"sanctuary":"hush",sanctuary?"EX E":"E",sanctuary?"SANCTUARY":"HUSH",now>=guardReady && (!sanctuary || localEnergy>=25),flashGuard,guardReady);
        Slot(new Rect(126,-73,49,49),"canticle","R","CANTICLE",now>=canticleReady && localEnergy>=25,flashCanticle,canticleReady);
    }
}

internal sealed partial class VesperCastFx
{
    Transform guardTarget,linkedTarget;
    internal bool Struck;
    GUIStyle warningText;
    internal void FollowGuard(Transform first,Transform second) {guardTarget=first;linkedTarget=second;}
    bool DrawArena(float t) {
        var floor=Vector3.up*.12f;
        switch(kind) {
            case VesperCue.Action.Tollgate:
                if(t>101f/30f) return false;
                bool armed=t>=11f/30f;
                for(int sign=-1;sign<=1;sign+=2) {
                    var post=floor+Vector3.right*(1.5f*sign);
                    Rod(post,post+Vector3.up*.90f,.055f,gold);
                    Ring(post+Vector3.up*.73f,Vector3.right,Vector3.forward,.21f,.052f,gold,.88f);
                    Ring(post,Vector3.right,Vector3.forward,.28f,.038f,mint,.82f);
                }
                if(armed) Rod(floor-Vector3.right*1.5f,floor+Vector3.right*1.5f,.037f,mint);
                break;
            case VesperCue.Action.Hush:
            case VesperCue.Action.Sanctuary:
                if(t>47f/30f) return false;
                if(t<5f/30f) break;
                if(guardTarget!=null) transform.position=guardTarget.position;
                Shield(floor,t);
                if(linkedTarget!=null) {
                    var end=transform.InverseTransformPoint(linkedTarget.position)+floor;
                    Shield(end,t);Rod(floor+Vector3.up*.62f,end+Vector3.up*.62f,.022f,mint);
                }
                break;
            case VesperCue.Action.BellDrop:
                if(t>3f) return false;
                Ring(floor,Vector3.right,Vector3.forward,.54f,.026f,mint,.62f);
                var lip=floor+Vector3.up*.25f;
                Ring(lip,Vector3.right,Vector3.forward,.31f,.052f,gold,1);
                for(int i=0;i<6;i++) {
                    var dir=Quaternion.Euler(0,i*60,0)*Vector3.forward;
                    Rod(lip+dir*.30f,lip+dir*.12f+Vector3.up*.37f,.035f,gold);
                }
                Rod(lip+Vector3.forward*.30f,lip+Vector3.right*.09f+Vector3.up*.20f,.032f,mint);
                break;
            case VesperCue.Action.Canticle:
                if(t>.2f+2f*pathLength/12f+.08f) return false;
                if(t<.20f) break;
                float leg=(t-.20f)*12f;
                float fromOrigin=leg<pathLength?leg:Mathf.Max(0f,2f*pathLength-leg);
                var pulse=floor+Vector3.up*.48f-Vector3.forward*(pathLength-fromOrigin);
                Color hue=leg<pathLength?mint:gold;
                Ring(pulse,Vector3.right,Vector3.up,.31f,.075f,hue,1);
                Spark(pulse,.12f,.18f,hue,1);break;
            case VesperCue.Action.Discord:
                if(t>.3f+7f/24f) return false;
                var bolt=Vector3.up*.78f+Vector3.forward*Mathf.Max(0f,(t-.3f)*24f);
                Spark(bolt,.15f,.36f,ember,1);
                Ring(bolt,Vector3.right,Vector3.up,.23f,.046f,gold,1);break;
            case VesperCue.Action.DiscordDisc:
                if(t>.6f) return false;
                Ring(floor,Vector3.right,Vector3.forward,1.25f,.05f,ember,1f);
                Ring(floor,Vector3.right,Vector3.forward,.18f+1.04f*t/.6f,.035f,gold,.8f);break;
            case VesperCue.Action.DummyWindup:
                if(t>1f) return false;
                Ring(floor,Vector3.right,Vector3.forward,.9f,.077f,ember,1f);
                Ring(floor+Vector3.up*.013f,Vector3.right,Vector3.forward,.1f+.79f*t,.040f,new Color(1f,.42f,.13f),.76f);
                for(int i=0;i<4;i++) {
                    var radial=Quaternion.Euler(0,i*90,0)*Vector3.forward;
                    Rod(floor+radial*.91f,floor+radial*.73f,.033f,ember);
                }
                break;
            case VesperCue.Action.DummyImpact:
                if(t>.40f) return false;
                Color hit=Struck?ember:new Color(.78f,.53f,.46f);
                Ring(floor,Vector3.right,Vector3.forward,.9f,.087f,hit,1f-t/.4f);
                Ring(floor+Vector3.up*.025f,Vector3.right,Vector3.forward,.18f+1.82f*t,.08f,hit,1f-t/.4f);
                if(Struck) Spark(floor+Vector3.up*.33f,.19f,.40f,gold,1f-t/.4f);
                break;
            case VesperCue.Action.KnellRelease:
                if(t>.52f) return false;
                float fade=1f-t/.52f;
                Ring(floor,Vector3.right,Vector3.forward,.15f+t*2.8f,.08f,ember,fade);
                Ring(floor+Vector3.up*(.18f+t*.45f),Vector3.right,Vector3.forward,.28f+t*1.4f,.04f,gold,fade);
                for(int j=0;j<6;j++) {
                    var ray=Quaternion.Euler(0,j*60,0)*Vector3.forward;
                    Spark(floor+ray*(.34f+t*1.5f)+Vector3.up*(.48f+Mathf.Sin(t*7f)*.39f),.05f,.11f,gold,fade);
                }
                break;
            case VesperCue.Action.GateSpent:
            case VesperCue.Action.DiscordPulse:
            case VesperCue.Action.BellSpent:
            case VesperCue.Action.CanticleHeal:
                if(t>.5f) return false;
                bool heal=kind==VesperCue.Action.BellSpent || kind==VesperCue.Action.CanticleHeal;
                Color tint=heal?mint:kind==VesperCue.Action.DiscordPulse?ember:gold;
                Ring(floor+Vector3.up*(heal?t*.8f:0f),Vector3.right,Vector3.forward,.2f+t*2.1f,.062f,tint,1f-t*2f);
                break;
            default: return DrawIllaoi(t);
        }
        return true;
    }
    void OnGUI() {
        if(kind!=VesperCue.Action.DummyWindup || Camera.main==null) return;
        var screen=Camera.main.WorldToScreenPoint(transform.position+Vector3.up*.28f+Vector3.forward*.82f);
        if(screen.z<=0) return;
        if(warningText==null) {
            warningText=new GUIStyle(GUI.skin.label);
            warningText.fontStyle=FontStyle.Bold;warningText.alignment=TextAnchor.MiddleCenter;
            warningText.normal.textColor=new Color(1f,.80f,.73f);
        }
        float scale=Mathf.Clamp(Screen.height/850f,.85f,2f);
        warningText.fontSize=Mathf.RoundToInt(11f*scale);
        var r=new Rect(screen.x-52f*scale,Screen.height-screen.y-15f*scale,104f*scale,17f*scale);
        Color before=GUI.color;
        GUI.color=new Color(.15f,.04f,.026f,.84f);
        GUI.DrawTexture(r,Texture2D.whiteTexture);
        GUI.color=Color.white;GUI.Label(r,"DUMMY STRIKE",warningText);GUI.color=before;
    }
    void Shield(Vector3 at,float t) {
        Color color=kind==VesperCue.Action.Sanctuary?gold:mint;
        Ring(at,Vector3.right,Vector3.forward,.56f,.043f,color,.82f);
        for(int i=0;i<3;i++) {
            var side=Quaternion.Euler(0,i*120+t*38,0)*Vector3.right;
            var foot=at+side*.30f+Vector3.up*.15f;
            var mid=at+side*.58f+Vector3.up*.65f;
            var top=at+side*.40f+Vector3.up*1.2f;
            Rod(foot,mid,.03f,color);Rod(mid,top,.028f,color);
        }
    }
}
