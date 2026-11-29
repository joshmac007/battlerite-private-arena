using UnityEngine;

// The planted toe stays in world space while the native capsule continues to walk.
internal sealed partial class VesperRig
{
    static readonly Vector3 PlantSoleLocal=new Vector3(0f,-.145f,.1f);
    Transform plantHip,plantChest;
    readonly Transform[] pivotFeet=new Transform[2];
    int supportFoot=-1;
    float pivotBegin,turnFrom;
    int turnSign;
    Vector3 toeAnchor;
    Quaternion heelRotation;
    internal float PlantWeight {get;private set;}
    internal float SwingLift {get;private set;}
    internal int PlantSide {get{return supportFoot+1;}}
    internal Vector3 GroundAnchor {get{return toeAnchor;}}
    internal Vector3 PlantedSole {get{return supportFoot<0?Vector3.zero:pivotFeet[supportFoot].TransformPoint(PlantSoleLocal);}}

    internal void BeginFootPlant(float now,float from,Vector3 movement) {
        if(pivotFeet[0]==null) foreach(var b in bones) {
            if(b.name=="Foot.L") pivotFeet[0]=b;
            if(b.name=="Foot.R") pivotFeet[1]=b;
            if(b.name=="Hips") plantHip=b;
            if(b.name=="Chest") plantChest=b;
        }
        if(pivotFeet[0]==null || pivotFeet[1]==null || plantHip==null) return;
        var left=pivotFeet[0].TransformPoint(PlantSoleLocal);
        var right=pivotFeet[1].TransformPoint(PlantSoleLocal);
        // Prefer the lower foot; when both are down, use the one under the new travel direction.
        supportFoot=left.y-right.y<.10f*Vector3.Dot(left-right,movement) ? 0:1;
        toeAnchor=supportFoot==0?left:right;
        heelRotation=pivotFeet[supportFoot].rotation;
        pivotBegin=now;turnFrom=from;turnSign=supportFoot==0?-1:1;
        PlantWeight=1f;SwingLift=0f;
    }

    internal void EndFootPlant() {supportFoot=-1;PlantWeight=0f;SwingLift=0f;}

    internal float TurnFacing(float current,float target,float response,float dt) {
        if(supportFoot<0) return Mathf.LerpAngle(current,target,1f-Mathf.Exp(-dt*response));
        float delta=Mathf.DeltaAngle(turnFrom,target);
        if(Mathf.Abs(delta)>179f) delta=turnSign*Mathf.Abs(delta);
        return turnFrom+delta*Mathf.SmoothStep(0f,1f,(Time.unscaledTime-pivotBegin)/.102f);
    }

    static void PlaceAnkle(Transform foot,Vector3 target) {
        var lower=foot.parent;var upper=lower.parent;
        var hip=upper.position;var knee=lower.position;
        float thigh=(knee-hip).magnitude,shin=(foot.position-knee).magnitude;
        var aim=target-hip;float reach=aim.magnitude;
        if(reach<.001f) return;
        var axis=aim/reach;
        float distance=Mathf.Clamp(reach,Mathf.Abs(thigh-shin)+.0001f,thigh+shin-.0001f);
        float along=(thigh*thigh+distance*distance-shin*shin)/(2f*distance);
        var bend=Vector3.ProjectOnPlane(knee-hip,axis);
        if(bend.sqrMagnitude<.000001f) bend=Vector3.ProjectOnPlane(upper.root.forward,axis);
        var desiredKnee=hip+axis*along+bend.normalized*Mathf.Sqrt(Mathf.Max(0f,thigh*thigh-along*along));
        upper.rotation=Quaternion.FromToRotation(knee-hip,desiredKnee-hip)*upper.rotation;
        lower.rotation=Quaternion.FromToRotation(foot.position-lower.position,hip+axis*distance-lower.position)*lower.rotation;
    }

    internal void PoseFootPlant() {
        if(supportFoot<0) return;
        float age=Time.unscaledTime-pivotBegin;
        if(age>=.19f || !loop) {EndFootPlant();return;}
        PlantWeight=1f-Mathf.SmoothStep(0f,1f,(age-.082f)/.108f);
        float swing=Mathf.Sin(Mathf.PI*Mathf.Clamp01(age/.19f));
        var foot=pivotFeet[supportFoot];var free=pivotFeet[1-supportFoot];
        var desiredRotation=Quaternion.Slerp(foot.rotation,heelRotation,PlantWeight);
        float freeBaseY=free.position.y;
        var freeTarget=free.position+Vector3.up*(swing*.103f);
        var freeRotation=free.rotation;
        var soleOffset=Vector3.Scale(PlantSoleLocal,foot.lossyScale);
        var ankle=Vector3.Lerp(foot.position,toeAnchor-desiredRotation*soleOffset,PlantWeight);
        plantHip.position+=Vector3.down*(swing*.057f);
        // Shift the pelvis just enough to keep the supporting leg within reach.
        var shin=foot.parent;var thigh=shin.parent;
        float limit=(shin.position-thigh.position).magnitude+(foot.position-shin.position).magnitude-.009f;
        var offset=ankle-thigh.position;
        if(offset.magnitude>limit) plantHip.position+=offset.normalized*Mathf.Min(.47f,offset.magnitude-limit)*PlantWeight;
        PlaceAnkle(foot,ankle);foot.rotation=desiredRotation;
        PlaceAnkle(free,freeTarget);free.rotation=freeRotation;
        SwingLift=free.position.y-freeBaseY;
        if(plantChest!=null) plantChest.localRotation*=Quaternion.Euler(-3f*swing,-turnSign*9f*swing,0f);
    }
}
