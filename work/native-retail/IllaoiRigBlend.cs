using UnityEngine;

internal sealed partial class VesperRig
{
    struct BonePose {
        public Vector3 Position;
        public Quaternion Rotation;
        public BonePose(Vector3 p,Quaternion q) {Position=p;Rotation=q;}
        public static BonePose Mix(BonePose a,BonePose b,float u) {
            return new BonePose(Vector3.Lerp(a.Position,b.Position,u),Quaternion.Slerp(a.Rotation,b.Rotation,u));
        }
    }
    bool[] legBones;
    BonePose[] previousPose,blendOrigin,blendLead;
    Clip runClip;
    bool wantsRun;
    float stridePhase,gaitWeight,blendDuration,footwork;
    float priorDelta,lastPoseAt=-1f;
    internal float BlendWeight {get;private set;}

    void PrepareIllaoiMotion() {
        runClip=clips["Run"];
        legBones=new bool[bones.Length];
        previousPose=new BonePose[bones.Length];
        blendOrigin=new BonePose[bones.Length];
        blendLead=new BonePose[bones.Length];
        for(int i=0;i<bones.Length;i++) {
            var n=bones[i].name;
            legBones[i]=n.StartsWith("Foot.") || n.StartsWith("Thigh.") || n.StartsWith("Shin.");
        }
    }
    void StartBlend(string name,bool repeat) {
        bool guard=name=="Stone Brace" || name=="Deep Brace" || name=="Brace Counter";
        bool step=name=="Harsh Lesson Hit" || name=="Harsh Lesson Miss" || name=="Breaker Step";
        bool slam=name=="Call and Response" || name=="Slam Recovery";
        blendDuration=repeat?.13f:step?.045f:guard || slam || name=="Spirit Haul"?.055f:.085f;
        footwork=repeat || name=="Idol's Wake" || step ? 0f :
            slam || name=="Spirit Haul" ? .15f :
            name=="Idol Strike" || name=="Brace Counter" ? .44f : .78f;
        // Carry a short part of the previous motion through the handoff. Capture
        // the displayed pose, including any blend a second button interrupted.
        float lead=priorDelta>.001f && Time.unscaledTime-lastPoseAt<.10f ? Mathf.Min(2f,.022f/priorDelta) : 0f;
        for(int i=0;i<bones.Length;i++) {
            var pose=new BonePose(bones[i].localPosition,bones[i].localRotation);
            blendOrigin[i]=blendLead[i]=pose;
            if(lead==0f) continue;
            var last=previousPose[i];
            blendLead[i]=new BonePose(pose.Position+Vector3.ClampMagnitude((pose.Position-last.Position)*lead,.04f),
                Quaternion.RotateTowards(pose.Rotation,Quaternion.SlerpUnclamped(last.Rotation,pose.Rotation,1f+lead),12f));
        }
    }
    BonePose Sample(Clip clip,int bone,int frame,int next,float mix) {
        int a=frame*bones.Length+bone,b=next*bones.Length+bone;
        return new BonePose(Vector3.Lerp(clip.Positions[a],clip.Positions[b],mix),
            Quaternion.Slerp(clip.Rotations[a],clip.Rotations[b],mix));
    }
    void PoseIllaoi(float frame) {
        float now=Time.unscaledTime,age=now-started;
        float runFrame=stridePhase*(runClip.Frames-1);
        if(current==runClip) frame=runFrame;
        int a=Mathf.FloorToInt(frame),b=Mathf.Min(a+1,current.Frames-1);
        int ra=Mathf.FloorToInt(runFrame),rb=Mathf.Min(ra+1,runClip.Frames-1);
        BlendWeight=blendDuration>0f?Mathf.SmoothStep(0f,1f,age/blendDuration):1f;
        bool newSample=now>lastPoseAt;
        for(int i=0;i<bones.Length;i++) {
            var bone=bones[i];
            if(newSample) previousPose[i]=new BonePose(bone.localPosition,bone.localRotation);
            var target=Sample(current,i,a,b,frame-a);
            if(legBones[i] && footwork*gaitWeight>.001f)
                target=BonePose.Mix(target,Sample(runClip,i,ra,rb,runFrame-ra),footwork*gaitWeight);
            if(BlendWeight<1f) {
                var from=BonePose.Mix(blendOrigin[i],blendLead[i],age/.022f);
                target=BonePose.Mix(from,target,BlendWeight);
            }
            bone.localPosition=target.Position;
            bone.localRotation=target.Rotation;
        }
        if(newSample) {priorDelta=lastPoseAt>=0f?now-lastPoseAt:0f;lastPoseAt=now;}
    }
}
