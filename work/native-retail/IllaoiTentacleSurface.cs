using System.Collections.Generic;
using UnityEngine;

// Solid skin and cups have their own opaque depth pass. Warning lanes, clocks
// and the gold/violet status markings remain on the translucent effect renderer.
internal sealed class IllaoiTentacleSkin
{
    const int Sections=25,Sides=16,CupSides=12;
    internal readonly List<Vector3> Points=new List<Vector3>(880);
    internal readonly List<Vector3> Normals=new List<Vector3>(880);
    internal readonly List<Vector2> UV=new List<Vector2>(880);
    internal readonly List<int> Faces=new List<int>(4500);
    readonly Vector3[] centers=new Vector3[Sections+1];
    static readonly Vector3 light=new Vector3(-.49f,.79f,-.36f).normalized;
    internal const int Width=48,Rows=7;
    static readonly Color[] dark={new Color(.018f,.067f,.080f),new Color(.037f,.16f,.15f),
        new Color(.018f,.075f,.09f),new Color(.20f,.095f,.17f),new Color(.205f,.145f,.059f),
        new Color(.024f,.090f,.095f),new Color(.12f,.20f,.14f)};
    static readonly Color[] bright={new Color(.145f,.445f,.335f),new Color(.32f,.51f,.37f),
        new Color(.09f,.255f,.228f),new Color(.55f,.355f,.46f),new Color(.63f,.465f,.18f),
        new Color(.155f,.34f,.275f),new Color(.45f,.49f,.31f)};

    internal static Color Swatch(int row,float exposure) {
        if(row==0) {
            // Verdigris stays deep on the flanks in the arena's bright fill.
            // Only the narrow edge facing the key light carries a polished crest.
            Color flank=new Color(.055f,.235f,.195f);
            return exposure<.78f?Color.Lerp(dark[0],flank,Mathf.SmoothStep(0f,1f,exposure/.78f)):
                Color.Lerp(flank,bright[0],Mathf.SmoothStep(0f,1f,(exposure-.78f)/.22f));
        }
        return Color.Lerp(dark[row],bright[row],Mathf.SmoothStep(0,1,exposure));
    }
    void Add(Vector3 p,Vector3 normal,int row,float relief) {
        Points.Add(p);Normals.Add(normal);
        float key=Mathf.Clamp01(.50f+.49f*Vector3.Dot(normal,light)+relief);
        UV.Add(new Vector2((.5f+key*(Width-1))/Width,(row+.5f)/Rows));
    }
    void Triangle(int a,int b,int c) {Faces.Add(a);Faces.Add(b);Faces.Add(c);}

