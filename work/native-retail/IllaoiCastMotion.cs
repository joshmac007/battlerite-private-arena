using UnityEngine;

internal sealed partial class VesperRig
{
    internal void PlayIllaoiEvent(string clip,float age) {
        Play(clip,false);
        if(Playing==clip && age>0f) started-=age;
    }
}

internal sealed partial class VesperCastFx
{
    float spiritReturningAt=-1f;
    Vector3 spiritReturnStart;
    Transform wakeIdol;
    Vector3 groundedIdol;
    bool idolContactSampled;
    Vector3 stepVictim;
    bool stepVictimSampled;
    float stepCrossing;
    bool sampledStepSilhouette;
    Vector3 wakeContact;
    int wakeRecipient;

    internal void SetWakeContact(int recipient,Vector3 world) {
        wakeContact=transform.InverseTransformPoint(world);wakeContact.y=floorHeight;
        wakeRecipient=recipient;
    }
    void WakeContactResponse(float u) {
        if(wakeRecipient==0 || u>=1f) return;
        float opacity=1f-Mathf.SmoothStep(0f,1f,u);
        if(wakeRecipient==2) {
            // The echo splits inward at its own diamond; its subsequent
            // return and Vessel status are separate host events.
            float opening=Mathf.Sin(u*Mathf.PI);
            for(int k=0;k<4;k++) {
                var r=Quaternion.Euler(0,45f+90f*k,0)*Vector3.forward;
                var a=wakeContact+r*(.17f+.33f*opening)+Vector3.up*(.74f+.30f*u);
                var jaw=a+r*.13f+Vector3.up*.18f;
                Rod(a,jaw,.046f*opacity,spiritSilk);Rod(jaw,jaw-r*.05f+Vector3.up*.18f,.032f*opacity,spiritLight);
            }
        } else {
            // A short displaced waterline at the live body marks even a fully
            // guarded contact, without falsely claiming health loss.
            Vector3 away=wakeContact;away.y=0f;
            if(away.sqrMagnitude<.01f) away=Vector3.forward;else away.Normalize();
            var side=Vector3.Cross(Vector3.up,away);
            float peak=Mathf.Sin(u*Mathf.PI);
            var baseAt=wakeContact-away*.22f;
            for(int i=-1;i<=1;i++) {
                var toe=baseAt+side*(i*.23f)+Vector3.up*.12f;
                var foam=toe+away*(.23f+.18f*u)+side*(i*.13f)+Vector3.up*((.51f+.33f*peak)*(i==0?1f:.78f));
                Rod(toe,foam,.066f*opacity,deepWater);
                Rod(foam,foam+away*.16f+Vector3.up*(.17f*opacity),.041f*opacity,paleFoam);
            }
        }
    }

    internal void SetStepVictim(Vector3 world,float crossing) {
        stepVictim=transform.InverseTransformPoint(world);stepVictim.y=floorHeight;
        stepVictimSampled=true;stepCrossing=crossing;
    }
    void DrawStepContact(float t,float span,float travel) {
        if(!stepVictimSampled) {
            if(Opponent==null) Opponent=VesperPresentation.VesselTarget;
            if(Opponent==null) return;
            var local=transform.InverseTransformPoint(Opponent.position);
            SetStepVictim(Opponent.position,travel*(span>0f?Mathf.Clamp01(1f+local.z/span):1f));
        }
        float after=t-stepCrossing;
        if(after>=0f && after<.165f && !sampledStepSilhouette) {
            sampledStepSilhouette=true;
            if(CaptureSpiritPose(Opponent,true)>0) {
                var camera=Camera.main;
                var towardCamera=camera!=null?transform.InverseTransformDirection(-camera.transform.forward)*.041f:Vector3.zero;
                spiritModel.localPosition=stepVictim-Vector3.up*floorHeight+towardCamera;
                spiritModel.localScale=Vector3.one*1.048f;
            }
        }
        if(after>=.165f && spiritModel!=null && spiritModel.gameObject.activeSelf) spiritModel.gameObject.SetActive(false);
        float u=after/.29f;
        if(u<0f || u>=1f) return;
        float life=1f-u,rise=Mathf.Sin(Mathf.Clamp01(u*4f)*Mathf.PI*.5f);
        Vector3 strike=stepVictim+Vector3.back*.12f+Vector3.up*.95f;
        Color outline=new Color(.17f,.095f,.055f);
        Color amber=new Color(.92f,.48f,.115f);
        for(int s=-1;s<=1;s+=2) {
            var slash=strike+Vector3.right*(s*.19f);
            var corner=slash+Vector3.right*(s*(.15f+.20f*rise))+Vector3.up*(.17f+.12f*rise);
            var tip=corner+Vector3.right*(s*.16f*life)+Vector3.forward*.12f+Vector3.up*(.18f*life);
            Rod(slash,corner,.087f*life,outline);Rod(corner,tip,.068f*life,outline);
            var lift=Vector3.up*.027f;
            Rod(slash+lift,corner+lift,.048f*life,amber);Rod(corner+lift,tip+lift,.038f*life,amber);
        }
        Ring(stepVictim,Vector3.right,Vector3.forward,.27f+.32f*rise,.045f*life,brassRim,life);
    }

