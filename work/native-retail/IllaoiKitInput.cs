using Gameplay;
using Gameplay.GameObjects;
using MathCore;

// Uses the same native command sender as physical input. Both clients act
// against a shared match tick; neither writes champion positions or resources.
internal static class IllaoiKitInput
{
    // Leave room between the first spirit and Vesper's later dash-lane waypoint
    // even when the two native clients apply different separation corrections.
    static readonly Vector2 FirstSpiritPoint=new Vector2(.92f,-.60f);
    static Vector2 observedIllaoi,observedVesper;
    static bool hasIllaoi,hasVesper;
    public static void ObservePosition(int actor,Vector2 point) {
        if(actor==200) {observedIllaoi=point;hasIllaoi=true;}
        if(actor==202) {observedVesper=point;hasVesper=true;}
    }
    static bool Hold(int t,int start) { return t>=start && t<start+17; }
    static void Aim(ref ClientInputData data,Vector2 origin,float x,float y) {
        var offset=new Vector2(x,y)-origin;
        data.AimLength=offset.Length();
        data.AimDirection=data.AimLength>.001f ? offset.Normalized : new Vector2(1f,0f);
    }
    static void Move(ref ClientInputData data,Vector2 position,float x,float y) {
        var delta=new Vector2(x,y)-position;
        if(delta.Length()<.075f) return;
        data.InputDirection=delta.Length()>1f ? delta.Normalized : delta;
        data.LocalSpaceInputDirection=data.InputDirection;
        data.InputFlags|=InputFlags.Move;
    }
    // Attack the spirit with the inner Wake while its owner stands near the
    // answering wall. Then spend two distinct Step presses in the empowered window.
    public static void ApplyVessel(int t,int owner,Vector2 position,ref ClientInputData data)
    {
        if(owner==202) {
            if(t<22) Move(ref data,position,1.45f,0f);
            if(t>=50 && t<90) Move(ref data,position,3.65f,0f);
            if(t>=145 && t<176) Move(ref data,position,4.90f,0f);
            return;
        }
        var target=hasVesper?observedVesper:new Vector2(2f,0f);
        Aim(ref data,position,target.X,target.Y);
        data.HoveredGameObject=new GameObjectId(202,1);
        if(Hold(t,26)) data.InputFlags=InputFlags.Ability2;
        if(Hold(t,80)) data.InputFlags=InputFlags.Ability7;
        if(Hold(t,125) || Hold(t,182)) {
            data.AimDirection=new Vector2(1f,0f);
            data.AimLength=4.5f;
            data.InputFlags=InputFlags.Ability3;
        }
    }

    // Compare two unassisted lunges before any terrain root exists. Then show
    // a wall cast, a separate spirit and an ultimate without a printed move name.
    public static void ApplyReadability(int t,int owner,Vector2 position,ref ClientInputData data)
    {
        if(owner==202) {
            if(t>=356 && t<406) Move(ref data,position,4.15f,-.75f);
            return;
        }
        var foe=hasVesper?observedVesper:new Vector2(2f,0f);
        Aim(ref data,position,foe.X,foe.Y);
        if((t>=48 && t<127) || (t>=184 && t<259))
            Move(ref data,position,0,0);
        if(Hold(t,15) || Hold(t,151)) {
            data.AimDirection=t<100?new Vector2(.88f,.475f):new Vector2(1,0);
            data.AimLength=4.3f;
            data.InputFlags=InputFlags.Ability3;
        }
        if(Hold(t,270)) {
            Aim(ref data,position,1.5f,0);
            data.InputFlags=InputFlags.Ability4;
        }
        if(Hold(t,330)) data.InputFlags=InputFlags.Ability2;
        if(Hold(t,406)) data.InputFlags=InputFlags.Ability7;
    }

    public static void Apply(int t,int owner,Vector2 position,ref ClientInputData data)
    {
        if(owner==202) {
            data.HoveredGameObject=new GameObjectId(200,1);
            var enemy=hasIllaoi ? observedIllaoi : new Vector2(t<200 ? 0f : 4.5f,0f);
            Aim(ref data,position,enemy.X,enemy.Y);
            if(t<24) Move(ref data,position,FirstSpiritPoint.X,FirstSpiritPoint.Y);
            if(t>=110 && t<148) Move(ref data,position,3.13f,0f);
            if(t>=530 && t<564) Move(ref data,position,3.13f,3.4f);
            if(t>=580 && t<608) Move(ref data,position,3f,0f);
            if(Hold(t,27)||Hold(t,267)||Hold(t,613)) data.InputFlags|=InputFlags.Ability1;
            return;
        }
        data.HoveredGameObject=new GameObjectId(202,1);
        var victim=hasVesper ? observedVesper : (t<165 ? FirstSpiritPoint : new Vector2(4f,0f));
        Aim(ref data,position,victim.X,victim.Y);
        if(Hold(t,148)) Aim(ref data,position,FirstSpiritPoint.X,FirstSpiritPoint.Y);
        if(Hold(t,566)) Aim(ref data,position,3.13f,0f);
        if(Hold(t,42)) data.InputFlags=InputFlags.Ability7;
        if(Hold(t,87)) data.InputFlags=InputFlags.Ability2;
        if(Hold(t,148) || (t>=310 && t<480 && (t-310)%27<15) || Hold(t,566))
            data.InputFlags=InputFlags.Ability1;
        if(Hold(t,175)) {
            Aim(ref data,position,1.50f,0f);
            data.InputFlags=InputFlags.Ability4;
        }
        if(Hold(t,220)) {
            Aim(ref data,position,6f,0f);
            data.InputFlags=InputFlags.Ability3;
        }
        if(Hold(t,263)) data.InputFlags=InputFlags.Ability5;
        if(Hold(t,510)) data.InputFlags=InputFlags.EXAbility1;
        if(Hold(t,610)) {
            data.AimDirection=new Vector2(1f,0f);
            data.AimLength=3f;
            data.InputFlags=InputFlags.EXAbility2;
        }
        if(Hold(t,660)) {
            var anchor=hasVesper ? observedVesper : new Vector2(3f,0f);
            Aim(ref data,position,anchor.X,anchor.Y+1.75f);
            data.InputFlags=InputFlags.Ability6;
        }
    }
}
