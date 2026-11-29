using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VesperCastFx
{
    Mesh spiritMesh;
    Transform spiritModel;
    Material spiritMaterial;
    Texture2D spiritRamp;

    Material ShadeSpirit(Vector3[] normals,Vector3 key) {
        // Bright arena tiles are visible through the echo. Write depth so the
        // far arm, cloak and jagged back faces do not pile up into solid white.
        var shader=Shader.Find("Standard");
        if(shader==null || !shader.isSupported) return material;
        spiritMaterial=new Material(shader){name="Exposed spirit | amethyst"};
        spiritMaterial.SetFloat("_Mode",2f);
        spiritMaterial.SetInt("_SrcBlend",(int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        spiritMaterial.SetInt("_DstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        spiritMaterial.SetInt("_ZWrite",1);
        spiritMaterial.EnableKeyword("_ALPHABLEND_ON");
        spiritMaterial.SetOverrideTag("RenderType","Transparent");
        spiritMaterial.renderQueue=2998;
        spiritMaterial.color=new Color(.77f,.71f,.85f,.78f);
        spiritMaterial.SetFloat("_Glossiness",.08f);
        var uv=new Vector2[normals.Length];
        for(int i=0;i<uv.Length;i++) uv[i]=new Vector2(.5f+.47f*Vector3.Dot(normals[i],key),.5f);
        spiritMesh.uv=uv;
        const int width=32;
        spiritRamp=new Texture2D(width,1,TextureFormat.RGB24,false);
        spiritRamp.wrapMode=TextureWrapMode.Clamp;
        var tones=new Color[width];
        for(int i=0;i<width;i++)
            tones[i]=Color.Lerp(new Color(.14f,.075f,.24f),new Color(.62f,.48f,.82f),Mathf.SmoothStep(0,1,i/(width-1f)));
        spiritRamp.SetPixels(tones);spiritRamp.Apply(false,true);
        spiritMaterial.mainTexture=spiritRamp;
        return spiritMaterial;
    }

    // Freeze the opponent's posed, visible costume at impact. The echo has no
    // animator or collider and never follows the live champion across the floor.
    internal int CaptureSpiritPose(Transform opponent,bool hitRim=false) {
        if(opponent==null || spiritMesh!=null) return 0;
        var parts=new List<CombineInstance>();
        var toAnchor=Matrix4x4.TRS(transform.position-opponent.position,Quaternion.identity,Vector3.one);
        var local=transform.worldToLocalMatrix*toAnchor;
        int count=0;
        try {
            foreach(var skin in opponent.GetComponentsInChildren<SkinnedMeshRenderer>()) {
                if(!skin.enabled || skin.sharedMesh==null) continue;
                count+=skin.sharedMesh.vertexCount;
                if(count>65534) return 0;
                var pose=new Mesh();
                parts.Add(new CombineInstance{mesh=pose,transform=local*skin.transform.localToWorldMatrix});
                skin.BakeMesh(pose);
            }
            if(parts.Count==0) return 0;
            spiritMesh=new Mesh{name="Illaoi | exposed spirit"};
            spiritMesh.CombineMeshes(parts.ToArray(),true,true);
            var normals=spiritMesh.normals;
            var colors=new Color32[normals.Length];
            var key=transform.InverseTransformDirection(new Vector3(-.45f,.75f,.48f).normalized);
            for(int i=0;i<colors.Length;i++) {
                float light=Mathf.Clamp01(.5f+.5f*Vector3.Dot(normals[i],key));
                var color=Color.Lerp(new Color(.23f,.13f,.37f),new Color(.78f,.65f,.95f),light);
                color.a=.66f+.12f*light;
                colors[i]=color;
            }
            spiritMesh.colors32=colors;
            var ghost=new GameObject(hitRim?"Step contact silhouette":"Exposed champion");
            ghost.layer=gameObject.layer;
            spiritModel=ghost.transform;
            spiritModel.SetParent(transform,false);
            ghost.AddComponent<MeshFilter>().sharedMesh=spiritMesh;
            var renderer=ghost.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=hitRim?ShadeImpactRim(normals):ShadeSpirit(normals,key);
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            return spiritMesh.vertexCount;
        } finally {
            foreach(var part in parts) Destroy(part.mesh);
        }
    }
}