    Material ShadeImpactRim(Vector3[] normals) {
        var shader=Shader.Find("Unlit/Transparent Cutout");
        if(shader==null || !shader.isSupported) shader=Shader.Find("Standard");
        if(shader==null || !shader.isSupported) return material;
        spiritMaterial=new Material(shader){name="Harsh Lesson | contact rim"};
        if(spiritMaterial.HasProperty("_Color")) spiritMaterial.color=Color.white;
        if(spiritMaterial.HasProperty("_Mode")) {
            spiritMaterial.SetFloat("_Mode",1);
            spiritMaterial.SetFloat("_Glossiness",0);
            spiritMaterial.SetOverrideTag("RenderType","TransparentCutout");
            spiritMaterial.EnableKeyword("_ALPHATEST_ON");
        }
        if(spiritMaterial.HasProperty("_Cutoff")) spiritMaterial.SetFloat("_Cutoff",.44f);
        spiritMaterial.renderQueue=2450;
        var camera=Camera.main;
        var eye=camera!=null?transform.InverseTransformDirection(-camera.transform.forward):Vector3.up;
        var vertices=spiritMesh.vertices;
        var bounds=spiritMesh.bounds;
        var uv=new Vector2[normals.Length];
        for(int i=0;i<uv.Length;i++) uv[i]=new Vector2(1f-Mathf.Abs(Vector3.Dot(normals[i],eye)),
            Mathf.InverseLerp(bounds.min.y,bounds.max.y,vertices[i].y));
        spiritMesh.uv=uv;
        const int width=48,height=32;
        spiritRamp=new Texture2D(width,height,TextureFormat.RGBA32,false);
        spiritRamp.name="Shoulder contour | ink and amber";
        spiritRamp.wrapMode=TextureWrapMode.Clamp;
        var pixels=new Color[width*height];
        for(int y=0;y<height;y++) for(int x=0;x<width;x++) {
            float h=y/(height-1f),rim=x/(width-1f);
            var color=Color.Lerp(new Color(.75f,.38f,.075f),new Color(.125f,.064f,.040f),Mathf.SmoothStep(0,1,(rim-.80f)/.11f));
            color.a=rim>.44f && h>.37f && h<.88f?1f:0f;
            pixels[y*width+x]=color;
        }
        spiritRamp.SetPixels(pixels);spiritRamp.Apply(false,true);
        spiritMaterial.mainTexture=spiritRamp;
        return spiritMaterial;
    }

    void MissAirRibbon(float head,float span,float t,float travel) {
        float opacity=1f-Mathf.Clamp01((t-travel)/.21f);
        if(span<.6f || t<.025f || opacity<=0f) return;
        float sweep=Mathf.Clamp01(t/travel);
        // The missed swing carries on above the floor. Its pale leading edge
        // and deep-water underside stand apart from the warm stone on both seats.
        var far=Vector3.forward*head+Vector3.right*.43f+Vector3.up*(.59f+.32f*Mathf.Sin(sweep*Mathf.PI));
        var tail=Vector3.forward*Mathf.Max(-span,head-1.56f*opacity)+Vector3.left*.14f+Vector3.up*.43f;
        var last=tail;
        for(int j=1;j<=7;j++) {
            float u=j/7f;
            var p=Vector3.Lerp(tail,far,u)+Vector3.right*(.31f*Mathf.Sin(u*Mathf.PI))+Vector3.up*(.26f*Mathf.Sin(u*Mathf.PI));
            float width=(.014f+.061f*u)*opacity;
            Rod(last,p,width,deepWater);
            Rod(last+Vector3.up*.015f,p+Vector3.up*.015f,width*.47f,paleFoam);
            last=p;
        }
    }

