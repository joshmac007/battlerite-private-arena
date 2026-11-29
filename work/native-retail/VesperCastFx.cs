using System.Collections.Generic;
using UnityEngine;

// Procedural spell shapes for the private Training actor. Coordinates are relative
// to the caster at the moment the host confirms the cast, with +Z along its aim.
internal sealed partial class VesperCastFx : MonoBehaviour
{
    readonly List<Vector3> positions = new List<Vector3>(640);
    readonly List<Color32> colors = new List<Color32>(640);
    readonly List<int> indices = new List<int>(1000);
    static readonly Color gold = new Color(1f,.72f,.24f);
    static readonly Color mint = new Color(.23f,1f,.81f);
    static readonly Color ember = new Color(1f,.18f,.07f);
    Mesh mesh;
    Material material;
    VesperCue.Action kind;
    bool contacted;
    float born;
    float pathLength;
    Transform caster;

    internal static VesperCastFx Cast(Transform source,Vector3 point,float yaw,VesperCue.Action kind)
    {
        // Tentacle warning lanes retain their translucent pass. Their bodies
        // have a separate opaque depth-writing surface.
        bool tentacle=kind==VesperCue.Action.TentacleCall || kind==VesperCue.Action.TentacleCoil || kind==VesperCue.Action.TentacleSlam ||
            kind==VesperCue.Action.WallAnchor || kind==VesperCue.Action.LessonCall || kind==VesperCue.Action.LessonSlam;
        var shader = tentacle ? (Shader.Find("Sprites/Default") ?? Shader.Find("Particles/Alpha Blended")) : Shader.Find("Particles/Additive");
        if(shader==null) shader=Shader.Find("Sprites/Default") ?? Shader.Find("Particles/Additive");
        if (shader==null) return null;
        var obj = new GameObject("Vesper | "+kind);
        obj.layer = source.gameObject.layer;
        obj.transform.position = point;
        obj.transform.rotation = Quaternion.Euler(0,yaw,0);
        var fx = obj.AddComponent<VesperCastFx>();
        fx.kind=kind;
        fx.caster=source;
        fx.pathLength=Mathf.Min(8f,Vector3.Distance(source.position,point));
        fx.born=Time.unscaledTime;
        fx.material=new Material(shader);
        fx.mesh=new Mesh();
        fx.mesh.name="Vesper | spell geometry";
        fx.mesh.MarkDynamic();
        obj.AddComponent<MeshFilter>().sharedMesh=fx.mesh;
        obj.AddComponent<MeshRenderer>().sharedMaterial=fx.material;
        return fx;
    }
    internal void Hit() {contacted=true;}
    void Vertex(Vector3 p, Color c, float opacity)
    {
        positions.Add(p);
        c.a=Mathf.Clamp01(opacity);
        colors.Add(c);
    }
    void Triangle(int a,int b,int c)
    {
        indices.Add(a);indices.Add(b);indices.Add(c);
    }
    void Ring(Vector3 center, Vector3 x, Vector3 y, float radius, float width, Color color, float alpha)
    {
        const int sides=48;
        if(radius<=width || alpha<=0) return;
        int start=positions.Count;
        for(int i=0;i<sides;i++) {
            float angle=i*(Mathf.PI*2f/sides);
            var direction=x*Mathf.Cos(angle)+y*Mathf.Sin(angle);
            Vertex(center+direction*(radius-width),color,alpha*.35f);
            Vertex(center+direction*radius,color,alpha);
        }
        for(int i=0;i<sides;i++) {
            int a=start+i*2,b=start+((i+1)%sides)*2;
            Triangle(a,a+1,b);Triangle(b,a+1,b+1);
        }
    }
    void Spark(Vector3 center,float radius,float length,Color color,float alpha)
    {
        int n=positions.Count;
        Vertex(center+Vector3.forward*length,color,alpha);
        Vertex(center-Vector3.forward*length*2f,color,.05f);
        Vertex(center+Vector3.up*radius,color,alpha);
        Vertex(center+Vector3.right*radius,color,alpha);
        Vertex(center-Vector3.up*radius,color,alpha);
        Vertex(center-Vector3.right*radius,color,alpha);
        for(int i=0;i<4;i++) {
            int a=n+2+i,b=n+2+((i+1)%4);
            Triangle(n,a,b);Triangle(n+1,b,a);
        }
    }
    void Chime(float t)
    {
        var center=new Vector3(0,.94f,.35f);
        if(t<.4f) {
            float wind=t/.4f;
            Ring(center,Vector3.right,Vector3.up,.47f-.28f*wind,.048f,mint,.15f+.75f*wind);
            return;
        }
        float flight=t-.4f;
        Ring(center,Vector3.right,Vector3.up,.22f+flight*2.2f,.055f,gold,1-flight/.29f);
        if(contacted || flight>8f/24f) return;
        var lead=center+Vector3.forward*(flight*24f);
        Spark(lead,.12f,.28f,gold,1);
        Spark(lead+Vector3.right*.14f+Vector3.forward*.15f,.046f,.21f,mint,.94f);
        Spark(lead-Vector3.right*.14f+Vector3.forward*.15f,.046f,.21f,mint,.94f);
        Ring(lead-Vector3.forward*.21f,Vector3.right,Vector3.up,.21f,.044f,mint,1);
        Ring(lead-Vector3.forward*.52f,Vector3.right,Vector3.up,.15f,.034f,gold,.66f);
    }
    void Knell(float t)
    {
        var floor=Vector3.up*.12f;
        for(int i=0;i<3;i++) {
            float age=t-i*(4f/30f);
            if(age<0 || age>.68f) continue;
            float phase=age/.68f;
            float radius=.3f+3.2f*phase;
            Ring(floor,Vector3.right,Vector3.forward,radius,i==2?.12f:.064f,
                i==2?ember:gold,1-phase);
            if(i==2) {
                Ring(floor+Vector3.up*.025f,Vector3.right,Vector3.forward,radius*.89f,.035f,mint,.8f*(1-phase));
                for(int j=0;j<8;j++) {
                    var ray=Quaternion.Euler(0,j*45,0)*Vector3.forward;
                    Spark(floor+ray*radius+Vector3.up*(.32f*Mathf.Sin(phase*Mathf.PI)),.055f,.10f,gold,1-phase);
                }
            }
        }
    }
    void Fork(float t)
    {
        const float placement=8f/30f,armed=17f/30f;
        if(t<placement) return;
        float reveal=Mathf.Clamp01((t-placement)/(armed-placement));
        var stem=Vector3.up*.09f;
        Color color=t<armed?gold:mint;
        Ring(stem,Vector3.right,Vector3.forward,.45f,.035f,color,.7f);
        // Two upright prongs and a fixed arrow identify the outgoing arm from above.
        Vector3 bar=stem+Vector3.up*(.32f*reveal);
        Rod(stem,bar,.048f,gold);
        Rod(bar-Vector3.right*.13f,bar+Vector3.right*.13f,.033f,gold);
        for(int sign=-1;sign<=1;sign+=2) {
            Vector3 bend=bar+Vector3.right*(sign*.13f);
            Rod(bend,bend+Vector3.up*(.46f*reveal),.032f,color);
        }
        var end=stem+Vector3.forward*.91f;
        Rod(stem+Vector3.forward*.20f,end,.031f,color);
        for(int sign=-1;sign<=1;sign+=2) Rod(end,end-Vector3.forward*.21f+Vector3.right*(sign*.14f),.032f,color);
    }
    void EchoMarker(float t)
    {
        var center=Vector3.up*.1f;
        float pulse=.04f*Mathf.Sin(t*6f);
        Ring(center,Vector3.right,Vector3.forward,.44f+pulse,.034f,mint,.75f);
        // The raised arch and open rim distinguish its silhouette from a tuning fork.
        const int steps=16;
        Vector3 last=Vector3.zero;
        for(int i=0;i<=steps;i++) {
            float phi=i*Mathf.PI/steps;
            var next=center+Vector3.right*(.36f*Mathf.Cos(phi))+Vector3.up*(.20f+.59f*Mathf.Sin(phi));
            if(i>0) Rod(last,next,.024f,gold);
            last=next;
        }
        Rod(center+Vector3.right*.37f+Vector3.up*.2f,center-Vector3.right*.37f+Vector3.up*.2f,.021f,gold);
        Spark(center+Vector3.up*.19f,.07f,.07f,mint,.87f);
        if(t<.30f) {
            float dist=t*14f;
            for(int sign=-1;sign<=1;sign+=2) {
                var start=center+Vector3.right*(.22f*sign);
                Rod(start+Vector3.forward*Mathf.Max(0f,dist-1.4f),start+Vector3.forward*dist,.041f,mint);
            }
        }
    }
    void RingWindup(float t)
    {
        var floor=Vector3.up*.10f;
        float distance=pathLength;
        if(caster!=null) {
            var delta=caster.position-transform.position;delta.y=0;
            if(delta.sqrMagnitude>.0001f) transform.rotation=Quaternion.LookRotation(delta);
            distance=Mathf.Min(8f,delta.magnitude);
        }
        Rod(floor,floor+Vector3.forward*distance,.017f,mint);
        Ring(floor,Vector3.right,Vector3.forward,.32f+.38f*(1f-t/.4f),.06f,gold,1f);
    }
    void Release(float t)
    {
        if(contacted || t*24f>pathLength) return;
        var lead=Vector3.up*.73f+Vector3.forward*(24f*t);
        Spark(lead,.14f,.24f,mint,1);
        Ring(lead,Vector3.right,Vector3.up,.23f,.044f,gold,1f);
    }
    void ReturnTrail(float t)
    {
        var floor=Vector3.up*.14f;
        float fade=Mathf.Clamp01(1f-t/.50f);
        Ring(floor,Vector3.right,Vector3.forward,.23f+1.15f*t,.065f,mint,fade);
        for(int s=-1;s<=1;s+=2) {
            var start=floor+Vector3.right*(s*.23f);
            Rod(start,start-Vector3.forward*(pathLength*fade),.026f,gold);
        }
    }
    void Rod(Vector3 a,Vector3 b,float width,Color color)
    {
        var axis=b-a;
        if(axis.sqrMagnitude<.00001f) return;
        axis.Normalize();
        var side=Vector3.Cross(axis,Mathf.Abs(axis.y)>.85f?Vector3.forward:Vector3.up).normalized*width;
        var across=Vector3.Cross(axis,side);
        int first=positions.Count;
        for(int i=0;i<4;i++) {
            var off=i%2==0?side:across;
            if(i>=2) off=-off;
            Vertex(a+off,color,.88f);Vertex(b+off,color,1f);
        }
        for(int i=0;i<4;i++) {
            int l=first+i*2,r=first+((i+1)%4)*2;
            Triangle(l,l+1,r);Triangle(r,l+1,r+1);
        }
    }
    void LateUpdate()
    {
        float t=Time.unscaledTime-born;
        hasTentacleBody=false;
        positions.Clear();colors.Clear();indices.Clear();
        switch(kind) {
            case VesperCue.Action.Knell: if(t<=1.1f) {Knell(t);break;} goto default;
            case VesperCue.Action.Undertone: if(t<=113f/30f) {Fork(t);break;} goto default;
            case VesperCue.Action.ForkSpent: if(t<=.36f) {Chime(t+.4f);break;} goto default;
            case VesperCue.Action.Chime: if(t<=.76f) {Chime(t);break;} goto default;
            case VesperCue.Action.EchoStep: if(t<=4f) {EchoMarker(t);break;} goto default;
            case VesperCue.Action.RingEcho: if(t<=.4f) {RingWindup(t);break;} goto default;
            case VesperCue.Action.Backbeat: if(t<=.50f) {ReturnTrail(t);break;} goto default;
            case VesperCue.Action.EchoRelease: if(t<=.35f) {Release(t);break;} goto default;
            default: if(!DrawArena(t)) {Destroy(gameObject);return;}break;
        }
        UpdateTentacleSurface();
        mesh.Clear();
        if(indices.Count==0) return;
        mesh.SetVertices(positions);
        mesh.SetColors(colors);
        mesh.SetTriangles(indices,0);
        mesh.RecalculateBounds();
    }
    void OnDestroy()
    {
        ReleaseTentacleSurface();
        if(spiritMesh!=null) Destroy(spiritMesh);
        if(spiritMaterial!=null) Destroy(spiritMaterial);
        if(spiritRamp!=null) Destroy(spiritRamp);
        if(mesh!=null) Destroy(mesh);
        if(material!=null) Destroy(material);
    }
}