    internal void Build(float length,float rise,float lash,float time,int trim) {
        Points.Clear();Normals.Clear();Faces.Clear();UV.Clear();
        for(int j=0;j<=Sections;j++) {
            float u=j/(float)Sections,theta=u*5.1f,delay=.32f*u;
            // The stroke unfolds from the wall. At rest the tip curls sideways
            // along the stone. On command the shoulder lifts before the tip.
            float arm=Mathf.SmoothStep(0f,1f,(rise-.26f)/.89f);
            float tension=rise*(1f-.36f*u*(1f-arm));
            float drift=Mathf.Sin(theta*1.4f+time*1.5f)*u;
            var curl=new Vector3((.27f+.19f*arm)*drift+.24f*(1f-arm)*Mathf.Sin(u*4.3f),
                .10f+tension*(1.55f*u+1.32f*Mathf.Sin(u*2.55f)),
                .10f+(.44f+.56f*Mathf.Min(1.25f,tension))*(.98f*(1f-Mathf.Cos(theta))+.32f*u));
            var stretch=new Vector3(.07f*Mathf.Sin(u*8)*u,.16f+.47f*(1-u)+.20f*Mathf.Sin(u*Mathf.PI),
                Mathf.Max(.23f,length)*u);
            centers[j]=Vector3.Lerp(curl,stretch,Mathf.Clamp01((lash-delay)/(1f-delay)));
        }
        for(int j=0;j<=Sections;j++) {
            float u=j/(float)Sections;
            float radius=Mathf.Lerp(.44f,.035f,u)*(.72f+.28f*rise);
            var axis=(centers[Mathf.Min(j+1,Sections)]-centers[Mathf.Max(j-1,0)]).normalized;
            var side=Vector3.Cross(axis,Vector3.right).normalized;
            var across=Vector3.Cross(axis,side);
            for(int k=0;k<Sides;k++) {
                float angle=k*(2f*Mathf.PI/Sides);
                var normal=side*Mathf.Cos(angle)+across*Mathf.Sin(angle);
                // Four helical flutes break up the highlights as the arm bends.
                float flute=Mathf.Cos(angle*4f-u*8f);
                float band=Mathf.Max(0f,Mathf.Cos(u*29f+angle*.73f));
                band=band*band*band;
                float mottle=Mathf.Sin(u*38f+angle*3f)*Mathf.Cos(angle*2f-u*17f);
                float root=1f-u;
                float relief=.055f*flute+.048f*mottle-.13f*band*root-.095f*root*root;
                Add(centers[j]+normal*(radius*(1f+.04f*flute+.065f*band*root)),normal,0,relief);
                int a=j*Sides+k,b=j*Sides+(k+1)%Sides;
                if(j<Sections) {Triangle(a,b,a+Sides);Triangle(a+Sides,b,b+Sides);}
            }
        }
        // Close both ends. The root is visible from above on steep lashes.
        for(int k=1;k<Sides-1;k++) {
            Triangle(0,k+1,k);
            Triangle(Sections*Sides,Sections*Sides+k,Sections*Sides+k+1);
        }
        for(int j=1;j<23;j+=3) {
            float u=j/(float)Sections,r=Mathf.Lerp(.44f,.035f,u)*(.72f+.28f*rise);
            var axis=(centers[j+1]-centers[j-1]).normalized;
            // A continuous spiral follows the shoulder onto its dorsal face.
            var side=Vector3.Cross(axis,Vector3.right).normalized;
            var across=Vector3.Cross(axis,side);
            int cup=(j-1)/3;
            float twist=.42f*Mathf.Cos(u*4.2f)+(cup%2==0?.37f:-.28f);
            var normal=side*Mathf.Cos(twist)+across*Mathf.Sin(twist);
            float size=cup%3==0?1.14f:cup%3==1?.88f:1f;
            AddCup(centers[j]+normal*r*.995f,normal,axis,r*size,trim);
        }
        // Overlapping shell ridges give the thick half of the arm a broken
        // silhouette. The flexible distal tip and its travel stay unobstructed.
        for(int j=3;j<=18;j+=3) {
            float u=j/(float)Sections;
            float r=Mathf.Lerp(.44f,.035f,u)*(.72f+.28f*rise);
            var axis=(centers[j+1]-centers[j-1]).normalized;
            var side=Vector3.Cross(axis,Vector3.right).normalized;
            var across=Vector3.Cross(axis,side);
            float hand=j%2==0?1f:-1f;
            var face=(side*(.21f+.11f*Mathf.Sin(14f*u))+across*hand).normalized;
            AddShellRidge(centers[j],axis,face,r,hand);
        }
        AddMantleSeam(rise,-1f,16);
        AddMantleSeam(rise,1f,20);
    }
    void AddMantleSeam(float rise,float hand,int end) {
        // Folds grow around the sockets. They taper into the skin before the
        // tip and stretch with the arm instead of sliding like a texture.
        int first=Points.Count;
        for(int j=1;j<=end;j++) {
            float u=j/(float)Sections;
            var axis=(centers[j+1]-centers[j-1]).normalized;
            var side=Vector3.Cross(axis,Vector3.right).normalized;
            var across=Vector3.Cross(axis,side);
            float fan=Mathf.Sin((j-.5f)/(end+.15f)*Mathf.PI);
            float angle=hand*(.83f+.31f*Mathf.Sin(u*7f+hand*.48f));
            float r=Mathf.Lerp(.44f,.035f,u)*(.72f+.28f*rise);
            for(int k=-1;k<=1;k++) {
                float turn=angle+k*(.035f+.13f*fan);
                var n=side*Mathf.Cos(turn)+across*Mathf.Sin(turn);
                float profile=k==0?1.061f+.070f*fan:1.035f;
                Add(centers[j]+n*(r*profile),n,k==0 && j<8?6:5,k==0?.035f:-.14f);
            }
            if(j==end) continue;
            int a=first+(j-1)*3;
            for(int k=0;k<2;k++) {Triangle(a+k,a+k+1,a+k+3);Triangle(a+k+3,a+k+1,a+k+4);}
        }
    }
    void AddShellRidge(Vector3 center,Vector3 axis,Vector3 face,float r,float hand) {
        var tangent=Vector3.Cross(axis,face).normalized;
        // A buried lip, a shadowed flank and a short warm nacre edge make the
        // profile readable even when the arm lies almost flat along the lane.
        var back=center+face*(r*.88f)-axis*(r*.71f);
        var middle=center+face*(r*1.13f)-axis*(r*.16f);
        var crest=center+face*(r*1.37f)+axis*(r*.13f)+tangent*(r*.095f*hand);
        var tip=center+face*(r*1.17f)+axis*(r*.77f)+tangent*(r*.17f*hand);
        int first=Points.Count;
        Add(back-tangent*r*.30f,(face-tangent*.65f).normalized,5,-.20f);
        Add(back+tangent*r*.30f,(face+tangent*.65f).normalized,5,-.20f);
        Add(middle-tangent*r*.40f,(face-tangent*.82f).normalized,5,-.10f);
        Add(middle+tangent*r*.40f,(face+tangent*.82f).normalized,5,.0f);
        Add(crest-tangent*r*.045f,(face-tangent*.40f).normalized,6,-.02f);
        Add(crest+tangent*r*.045f,(face+tangent*.40f).normalized,6,.09f);
        Add(tip,(face+axis*.55f).normalized,5,.10f);
        Add(center+face*(r*.86f)+axis*(r*.32f),face,5,-.20f);
        // Face winding follows tangent × axis = face.
        Triangle(first,first+1,first+4);Triangle(first+1,first+5,first+4);
        Triangle(first,first+4,first+2);Triangle(first+1,first+3,first+5);
        Triangle(first+2,first+4,first+6);Triangle(first+4,first+5,first+6);
        Triangle(first+5,first+3,first+6);
        Triangle(first+2,first+6,first+7);Triangle(first+6,first+3,first+7);
    }
    internal void BuildGuard(bool omni,float time) {
        Points.Clear();Normals.Clear();UV.Clear();Faces.Clear();
        int plates=omni?7:3;
        float span=(omni?360f:180f)/plates;
        float opening=Mathf.SmoothStep(0f,1f,time/.105f);
        for(int j=0;j<plates;j++) {
            float angle=omni?j*span:-90f+(j+.5f)*span;
            var radial=new Vector3(Mathf.Sin(angle*Mathf.Deg2Rad),0f,Mathf.Cos(angle*Mathf.Deg2Rad));
            var right=Vector3.Cross(Vector3.up,radial);
            float height=omni || j==1?.93f:.81f;
            float width=omni?.245f:.30f;
            // A shell points down into its planted foot; its raised center
            // ridge catches light. Gaps between shells reveal the guard pose.
            var foot=radial*.63f+Vector3.up*.16f;
            var middle=radial*(.68f+.07f*opening)+Vector3.up*(.24f+.20f*opening);
            var lip=radial*.63f+Vector3.up*(.32f+.36f*opening);
            var peak=radial*.56f+right*.035f+Vector3.up*Mathf.Lerp(.37f,height,opening);
            var ridge=middle+radial*.083f+Vector3.up*.065f;
            Vector3 l=middle-right*width,r=middle+right*width;
            Vector3 lTop=lip-right*(width*.90f),rTop=lip+right*(width*.77f);
            int shell=omni?3:4;
            Facet(foot,r,ridge,shell,-.10f);Facet(foot,ridge,l,shell,-.20f);
            Facet(l,ridge,lTop,shell,-.10f);
            Facet(ridge,peak,lTop,shell,.02f);
            Facet(ridge,r,rTop,shell,-.01f);
            Facet(ridge,rTop,peak,shell,.09f);
            // An inner lining gives the reverse view an equally readable dark edge.
            var back=middle-radial*.084f;
            Facet(foot,l,back,5,-.15f);Facet(foot,back,r,5,-.15f);
            Facet(l,lTop,back,5,-.08f);Facet(lTop,peak,back,shell,-.23f);
            Facet(r,back,rTop,5,-.05f);Facet(rTop,back,peak,shell,-.10f);
            var raised=ridge+radial*.009f;
            Facet(raised-right*.024f,raised+right*.024f,peak+radial*.008f,omni?3:6,.17f);
        }
        int links=omni?28:15;
        for(int i=0;i<links;i++) {
            float a=(omni?i*360f/links:-90f+i*180f/links)*Mathf.Deg2Rad;
            float b=(omni?(i+1)*360f/links:-90f+(i+1)*180f/links)*Mathf.Deg2Rad;
            var left=new Vector3(Mathf.Sin(a),0,Mathf.Cos(a))*.64f+Vector3.up*.27f;
            var right=new Vector3(Mathf.Sin(b),0,Mathf.Cos(b))*.64f+Vector3.up*.27f;
            var lip=Vector3.up*.043f;
            Facet(left,right,left+lip,omni?3:4,-.08f);
            Facet(left+lip,right,right+lip,omni?3:4,-.08f);
        }
    }
    void Facet(Vector3 a,Vector3 b,Vector3 c,int row,float relief) {
        var normal=Vector3.Cross(b-a,c-a).normalized;
        int first=Points.Count;
        Add(a,normal,row,relief);Add(b,normal,row,relief);Add(c,normal,row,relief);
        Triangle(first,first+1,first+2);
    }
    void AddCup(Vector3 center,Vector3 normal,Vector3 along,float r,int trim) {
        // The ridge shelters a dark closed bowl. This detail keeps its depth
        // as the camera moves and cannot wash out the surrounding skin.
        var side=Vector3.Cross(normal,along);
        int start=Points.Count;
        for(int ring=0;ring<3;ring++) {
            float width=ring==0?.53f:ring==1?.43f:.29f;
            float height=ring==0?-.025f:ring==1?.13f:.075f;
            for(int k=0;k<CupSides;k++) {
                float a=k*2f*Mathf.PI/CupSides;
                var spoke=along*(1.10f*Mathf.Cos(a))+side*(.91f*Mathf.Sin(a));
                var n=(normal+spoke*(ring==0?.62f:ring==1?.08f:-.55f)).normalized;
                // Variant tint is confined to the cup rims.
                Add(center+r*(spoke*width+normal*height),n,ring==2?2:trim,ring==1?.12f:0);
            }
        }
        int well=Points.Count;
        Add(center+normal*(r*.035f),normal,2,-.27f);
        for(int k=0;k<CupSides;k++) {
            int a=start+k,b=start+(k+1)%CupSides;
            for(int ring=0;ring<2;ring++) {
                Triangle(a,b,b+CupSides);Triangle(a,b+CupSides,a+CupSides);
                a+=CupSides;b+=CupSides;
            }
            Triangle(a,b,well);
        }
    }
}

