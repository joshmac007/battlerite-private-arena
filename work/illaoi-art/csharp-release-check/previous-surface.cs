using System.Collections.Generic;
using UnityEngine;

// Solid skin and cups have their own opaque depth pass. Warning lanes, clocks
// and the gold/violet status markings remain on the translucent effect renderer.
internal sealed class IllaoiTentacleSkin
{
    const int Sections=25,Sides=16,CupSides=12;
    internal readonly List<Vector3> Points=new List<Vector3>(850);
    internal readonly List<Vector3> Normals=new List<Vector3>(850);
    internal readonly List<Vector2> UV=new List<Vector2>(850);
    internal readonly List<int> Faces=new List<int>(4200);
    readonly Vector3[] centers=new Vector3[Sections+1];
    static readonly Vector3 light=new Vector3(-.49f,.79f,-.36f).normalized;
    internal const int Width=48,Rows=5;
    static readonly Color[] dark={new Color(.018f,.067f,.080f),new Color(.037f,.16f,.15f),
        new Color(.018f,.075f,.09f),new Color(.20f,.095f,.17f),new Color(.205f,.145f,.059f)};
    static readonly Color[] bright={new Color(.145f,.445f,.335f),new Color(.32f,.51f,.37f),
        new Color(.09f,.255f,.228f),new Color(.55f,.355f,.46f),new Color(.63f,.465f,.18f)};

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
            float twist=.52f*Mathf.Cos(u*4.2f);
            var normal=side*Mathf.Cos(twist)+across*Mathf.Sin(twist);
            AddCup(centers[j]+normal*r*.995f,normal,axis,r,trim);
        }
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
                var spoke=along*Mathf.Cos(a)+side*Mathf.Sin(a);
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