    // The floor diamond stays on the server point throughout all four seconds.
    // Displace only the visible echo as the priestess pulls it free.
    Vector3 SpiritPeel(float t) {
        float rise=Mathf.Clamp01(t/.32f);
        float settle=Mathf.Clamp01((t-.14f)/.39f);
        float sweep=Mathf.Sin(rise*Mathf.PI*.5f)*(1f-Mathf.SmoothStep(0f,1f,settle));
        return Vector3.back*(.62f*sweep)+Vector3.up*(.39f*sweep+.13f*Mathf.Sin(rise*Mathf.PI));
    }
    internal void BeginSpiritReturn() {
        if(spiritReturningAt>=0f) return;
        spiritReturningAt=Time.unscaledTime;
        spiritReturnStart=spiritModel!=null?spiritModel.localPosition:
            Vector3.up*.3f+SpiritPeel(Mathf.Max(0f,Time.unscaledTime-born));
        if(tellLabel!=null) tellLabel.enabled=false;
    }
    bool DrawSpiritReturn() {
        if(Opponent==null) Opponent=VesperPresentation.VesselTarget;
        if(Opponent==null) return false;
        float u=(Time.unscaledTime-spiritReturningAt)/.40f;
        if(u>=1f) return false;
        float travel=Mathf.SmoothStep(0f,1f,u);
        var end=transform.InverseTransformPoint(Opponent.position);
        var offset=Vector3.Lerp(spiritReturnStart,end,travel)+Vector3.up*(.39f*Mathf.Sin(u*Mathf.PI));
        if(spiritModel!=null) {
            spiritModel.localPosition=offset;
            spiritModel.localScale=Vector3.one*Mathf.Lerp(1f,.37f,Mathf.SmoothStep(0f,1f,(u-.25f)/.75f));
        } else Spark(offset+Vector3.up*.65f,.14f,.30f,spiritSilk,1f-u);
        var tail=Vector3.Lerp(spiritReturnStart,end,Mathf.Max(0f,travel-.24f));
        for(int j=-1;j<=1;j+=2) {
            var tip=offset+Vector3.up*.59f;
            var fold=Vector3.Lerp(tail+Vector3.up*.58f,tip,.55f)+Vector3.right*(j*.17f*(1f-u));
            Rod(tail+Vector3.up*.53f,fold,.018f,spiritSilk);Rod(fold,tip,.025f,spiritLight);
        }
        return true;
    }
    Vector3 IdolGround() {
        if(idolContactSampled) return groundedIdol;
        if(caster!=null) {
            foreach(var t in caster.GetComponentsInChildren<Transform>())
                if(t.name=="Idol") {wakeIdol=t;break;}
        }
        // Project the carved idol's bottom onto the floor, using its presented
        // pose rather than a world-axis offset that would rotate incorrectly.
        if(wakeIdol!=null) groundedIdol=transform.InverseTransformPoint(wakeIdol.TransformPoint(new Vector3(.16f,-.46f,.06f)));
        groundedIdol.y=floorHeight;
        var horizontal=new Vector2(groundedIdol.x,groundedIdol.z);
        if(horizontal.sqrMagnitude>1.2f*1.2f) {
            horizontal=horizontal.normalized*1.2f;groundedIdol.x=horizontal.x;groundedIdol.z=horizontal.y;
        }
        idolContactSampled=true;
        return groundedIdol;
    }
    static readonly Color deepWater=new Color(.06f,.30f,.30f);
    static readonly Color waveGreen=new Color(.24f,.64f,.51f);
    static readonly Color paleFoam=new Color(.50f,.74f,.58f);
    void GroundBreak(float t,bool inner) {
        float duration=inner?.35f:.31f;
        float u=Mathf.Clamp01(t/duration);
        float width=inner?2f:4f;
        Vector3 origin=inner?IdolGround():Vector3.up*floorHeight;
        var floor=Vector3.up*floorHeight;
        float opacity=1f-Mathf.SmoothStep(0f,1f,u);
        // The impact rim identifies the actual hit on the host tick. The
        // smaller rolling wave is secondary motion from the idol contact.
        Ring(floor,Vector3.right,Vector3.forward,width,.052f,inner?brassRim:waveGreen,opacity);
        float crest=1f-(1f-u)*(1f-u);
        int count=inner?20:27;
        float step=360f/count;
        for(int i=0;i<count;i++) {
            float angle=step*i+7f;
            var a=Quaternion.Euler(0,angle,0)*Vector3.forward;
            var b=Quaternion.Euler(0,angle+step*.98f,0)*Vector3.forward;
            var left=Vector3.Lerp(inner?origin:floor+a*3.25f,floor+a*width,crest);
            var right=Vector3.Lerp(inner?origin:floor+b*3.25f,floor+b*width,crest);
            float swell=(inner?.53f:.41f)*Mathf.Sin(Mathf.PI*u);
            float thickness=(inner?.23f:.33f)*Mathf.Sin(Mathf.PI*u);
            var highA=left-a*thickness+Vector3.up*(swell*(.77f+.23f*Mathf.Sin(angle*Mathf.Deg2Rad*3f)));
            var highB=right-b*thickness+Vector3.up*(swell*(.77f+.23f*Mathf.Sin((angle+step)*Mathf.Deg2Rad*3f)));
            int n=positions.Count;
            Vertex(left,deepWater,opacity*.90f);Vertex(right,deepWater,opacity*.90f);
            Vertex(highA,waveGreen,opacity);Vertex(highB,waveGreen,opacity);
            Triangle(n,n+2,n+1);Triangle(n+1,n+2,n+3);
            if(i%4!=1) Rod(highA,highB,(i%4==2?.036f:.019f)*opacity,paleFoam);
        }
        WakeContactResponse(u);
    }
}
