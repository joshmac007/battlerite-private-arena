using System;
using UnityEngine;

// Original lathed bell, segmented mantle and animated orbiting mallets.
public sealed class VesperModel : MonoBehaviour
{
    private Transform body, orbit, arms;
    private Material jade, dark, bronze, gold, light;
    public static readonly Color Mint=new Color(0.34f,1f,0.81f);
    public static readonly Color Amber=new Color(1f,0.69f,0.23f);

    private Material Finish(Color color,bool luminous=false)
    {
        var material=new Material(Shader.Find(luminous ? "Sprites/Default" : "Legacy Shaders/Diffuse"));
        material.color=color;
        return material;
    }

    private static Transform Group(string name,Transform parent,Vector3 pos)
    {
        var t=new GameObject(name).transform;
        t.SetParent(parent,false); t.localPosition=pos;
        return t;
    }

    private Transform Part(string name,PrimitiveType type,Transform parent,Vector3 p,Vector3 size,Material mat)
    {
        var obj=GameObject.CreatePrimitive(type); obj.name=name;
        Destroy(obj.GetComponent<Collider>());
        obj.transform.SetParent(parent,false); obj.transform.localPosition=p; obj.transform.localScale=size;
        obj.GetComponent<Renderer>().sharedMaterial=mat;
        return obj.transform;
    }

    private void Shell(string name,Transform parent,float[] heights,float[] radii,Material mat,float pleat=0f)
    {
        const int n=24;
        var verts=new Vector3[n*heights.Length];
        var tris=new int[(heights.Length-1)*n*6];
        int index=0;
        for(int j=0;j<heights.Length;j++) for(int i=0;i<n;i++)
        {
            float angle=i*2*Mathf.PI/n;
            float radius=radii[j]*(1f+(i%2==0 ? pleat : 0));
            verts[j*n+i]=new Vector3(Mathf.Sin(angle)*radius,heights[j],Mathf.Cos(angle)*radius);
            if(j==heights.Length-1) continue;
            int a=j*n+i,b=j*n+(i+1)%n;
            tris[index++]=a; tris[index++]=b; tris[index++]=a+n;
            tris[index++]=b; tris[index++]=b+n; tris[index++]=a+n;
        }
        var mesh=new Mesh(); mesh.vertices=verts; mesh.triangles=tris; mesh.RecalculateNormals(); mesh.RecalculateBounds();
        var t=Group(name,parent,Vector3.zero);
        t.gameObject.AddComponent<MeshFilter>().mesh=mesh;
        t.gameObject.AddComponent<MeshRenderer>().sharedMaterial=mat;
    }