internal sealed partial class VesperCastFx
{
    IllaoiTentacleSkin tentacleSkin;
    Mesh tentacleMesh;
    Material tentacleMaterial;
    Texture2D tentacleRamp;
    MeshRenderer tentacleRenderer;
    bool hasTentacleBody,missingTentacleShader;

    void Tentacle(float rise,float lash,float time) {
        if(tentacleSkin==null) tentacleSkin=new IllaoiTentacleSkin();
        int trim=Variant==IllaoiTellState.Vessel?3:
            Variant==IllaoiTellState.Empowered && (kind!=VesperCue.Action.WallAnchor || RootEmpowered)?4:1;
        tentacleSkin.Build(LaneLength,rise,lash,time,trim);
        hasTentacleBody=true;
    }
    void GuardShells(bool omni,float time) {
        if(tentacleSkin==null) tentacleSkin=new IllaoiTentacleSkin();
        tentacleSkin.BuildGuard(omni,time);hasTentacleBody=true;
    }
    void UpdateTentacleSurface() {
        if(!hasTentacleBody) {
            if(tentacleRenderer!=null) tentacleRenderer.enabled=false;
            return;
        }
        if(tentacleMesh==null) {
            if(missingTentacleShader) return;
            var shader=Shader.Find("Unlit/Texture");
            if(shader==null || !shader.isSupported) shader=Shader.Find("Standard");
            if(shader==null || !shader.isSupported) shader=Shader.Find("Legacy Shaders/Diffuse");
            if(shader==null || !shader.isSupported) {missingTentacleShader=true;return;}
            tentacleMaterial=new Material(shader);
            tentacleMaterial.name="Illaoi | opaque verdigris";
            tentacleMaterial.renderQueue=2000;
            if(tentacleMaterial.HasProperty("_Color")) tentacleMaterial.color=Color.white;
            if(tentacleMaterial.HasProperty("_Glossiness")) tentacleMaterial.SetFloat("_Glossiness",0f);
            if(tentacleMaterial.HasProperty("_Metallic")) tentacleMaterial.SetFloat("_Metallic",0f);
            if(tentacleMaterial.HasProperty("_SpecularHighlights")) tentacleMaterial.SetFloat("_SpecularHighlights",0f);
            tentacleMaterial.DisableKeyword("_EMISSION");
            tentacleMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            tentacleMaterial.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            int w=IllaoiTentacleSkin.Width,h=IllaoiTentacleSkin.Rows;
            tentacleRamp=new Texture2D(w,h,TextureFormat.RGB24,false);
            tentacleRamp.name="Illaoi | carved tentacle ramp";
            tentacleRamp.wrapMode=TextureWrapMode.Clamp;
            tentacleRamp.filterMode=FilterMode.Bilinear;
            var pixels=new Color[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) pixels[y*w+x]=IllaoiTentacleSkin.Swatch(y,x/(w-1f));
            tentacleRamp.SetPixels(pixels);tentacleRamp.Apply(false,true);
            tentacleMaterial.mainTexture=tentacleRamp;
            bool guard=kind==VesperCue.Action.StoneBrace || kind==VesperCue.Action.DeepBrace;
            var body=new GameObject(guard?"Illaoi | tide-shell guard":"Illaoi | tentacle body");
            body.layer=gameObject.layer;body.transform.SetParent(transform,false);
            tentacleMesh=new Mesh();tentacleMesh.name=guard?"Illaoi | brace shell plates":"Illaoi | ridged skin and sucker cups";tentacleMesh.MarkDynamic();
            body.AddComponent<MeshFilter>().sharedMesh=tentacleMesh;
            tentacleRenderer=body.AddComponent<MeshRenderer>();tentacleRenderer.sharedMaterial=tentacleMaterial;
        }
        tentacleRenderer.enabled=true;
        tentacleMesh.Clear();
        tentacleMesh.SetVertices(tentacleSkin.Points);tentacleMesh.SetNormals(tentacleSkin.Normals);
        tentacleMesh.SetUVs(0,tentacleSkin.UV);tentacleMesh.SetTriangles(tentacleSkin.Faces,0);
        tentacleMesh.RecalculateBounds();
    }
    void ReleaseTentacleSurface() {
        if(tentacleMesh!=null) Destroy(tentacleMesh);
        if(tentacleMaterial!=null) Destroy(tentacleMaterial);
        if(tentacleRamp!=null) Destroy(tentacleRamp);
    }
}
