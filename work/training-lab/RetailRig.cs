using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

public sealed class RetailRig : MonoBehaviour
{
    [Serializable] public class Entry { public string id; public string[] names,paths,bundles; }
    [Serializable] public class Catalog { public Entry[] models; }
    public AnimationClip idle,run;
    public GameObject body;
    private float speed,phase,until;
    public void Locomotion(float value){speed=value;}
    public void Cast(string kind){until=Time.time+.28f;}
    private void LateUpdate()
    {
        if(body==null)return;
        AnimationClip clip=speed>.18f && run!=null ? run : idle;
        phase+=Time.deltaTime*(speed>.18f ? Mathf.Clamp(speed*.36f,.8f,1.7f) : 1);
        if(clip!=null && clip.length>.01f)clip.SampleAnimation(body,phase%clip.length);
        float recoil=Mathf.Max(0,until-Time.time)/.28f;
        body.transform.localRotation=Quaternion.Euler(-14*Mathf.Sin(Mathf.PI*recoil),0,0);
    }

    public static T Asset<T>(AssetBundle bundle,string name) where T : UnityEngine.Object
    {
        foreach(string path in bundle.GetAllAssetNames())
        {
            if(!string.Equals(Path.GetFileNameWithoutExtension(path),name,StringComparison.OrdinalIgnoreCase))continue;
            if(typeof(T)==typeof(AnimationClip))
            {
                T[] clips=bundle.LoadAssetWithSubAssets<T>(path);
                if(clips.Length>0)return clips[0];
            }
            else return bundle.LoadAsset<T>(path);
        }
        return null;
    }
}
