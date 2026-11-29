using UnityEngine;

public sealed partial class VesperPresentation
{
    static readonly int[] replicatedHp={-1,-1};
    int displayedHp=-1;
    bool reportRecoil;

    void ShowDamageReaction(int tick) {
        if(championTypes[0]!=IllaoiType) return;
        int hp=System.Threading.Interlocked.CompareExchange(ref replicatedHp[slot],0,0);
        if(hp<0) {displayedHp=-1;return;}
        int loss=displayedHp>=0 ? displayedHp-hp : 0;
        displayedHp=hp;
        if(loss>0) {
            var opponent=views[1-slot];
            var away=opponent!=null && opponent.rig!=null ? Avatar.position-opponent.Avatar.position : -Avatar.forward;
            away.y=0;
            rig.StartHitReaction(loss,away.sqrMagnitude>.01f?away.normalized:-Avatar.forward,tick);
            reportRecoil=Capture;
            if(Capture) Note("hurt actor="+actor.Index+" tick="+tick+" lost="+loss+" hp="+hp+" clip="+rig.Playing);
        }
        rig.PoseHitReaction();
        if(reportRecoil && rig.RecoilDegrees>3f) {
            Note("recoil actor="+actor.Index+" tick="+tick+" degrees="+rig.RecoilDegrees.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" clip="+rig.Playing);
            reportRecoil=false;
        }
    }
}

internal sealed partial class VesperRig
{
    Transform reactionPivot,chest;
    Vector3 lean,angularVelocity;
    float reactionClock;
    int lastDamageTick=-1000,lastDamage,stepDamageTick=-1000,stepDamage;
    Vector3 confirmedStepAxis;
    float stepContactAt;
    bool heavyStep;
    internal float RecoilDegrees {get;private set;}

    internal void PrepareHitReaction() {
        if(reactionPivot!=null) return;
        foreach(var bone in bones) if(bone.name=="Chest") {chest=bone;break;}
        if(chest==null) return;
        reactionPivot=new GameObject("Hit reaction").transform;
        reactionPivot.SetParent(chest.parent,false);
        chest.SetParent(reactionPivot,false);
    }
    internal void ResetHitReaction() {
        lean=angularVelocity=Vector3.zero;
        RecoilDegrees=0;heavyStep=false;lastDamage=0;stepDamage=0;
        if(reactionPivot!=null) {
            reactionPivot.localPosition=Vector3.zero;
            reactionPivot.localRotation=Quaternion.identity;
        }
    }
    // Health replication owns the single recoil impulse. Its confirmed source
    // can arrive immediately before or after the HP snapshot on either seat.
    internal void MarkStepImpact(int tick,int damage,Vector3 direction,float delay) {
        if(tick==stepDamageTick) return;
        stepDamageTick=tick;stepDamage=damage;
        stepContactAt=Time.unscaledTime+delay;
        confirmedStepAxis=Vector3.Cross(Vector3.up,direction).normalized;
        MatchStepImpact();
    }
    void MatchStepImpact() {
        if(stepDamage>0 && stepDamage==lastDamage && Mathf.Abs(stepDamageTick-lastDamageTick)<=5) {
            heavyStep=true;stepDamage=0;reactionClock=Mathf.Max(reactionClock,stepContactAt);
        }
    }
    internal void StartHitReaction(int damage,Vector3 away,int tick) {
        if(reactionPivot==null) return;
        if(angularVelocity.sqrMagnitude<.01f && lean.sqrMagnitude<.01f) reactionClock=Time.unscaledTime;
        lastDamage=damage;lastDamageTick=tick;heavyStep=false;MatchStepImpact();
        var axis=Vector3.Cross(Vector3.up,away);
        angularVelocity=Vector3.ClampMagnitude(angularVelocity+axis*Mathf.Min(650f,220f+damage*16f),760f);
    }
    internal void PoseHitReaction() {
        if(reactionPivot==null || (angularVelocity==Vector3.zero && lean==Vector3.zero)) return;
        float now=Time.unscaledTime,dt=now-reactionClock;
        if(dt<=0f) return;
        reactionClock=now;
        const float damping=22f;
        float decay=Mathf.Exp(-damping*dt);
        var change=(angularVelocity+damping*lean)*dt;
        lean=(lean+change)*decay;
        angularVelocity=(angularVelocity-damping*change)*decay;
        float angle=lean.magnitude;
        if(angle<.02f && angularVelocity.sqrMagnitude<1f) {ResetHitReaction();return;}
        if(angle<.001f) return;
        RecoilDegrees=Mathf.Min(angle*(heavyStep?2.18f:1f),14f);
        var axis=heavyStep?confirmedStepAxis:lean/angle;
        var turn=Quaternion.AngleAxis(RecoilDegrees,reactionPivot.parent.InverseTransformDirection(axis));
        reactionPivot.localRotation=turn;
        var center=chest.localPosition;
        reactionPivot.localPosition=center-turn*center;
    }
}
