using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gameplay.GameObjects;
using UnityEngine;

// QA-only inspection of the original model already bound to Ashka's entity.
public sealed partial class VesperPresentation
{
    internal static Transform ObservedArenaModel(GameObjectId id){
        if(modelSystem==null)return null;
        int slot;
        var map=(Dictionary<GameObjectId,int>)Map.GetValue(modelSystem);
        if(map==null || !map.TryGetValue(id,out slot))return null;
        object list=States.GetValue(modelSystem);
        var values=(Array)list.GetType().GetField("Values",Any).GetValue(list);
        if(slot<0 || slot>=values.Length)return null;
        object state=values.GetValue(slot);
        if(state==null || !id.Equals(state.GetType().GetField("Id",Any).GetValue(state)))return null;
        var view=(Component)state.GetType().GetField("InstanceView",Any).GetValue(state);
        return view!=null && view.gameObject.activeInHierarchy?view.transform:null;
    }
}

public static partial class TrainingWireProfile
{
    static readonly bool fireballCamera=Array.IndexOf(mixedArgs,"-mixedFireballCamera")>=0;
    static FireballReplayExit replayExit;
    internal static void EnsureReplayExit(){
        if(!fireballDrill || replayExit!=null)return;
        var obj=new GameObject("Private Arena replay flush observer");
        UnityEngine.Object.DontDestroyOnLoad(obj);
        replayExit=obj.AddComponent<FireballReplayExit>();
        if(!shortFireball)replayExit.Done=ResultFile("end-completed-match");
    }
    static StreamWriter fireballModels;
    static StreamWriter searingParticles;
    static int searingThrough=-1,lastParticleTick=-1;
    static readonly HashSet<int> capturedFireballs=new HashSet<int>();
    internal static void SampleRenderedFireball(){
        if(mixedWorld==null || !fireballCamera || mixedSeat!=2 || mixedRound!=1 || mixedPhase!=1597037275)return;
        GameObjectTypeId cast=MixedState(mixedWorld,new GameObjectId(212,1),"CastingAbilityType");
        ObserveFireballView(mixedTick,cast.Id);
    }
    static void ObserveFireballView(int tick,int predicted){
        if(!fireballCamera || mixedRound!=1 || mixedSeat!=2 || mixedPhase!=1597037275)return;
        if((!searingDrill && tick-mixedFightStart<180) || tick-mixedFightStart>820)return;
        var root=VesperPresentation.ObservedArenaModel(new GameObjectId(212,1));
        if(root==null)return;
        if(searingDrill && predicted==47)searingThrough=tick+24;
        if(searingDrill && tick<=searingThrough && tick!=lastParticleTick){
            lastParticleTick=tick;
            if(searingParticles==null)searingParticles=LogFile("searing-particles.csv","tick,system,object");
            foreach(var system in UnityEngine.Object.FindObjectsOfType<ParticleSystem>()){
                if(!system.IsAlive() || (system.transform.position-root.position).sqrMagnitude>100)continue;
                var ancestor=system.transform;
                while(ancestor.parent!=null && !ancestor.name.Contains("(Clone)"))ancestor=ancestor.parent;
                searingParticles.WriteLine(tick+","+system.name.Replace(","," ")+","+ancestor.name.Replace(","," "));
            }
        }
        var clips=new List<string>();
        foreach(var animation in root.GetComponentsInChildren<Animation>(false)){
            foreach(AnimationState state in animation)
                if(state.enabled && state.weight>.001)clips.Add(state.name+"@"+state.normalizedTime.ToString("0.00",CultureInfo.InvariantCulture));
        }
        foreach(var animator in root.GetComponentsInChildren<Animator>(false)){
            if(!animator.enabled || animator.runtimeAnimatorController==null)continue;
            for(int layer=0;layer<animator.layerCount;layer++){
                foreach(var sample in animator.GetCurrentAnimatorClipInfo(layer))
                    if(sample.clip!=null && sample.weight>.001)clips.Add(sample.clip.name);
                if(animator.IsInTransition(layer))
                    foreach(var sample in animator.GetNextAnimatorClipInfo(layer))
                        if(sample.clip!=null && sample.weight>.001)clips.Add(sample.clip.name);
            }
        }
        if(fireballModels==null)fireballModels=LogFile("ashka-native-model.csv","tick,ability,root,renderers,clips");
        int rendered=0;
        foreach(var renderer in root.GetComponentsInChildren<Renderer>(false))if(renderer.enabled)rendered++;
        fireballModels.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4}",tick,predicted,
            root.name.Replace(","," "),rendered,string.Join("|",clips.ToArray()).Replace(","," ")));
        if(Array.IndexOf(mixedArgs,"-mixedFireballScreenshots")>=0 && rendered>0 && (predicted==2031258179 || predicted==436368160) && capturedFireballs.Add(predicted))
            Application.CaptureScreenshot(ResultFile("ashka-cast-"+predicted+".png"));
    }
}

public sealed class FireballReplayExit : MonoBehaviour
{
    internal string Done;
    float nextCheck;
    void LateUpdate(){TrainingWireProfile.SampleRenderedFireball();}
    void Update(){
        if(Time.realtimeSinceStartup<nextCheck || Done==null)return;
        nextCheck=Time.realtimeSinceStartup+.25f;
        if(File.Exists(Done)){Done=null;Application.Quit();}
    }
}
