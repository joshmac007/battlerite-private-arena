using UnityEngine;

internal sealed partial class VesperCastFx
{
    internal int Variant;
    internal float ProximityUntil,EmpowerUntil;
    bool RootEmpowered;
    bool targetIsLocal;
    Vector3 spentPoint;
    IllaoiSpiritLabel tellLabel;
    static readonly Color vesselInk=new Color(.22f,.10f,.27f);
    static readonly Color vesselRose=new Color(.87f,.48f,.78f);
    static readonly Color wakeAmber=new Color(.88f,.58f,.18f);
    static readonly Color wakeInk=new Color(.28f,.16f,.07f);

    internal void SetupTell(int variant,float age,bool victimLocal) {
        Variant=variant;targetIsLocal=victimLocal;born-=age;
        if(kind==VesperCue.Action.SpiritAnchor) {
            Label(targetIsLocal?"SPIRIT  /  TETHER":"SPIRIT  /  STRIKE",89f,spiritSilk);
        } else if(kind==VesperCue.Action.SpiritSpent && Variant==IllaoiTellState.Vessel) {
            spentPoint=transform.position;
            var shader=Shader.Find("Sprites/Default") ?? Shader.Find("Particles/Alpha Blended");
            if(shader!=null) material.shader=shader;
            Label(targetIsLocal?"VESSEL  /  AVOID WALLS":"VESSEL",targetIsLocal?126f:52f,vesselRose);
            tellLabel.enabled=false;
        } else if(kind==VesperCue.Action.WallAnchor && Variant==IllaoiTellState.Empowered) {
            Label("EMPOWERED WALL",91f,wakeAmber);
            tellLabel.VisibleUntil=Mathf.Min(tellLabel.VisibleUntil,born+1f);
            tellLabel.LocalOffset=Vector3.up*1.22f;
        } else if(kind==VesperCue.Action.LessonCall && Variant!=0) {
            bool vessel=Variant==IllaoiTellState.Vessel;
            Label(targetIsLocal?"DODGE LANE":vessel?"VESSEL STRIKE":"EMPOWERED STRIKE",
                targetIsLocal?74f:vessel?84f:105f,vessel?vesselRose:wakeAmber);
            tellLabel.LocalOffset=Vector3.forward*(LaneLength*.74f)+Vector3.up*.42f;
        }
    }
    void Label(string caption,float width,Color color) {
        tellLabel=gameObject.AddComponent<IllaoiSpiritLabel>();
        tellLabel.Caption=caption;tellLabel.Width=width;tellLabel.Edge=color;
        tellLabel.VisibleUntil=born+CueDuration/30f;
    }
    bool DrawVessel(float t) {
        if(t>=CueDuration/30f) return false;
        Transform victim=VesperPresentation.VesselTarget;
        if(tellLabel!=null) tellLabel.enabled=victim!=null;
        if(victim==null) return true;
        transform.position=victim.position;
        var floor=Vector3.up*.15f;
        if(t<.30f) {
            var previous=transform.InverseTransformPoint(spentPoint)+Vector3.up*.71f;
            var here=Vector3.up*.65f;
            var travel=Vector3.Lerp(previous,here,Mathf.Clamp01(t/.26f));
            var tail=Vector3.Lerp(previous,here,Mathf.Clamp01((t-.09f)/.26f));
            Rod(tail,travel,.035f,vesselRose);
            Spark(travel,.075f,.095f,spiritLight,1f-t/.30f);
        }
        // A moving broken ring denotes a player affected by Vessel. The fixed
        // square and crystal belong only to the still-strikeable spirit.
        for(int i=0;i<3;i++) {
            float from=i*120f+t*28f;
            Arc(floor,.63f,from,from+66f,.045f,vesselInk);
            Arc(floor+Vector3.up*.009f,.62f,from,from+66f,.025f,vesselRose);
            float angle=(from+33f)*Mathf.Deg2Rad;
            var radial=new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle));
            Rod(floor+radial*.62f,floor+radial*.54f+Vector3.up*.24f,.035f,vesselRose);
        }
        return true;
    }
    void SpiritLimit(Vector3 body) {
        float distance=Mathf.Sqrt(body.x*body.x+body.z*body.z);
        if(distance<4.5f || distance>6.3f) return;
        float angle=Mathf.Atan2(body.x,body.z)*Mathf.Rad2Deg;
        var floor=Vector3.up*.14f;
        // Only the edge in the victim's escape direction is highlighted.
        for(int i=-2;i<=2;i++) {
            float from=angle+i*9f-3.3f;
            Arc(floor,6f,from,from+6.6f,.040f,vesselInk);
            Arc(floor+Vector3.up*.009f,6f,from,from+6.6f,.019f,vesselRose);
        }
    }
    void DrawRootStatus(float t) {
        var floor=Vector3.up*.14f;
        if(Time.unscaledTime<ProximityUntil) {
            // The host tests four units around real solid terrain. Show the
            // known live root's reach, without inventing a root at the victim.
            for(int i=0;i<16;i++) {
                float a=22.5f*i;
                Arc(floor,4f,a,a+8f,.028f,vesselRose);
            }
        }
        RootEmpowered=Time.unscaledTime<EmpowerUntil;
        if(!RootEmpowered) return;
        if(tellLabel!=null) tellLabel.enabled=Time.unscaledTime>=HiddenUntil;
        if(t<.45f)
            Ring(floor,Vector3.right,Vector3.forward,.29f+t*2.2f,.046f,wakeAmber,1f-t/.45f);
        Ring(floor,Vector3.right,Vector3.forward,.68f,.055f,wakeInk,.95f);
        Ring(floor+Vector3.up*.018f,Vector3.right,Vector3.forward,.68f,.026f,wakeAmber,1f);
        for(int j=0;j<5;j++) {
            var r=Quaternion.Euler(0,j*72f,0)*Vector3.forward;
            var side=Vector3.Cross(Vector3.up,r);
            var baseAt=floor+r*.46f+Vector3.up*.21f;
            var peak=floor+r*.56f+Vector3.up*(.57f+.05f*Mathf.Sin(t*5f));
            Rod(baseAt-side*.10f,peak,.032f,wakeAmber);
            Rod(peak,baseAt+side*.10f,.032f,wakeAmber);
        }
    }
    bool DrawConditionalLane(float t,bool impact,float wallPhase) {
        float duration=CueDuration/30f;
        if(impact ? t>.34f : t>=duration || duration<=0f) return false;
        bool vessel=Variant==IllaoiTellState.Vessel;
        Color rim=vessel?vesselRose:wakeAmber;
        Color under=vessel?vesselInk:wakeInk;
        float progress=impact?Mathf.Clamp01(t/.34f):Mathf.Clamp01(t/duration);
        float opacity=impact?1f-progress:1f;
        var floor=Vector3.up*.12f;
        var end=Vector3.forward*LaneLength;
        // Both bounds remain visible throughout the countdown; the moving
        // crossbar reaches the far cap on the host's impact tick.
        for(int s=-1;s<=1;s+=2) {
            var edge=floor+Vector3.right*(.6f*s);
            FloorStroke(edge,edge+end,.050f,under,opacity);
            FloorStroke(edge+Vector3.up*.01f,edge+end+Vector3.up*.01f,.024f,rim,opacity);
        }
        FloorStroke(floor+end-Vector3.right*.60f,floor+end+Vector3.right*.60f,.033f,rim,opacity);
        if(!impact) {
            var bar=floor+end*progress+Vector3.up*.013f;
            FloorStroke(bar-Vector3.right*.52f,bar+Vector3.right*.52f,.035f,rim,.85f);
            for(float z=.46f;z<LaneLength-.20f;z+=.83f) {
                var tip=floor+Vector3.forward*z;
                for(int side=-1;side<=1;side+=2) {
                    var tail=tip-Vector3.forward*.18f+Vector3.right*(side*.13f);
                    FloorStroke(tail,tip,.028f,rim,.92f);
                    if(!vessel) FloorStroke(tail-Vector3.forward*.13f,tip-Vector3.forward*.13f,.02f,rim,.66f);
                }
            }
            float lash=Mathf.SmoothStep(0,1,(progress-.76f)/.24f);
            Tentacle(.50f+.70f*Mathf.SmoothStep(0,1,progress/.7f),lash,wallPhase);
        } else {
            float retract=Mathf.SmoothStep(0,1,(progress-.18f)/.82f);
            Tentacle(Mathf.Lerp(1.2f,.42f,retract),1f-retract,wallPhase);
            // Impact accent uses the confirmed lane, never the target's new position.
            for(float z=.3f;z<LaneLength;z+=.64f) {
                var n=floor+Vector3.forward*z+Vector3.up*(.28f*Mathf.Sin(progress*Mathf.PI));
                Spark(n,.067f,.11f,rim,opacity);
            }
        }
        return true;
    }
}
