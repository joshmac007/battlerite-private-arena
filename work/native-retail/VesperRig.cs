using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// The rig stores bind-local vertex data and sampled local bone transforms.
internal sealed partial class VesperRig : IDisposable
{
    sealed class Clip {
        public string Name;
        public float Fps;
        public int Frames;
        public Vector3[] Positions;
        public Quaternion[] Rotations;
        public float Duration { get { return (Frames-1)/Fps; } }
    }
    public readonly GameObject Root = new GameObject("Vesper Bellkeeper");
    readonly Dictionary<string,Clip> clips = new Dictionary<string,Clip>(StringComparer.OrdinalIgnoreCase);
    readonly List<UnityEngine.Object> resources = new List<UnityEngine.Object>();
    Transform[] bones;
    Clip current;
    float started;
    bool loop;
    internal int MeshCount {get;private set;}
    internal int BoneCount {get {return bones.Length;}}
    internal int ClipCount {get {return clips.Count;}}
    internal string Playing {get {return current==null ? "" : current.Name;}}

    static Vector3 Vector(BinaryReader r) {return new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());}
    static Quaternion Rotation(BinaryReader r) {return new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());}
    static int Count(BinaryReader r,int max,string field) {
        int n=r.ReadInt32();
        if(n<1 || n>max) throw new InvalidDataException("Invalid Vesper "+field+" count: "+n);
        return n;
    }
    internal VesperRig(string path,bool illaoi=false) {
        if(illaoi) Root.name="Illaoi, Tide Priestess";
        try {
            using(var reader=new BinaryReader(File.OpenRead(path))) {
                if(reader.ReadInt32()!=0x31534156) throw new InvalidDataException("Vesper model format mismatch");
                int n=Count(reader,256,"bone");
                bones=new Transform[n];
                for(int i=0;i<n;i++) {
                    string name=reader.ReadString();
                    int parent=reader.ReadInt32();
                    if(parent>=i || parent< -1) throw new InvalidDataException("Invalid parent of "+name);
                    var bone=new GameObject(name).transform; bones[i]=bone;
                    bone.SetParent(parent<0 ? Root.transform : bones[parent],false);
                    bone.localPosition=Vector(reader); bone.localRotation=Rotation(reader);
                }
                int meshes=Count(reader,128,"material");
                for(int i=0;i<meshes;i++) BuildMesh(reader,illaoi);
                int clipCount=Count(reader,128,"animation");
                for(int i=0;i<clipCount;i++) {
                    var clip=new Clip{Name=reader.ReadString(),Fps=reader.ReadSingle(),Frames=Count(reader,10000,"frame")};
                    if(!(clip.Fps>0 && clip.Fps<=240)) throw new InvalidDataException("Invalid animation FPS "+clip.Name);
                    int samples=checked(clip.Frames*n);
                    clip.Positions=new Vector3[samples]; clip.Rotations=new Quaternion[samples];
                    for(int s=0;s<samples;s++) {clip.Positions[s]=Vector(reader);clip.Rotations[s]=Rotation(reader);}
                    clips.Add(clip.Name,clip);
                }
                if(reader.BaseStream.Position!=reader.BaseStream.Length) throw new InvalidDataException("Extra Vesper model data");
            }
            foreach(string name in illaoi?new[]{"Idle","Run","Idol Strike","Call and Response"}:new[]{"Idle","Chime","Death Knell"}) if(!clips.ContainsKey(name)) throw new InvalidDataException("Missing animation "+name);
            if(illaoi) PrepareIllaoiMotion();
            Root.transform.localScale=Vector3.one*.93f;
            Play("Idle",true);
        } catch {Dispose();throw;}
    }
    void BuildMesh(BinaryReader reader,bool illaoi) {
        string name=reader.ReadString();
        Vector3 rgb=Vector(reader);
        int n=Count(reader,65535,"vertex");
        var vertices=new Vector3[n]; var normals=new Vector3[n]; var weights=new BoneWeight[n];
        var bind=new Matrix4x4[bones.Length];
        for(int j=0;j<bones.Length;j++) bind[j]=bones[j].worldToLocalMatrix*Root.transform.localToWorldMatrix;
        for(int i=0;i<n;i++) {
            var local=Vector(reader);var normal=Vector(reader);
            int j=reader.ReadInt32();
            if(j<0 || j>=bones.Length) throw new InvalidDataException("Invalid weight in "+name);
            vertices[i]=Root.transform.InverseTransformPoint(bones[j].TransformPoint(local));
            normals[i]=Root.transform.InverseTransformDirection(bones[j].TransformDirection(normal)).normalized;
            weights[i]=new BoneWeight{boneIndex0=j,weight0=1f};
        }
        int count=Count(reader,1000000,"index");
        if(count%3!=0) throw new InvalidDataException("Invalid triangle count in "+name);
        int[] indices=new int[count];
        for(int i=0;i<count;i++) {
            indices[i]=reader.ReadInt32();
            if(indices[i]<0 || indices[i]>=n) throw new InvalidDataException("Invalid vertex in "+name);
        }
        var mesh=new Mesh{name=name};resources.Add(mesh);
        mesh.vertices=vertices; mesh.normals=normals;mesh.boneWeights=weights;mesh.bindposes=bind;
        mesh.triangles=indices;mesh.RecalculateBounds();
        var group=new GameObject(name);
        group.transform.SetParent(Root.transform,false);
        var render=group.AddComponent<SkinnedMeshRenderer>();
        render.bones=bones; render.rootBone=bones[0];render.sharedMesh=mesh;
        render.updateWhenOffscreen=true;
        render.localBounds=new Bounds(new Vector3(0,1.15f,0),new Vector3(5,5,5));
        var shader=Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse") ?? Shader.Find("Diffuse") ?? Shader.Find("Unlit/Color");
        if(shader==null) throw new InvalidOperationException("No supported character shader");
        var material=new Material(shader){name=name};
        resources.Add(material);
        var color=new Color(rgb.x,rgb.y,rgb.z,1);
        material.color=color;
        bool metal=name.StartsWith("Brass",StringComparison.OrdinalIgnoreCase)||name.StartsWith("Gold",StringComparison.OrdinalIgnoreCase);
        bool glow=name.StartsWith("Lumen",StringComparison.OrdinalIgnoreCase);
        if(material.HasProperty("_Metallic")) material.SetFloat("_Metallic",metal ? .48f : 0f);
        if(material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness",metal ? .48f : .21f);
        if(material.HasProperty("_EmissionColor")) {material.EnableKeyword("_EMISSION");material.SetColor("_EmissionColor",color*(glow ? 0.9f : 0.18f));}
        var ramp=VesperCostumeLight.Apply(mesh,material,color,name,illaoi);
        if(ramp!=null) resources.Add(ramp);
        render.sharedMaterial=material;MeshCount++;
    }
    internal void Play(string name,bool repeat) {
        Clip c;
        if(!clips.TryGetValue(name,out c)) return;
        if(legBones!=null && current!=null) {
            StartBlend(name,repeat);
            current=c;loop=repeat;started=Time.unscaledTime;
            return;
        }
        current=c;loop=repeat;started=Time.unscaledTime;
        Pose();
    }
    internal void Locomotion(bool moving,float travel) {
        if(legBones!=null) {
            wantsRun=moving;
            if(travel>0f) stridePhase=Mathf.Repeat(stridePhase+travel/3.2f,1f);
            gaitWeight=Mathf.MoveTowards(gaitWeight,moving?1f:0f,Time.unscaledDeltaTime*9f);
        }
        if(!loop) return;
        string next=moving ? "Run" : "Idle";
        if(Playing!=next) Play(next,true);
    }
    internal void Pose() {
        if(current==null) return;
        float t=Time.unscaledTime-started;
        if(!loop && t>current.Duration) {
            Play(legBones!=null && wantsRun?"Run":"Idle",true);
            if(legBones==null) return;
            t=0f;
        }
        float f=loop && current.Frames>1 ? (t*current.Fps)%(current.Frames-1) : Mathf.Min(t*current.Fps,current.Frames-1);
        if(legBones!=null) {PoseIllaoi(f);return;}
        int first=Mathf.FloorToInt(f),next=Math.Min(first+1,current.Frames-1);
        float blend=f-first;
        for(int i=0;i<bones.Length;i++) {
            int a=first*bones.Length+i,b=next*bones.Length+i;
            bones[i].localPosition=Vector3.Lerp(current.Positions[a],current.Positions[b],blend);
            bones[i].localRotation=Quaternion.Slerp(current.Rotations[a],current.Rotations[b],blend);
        }
    }
    public void Dispose() {
        if(Root!=null) UnityEngine.Object.Destroy(Root);
        foreach(var obj in resources) if(obj!=null) UnityEngine.Object.Destroy(obj);
        resources.Clear();
    }
}
