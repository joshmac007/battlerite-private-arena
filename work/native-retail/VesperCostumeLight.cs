using UnityEngine;

// The retail map's baked character lighting lives in its own skin shader.
// Supply a diffuse and metal ramp to the custom materials using bind-pose
// normals. The ramp gives the moving panels consistent sculpted highlights.
internal static class VesperCostumeLight
{
    internal static Texture2D Apply(Mesh mesh,Material material,Color baseColor,string name,bool illaoi)
    {
        if(!material.HasProperty("_MainTex") || !material.HasProperty("_EmissionMap")) return null;
        bool metal=name=="Brass aged" || name=="Gold edge" || name=="Oxide bronze";
        bool glow=name.StartsWith("Lumen");
        var key=new Vector3(-.54f,.77f,.34f).normalized;
        var half=new Vector3(-.34f,.89f,-.30f).normalized;
        Vector3[] normals=mesh.normals;
        var uv=new Vector2[normals.Length];
        for(int i=0;i<normals.Length;i++) {
            var n=normals[i].normalized;
            // A narrow counter-light catches the silhouette of the fork and bell.
            float light=Vector3.Dot(n,key)*.46f+.51f;
            float glint=Mathf.Max(0f,Vector3.Dot(n,half));
            uv[i]=new Vector2(Mathf.Clamp01(light),glint);
        }
        mesh.uv=uv;
        const int width=48,height=32;
        var tex=new Texture2D(width,height,TextureFormat.RGB24,false);
        tex.name=name+" | enamel and silk shading";
        tex.wrapMode=TextureWrapMode.Clamp;
        tex.filterMode=FilterMode.Bilinear;
        var pixels=new Color[width*height];
        var shade=new Color(baseColor.r*.32f,baseColor.g*.41f,baseColor.b*.54f);
        var lit=Color.Lerp(baseColor,metal ? new Color(1f,.88f,.63f) : new Color(.87f,.99f,1f),metal?.44f:.15f);
        var reflection=new Color(1f,.96f,.82f);
        float specPower=metal?11f:20f, specStrength=metal?.70f:.20f;
        if(illaoi) {
            // Keep warm skin and dark hair distinct from the idol under the arena's bright fill.
            if(name.StartsWith("Skin") || name=="Lip terracotta") {
                shade=new Color(baseColor.r*.60f,baseColor.g*.43f,baseColor.b*.43f);
                lit=Color.Lerp(baseColor,new Color(.88f,.58f,.42f),.19f);
                reflection=lit;specStrength=.18f;specPower=5f;
            } else if(name=="Black brown hair" || name=="Braid highlight") {
                reflection=new Color(.42f,.30f,.28f);specPower=8f;specStrength=.28f;
            } else if(name=="Oxide jade" || name=="Verdigris") {
                reflection=new Color(.68f,.84f,.66f);specPower=10f;specStrength=.34f;
                if(material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness",.37f);
            } else if(name=="Brass aged") {
                shade=Color.Lerp(shade,new Color(.11f,.21f,.16f),.35f);
                specStrength=.50f;
            } else if(!metal && !glow) {
                specStrength=.075f;
            }
        }
        for(int y=0;y<height;y++) {
            float spec=Mathf.Pow(y/(height-1f),specPower)*specStrength;
            for(int x=0;x<width;x++) {
                float light=Mathf.SmoothStep(0f,1f,x/(width-1f));
                Color c=Color.Lerp(shade,lit,light);
                c=Color.Lerp(c,reflection,spec);
                pixels[y*width+x]=glow ? Color.Lerp(c,baseColor,.68f) : c;
            }
        }
        tex.SetPixels(pixels);tex.Apply(false,true);
        // The private Training arena exposes metal and skin much more brightly
        // than the portrait studio. Leave room for carved relief in direct light.
        float albedo=1f, emission=glow?.85f:.38f;
        if(illaoi) {
            if(metal) {albedo=.55f;emission=.16f;}
            else if(name.StartsWith("Skin") || name=="Lip terracotta") {albedo=.70f;emission=.23f;}
            else if(name=="Black brown hair" || name=="Braid highlight") {albedo=.75f;emission=.20f;}
            else if(glow) {albedo=.70f;emission=.55f;}
        }
        material.color=new Color(albedo,albedo,albedo,1f);
        material.mainTexture=tex;
        material.SetTexture("_EmissionMap",tex);
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor",Color.white*emission);
        return tex;
    }
}