    private void Awake()
    {
        jade=Finish(new Color(0.08f,0.52f,0.43f)); dark=Finish(new Color(0.035f,0.15f,0.20f));
        bronze=Finish(new Color(0.65f,0.31f,0.12f)); gold=Finish(new Color(1f,0.73f,0.33f)); light=Finish(Mint,true);
        body=Group("Bell mantle",transform,Vector3.zero);
        Shell("Pleated cloak",body,new[]{0.32f,0.43f,0.75f,1.18f,1.36f},new[]{0.52f,0.54f,0.42f,0.28f,0.31f},jade,0.14f);
        Shell("Bronze hem",body,new[]{0.30f,0.36f,0.41f},new[]{0.54f,0.57f,0.54f},bronze,0.14f);
        Shell("Gorget",body,new[]{1.02f,1.17f,1.33f,1.38f},new[]{0.42f,0.49f,0.35f,0.2f},gold);
        Shell("Visor",body,new[]{1.32f,1.4f,1.7f,1.83f},new[]{0.16f,0.27f,0.30f,0.13f},dark);
        Shell("Bronze crown",body,new[]{1.60f,1.67f,1.78f,1.94f,2.06f},new[]{0.39f,0.36f,0.29f,0.15f,0.025f},bronze);
        Shell("Visor light",body,new[]{1.53f,1.57f},new[]{0.296f,0.30f},light);
        // Enamel ribs and a forked crest read from the arena's overhead camera.
        for(int i=0;i<8;i++)
        {
            var rib=Group("Crown engraving",body,Vector3.zero);
            rib.localRotation=Quaternion.Euler(0,i*45,0);
            var strip=Part("Patinated rib",PrimitiveType.Cube,rib,new Vector3(0,1.83f,.23f),new Vector3(.042f,.40f,.035f),dark);
            strip.localRotation=Quaternion.Euler(-43,0,0);
            var panel=Part("Mantle seam",PrimitiveType.Cube,rib,new Vector3(0,.69f,.47f),new Vector3(.055f,.68f,.036f),dark);
            panel.localRotation=Quaternion.Euler(-19,0,0);
            Part("Rivet",PrimitiveType.Sphere,rib,new Vector3(0,1.20f,.472f),Vector3.one*.095f,bronze);
        }
        foreach(int side in new[]{-1,1})
        {
            var crest=Part("Swept crown",PrimitiveType.Cube,body,new Vector3(.20f*side,2.01f,-.04f),new Vector3(.085f,.45f,.09f),gold);
            crest.localRotation=Quaternion.Euler(-10,0,-30*side);
        }
        var keystone=Part("Keystone",PrimitiveType.Cube,body,new Vector3(0,2.08f,-.05f),Vector3.one*.14f,light);
        keystone.localRotation=Quaternion.Euler(45,0,45);
        arms=Group("Mallets",body,Vector3.zero);
        foreach(int side in new[]{-1,1})
        {
            var arm=Group("Arm",arms,new Vector3(0.48f*side,1.15f,0));
            arm.localRotation=Quaternion.Euler(0,0,18f*side);
            Part("Pauldron",PrimitiveType.Sphere,arm,Vector3.zero,new Vector3(.38f,.33f,.44f),bronze);
            Part("Sleeve",PrimitiveType.Capsule,arm,new Vector3(0,-.23f,0),new Vector3(.19f,.19f,.19f),dark);
            Part("Gauntlet",PrimitiveType.Sphere,arm,new Vector3(0,-.43f,.06f),Vector3.one*.22f,gold);
            var fork=Group("Tuning fork",arm,new Vector3(0,-.42f,.10f));
            fork.localRotation=Quaternion.Euler(63,0,0);
            Part("Grip",PrimitiveType.Cylinder,fork,new Vector3(0,.16f,0),new Vector3(.07f,.24f,.07f),bronze);
            Part("Crossbar",PrimitiveType.Cube,fork,new Vector3(0,.4f,0),new Vector3(.25f,.08f,.08f),gold);
            foreach(int prong in new[]{-1,1})
                Part("Tine",PrimitiveType.Cube,fork,new Vector3(.1f*prong,.57f,0),new Vector3(.055f,.34f,.055f),light);
        }
        orbit=Group("Orbiting handbells",body,new Vector3(0,1.52f,0));
        for(int i=0;i<3;i++)
        {
            float a=i*Mathf.PI*2f/3;
            var bell=Group("Satellite bell",orbit,new Vector3(Mathf.Cos(a)*.79f,.10f,Mathf.Sin(a)*.79f));
            Shell("Cup",bell,new[]{-.13f,-.07f,.05f,.16f,.21f},new[]{.16f,.14f,.1f,.08f,.01f},gold);
            Part("Clapper",PrimitiveType.Sphere,bell,new Vector3(0,-.14f,0),Vector3.one*.09f,light);
        }
    }

    private float castUntil, moving;
    private string gesture;
    public void Cast(string style){gesture=style;castUntil=Time.time+.48f;}
    public void Locomotion(float speed){moving=Mathf.Clamp01(speed/3);}
    private void Update()
    {
        float t=Time.time;
        float pulse=Mathf.Sin(Mathf.PI*Mathf.Clamp01((castUntil-t)/.48f));
        body.localPosition=Vector3.up*(.11f+Mathf.Sin(t*3.4f)*.075f+.16f*pulse);
        body.localRotation=Quaternion.Euler(12*moving-8*pulse,0,0);
        orbit.localRotation=Quaternion.Euler(9+25*pulse,t*56+90*pulse,0);
        arms.localRotation=Quaternion.Euler(Mathf.Sin(t*3.4f)*6-(gesture=="finish"?115:58)*pulse,0,0);
    }
}
