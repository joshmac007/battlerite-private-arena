using System.Collections.Generic;
using UnityEngine;

// Short original bronze, reed and water sounds. Each cue is cached once per client.
// AudioSources obey Unity's listener volume and pause controls like scene audio.
internal static class IllaoiAudio
{
    enum Voice { Swing, Brass, Water, Hook, Spirit, Step, Shield, Counter, Pull, Wake, Wave, Catch, Thud, DeepShield, Vessel, WakeAnswer, VesselCall, FastCall, StepContact, SpiritHaul, DrawLine, DrawSoul, SoulHook }
    static readonly Dictionary<Voice,AudioClip> cache=new Dictionary<Voice,AudioClip>();
    static bool unavailable;
    static int nextVoice;

    // Spread first-use synthesis across the opening frames before the duel.
    internal static void WarmNext() {
        if(unavailable || nextVoice>(int)Voice.SoulHook || AudioListener.volume<=0f) return;
        var voice=(Voice)nextVoice++;
        try {
            if(!cache.ContainsKey(voice)) {
                var clip=Build(voice);
                if(clip!=null) cache.Add(voice,clip);
            }
        } catch(UnityException) {unavailable=true;}
    }

    internal static void Play(VesperCue.Action action,Vector3 where,int flags,int marks,float delay=0f) {
        if(unavailable || AudioListener.volume<=0f) return;
        Voice voice;
        float gain=.15f;
        switch(action) {
            case VesperCue.Action.IdolStrike: voice=Voice.Swing;break;
            case VesperCue.Action.IdolImpact: if(flags==0) return;voice=flags==2?Voice.Catch:Voice.Brass;break;
            case VesperCue.Action.IdolCall:voice=Voice.Shield;break;
            case VesperCue.Action.IdolSlam:if((flags&128)==0) return;voice=Voice.Thud;break;
            case VesperCue.Action.TentacleCoil:voice=Voice.Water;break;
            case VesperCue.Action.LessonCall:
                voice=marks==1?Voice.VesselCall:marks==2?Voice.FastCall:Voice.Water;break;
            case VesperCue.Action.WallAnchor:
                if(marks!=2) return;
                voice=Voice.WakeAnswer;gain=.13f;break;
            case VesperCue.Action.TentacleSlam:case VesperCue.Action.LessonSlam:
                voice=Voice.Wave;gain=(flags&128)!=0?.19f:.085f;break;
            case VesperCue.Action.SpiritLine:voice=Voice.Hook;break;
            case VesperCue.Action.SoulClaim:voice=Voice.SoulHook;break;
            case VesperCue.Action.TentacleMend:voice=Voice.Spirit;break;
            case VesperCue.Action.SpiritAnchor:voice=Voice.SpiritHaul;break;
            case VesperCue.Action.SpiritSpent:voice=marks==1?Voice.Vessel:Voice.Spirit;break;
            case VesperCue.Action.BreakerStep:
                voice=flags>0?Voice.StepContact:marks==1?Voice.Catch:Voice.Step;
                gain=flags>0?.19f:marks==1?.14f:.10f;break;
            case VesperCue.Action.StoneBrace:voice=Voice.Shield;break;
            case VesperCue.Action.DeepBrace:voice=Voice.DeepShield;break;
            case VesperCue.Action.BraceCaught:voice=Voice.Catch;gain=.20f;break;
            case VesperCue.Action.BraceCounter:voice=Voice.Counter;break;
            case VesperCue.Action.Undertow:voice=Voice.Pull;break;
            case VesperCue.Action.UndertowPull:if(flags==0) return;voice=Voice.Thud;gain=.12f;break;
            case VesperCue.Action.IdolsWake:voice=Voice.Wake;gain=.23f;break;
            case VesperCue.Action.WakeInner:case VesperCue.Action.WakeOuter:voice=Voice.Wave;gain=flags>0?.19f:.085f;break;
            default:return;
        }
        Emit(voice,where,gain,delay);
    }
    internal static void SpiritIntake(bool paid,Vector3 where) {
        if(!unavailable && AudioListener.volume>0f) Emit(paid?Voice.DrawSoul:Voice.DrawLine,where,.105f,0f);
    }
    static void Emit(Voice voice,Vector3 where,float gain,float delay) {
        try {
            AudioClip clip;
            if(!cache.TryGetValue(voice,out clip)) {clip=Build(voice);if(clip==null) return;cache.Add(voice,clip);}
            var emitter=new GameObject("Illaoi | "+voice);
            emitter.transform.position=where;
            var source=emitter.AddComponent<AudioSource>();
            source.playOnAwake=false;source.loop=false;source.spatialBlend=.65f;
            source.minDistance=5f;source.maxDistance=27f;source.dopplerLevel=0;
            source.volume=gain;
            source.clip=clip;
            if(delay>0f) source.PlayDelayed(delay);
            else source.Play();
            Object.Destroy(emitter,delay+clip.length+.1f);
        } catch(UnityException) {unavailable=true;}
    }
    static AudioClip Build(Voice voice) {
        float pitch,tail,bend,noise,metal;
        switch(voice) {
            case Voice.Swing:pitch=183;tail=.20f;bend=-88;noise=.59f;metal=.06f;break;
            case Voice.Brass:pitch=197;tail=.31f;bend=-24;noise=.17f;metal=.94f;break;
            case Voice.Water:pitch=115;tail=.48f;bend=140;noise=.37f;metal=.06f;break;
            case Voice.Hook:pitch=393;tail=.27f;bend=185;noise=.25f;metal=.25f;break;
            case Voice.Spirit:pitch=525;tail=.34f;bend=-76;noise=.09f;metal=.40f;break;
            case Voice.Step:pitch=114;tail=.18f;bend=-72;noise=.48f;metal=.08f;break;
            case Voice.Shield:pitch=159;tail=.37f;bend=26;noise=.10f;metal=.81f;break;
            case Voice.Counter:pitch=222;tail=.29f;bend=-100;noise=.27f;metal=.59f;break;
            case Voice.Pull:pitch=305;tail=.52f;bend=-180;noise=.32f;metal=.11f;break;
            case Voice.Wake:pitch=93;tail=.68f;bend=75;noise=.18f;metal=.72f;break;
            case Voice.Catch:pitch=610;tail=.17f;bend=-170;noise=.35f;metal=.92f;break;
            case Voice.Thud:pitch=145;tail=.20f;bend=-115;noise=.67f;metal=.12f;break;
            case Voice.DeepShield:pitch=113;tail=.44f;bend=45;noise=.19f;metal=.72f;break;
            case Voice.Vessel:pitch=462;tail=.36f;bend=-235;noise=.23f;metal=.48f;break;
            case Voice.WakeAnswer:pitch=149;tail=.42f;bend=11;noise=.04f;metal=.96f;break;
            case Voice.VesselCall:pitch=155;tail=.52f;bend=183;noise=.35f;metal=.10f;break;
            case Voice.FastCall:pitch=211;tail=.31f;bend=206;noise=.33f;metal=.15f;break;
            case Voice.StepContact:pitch=118;tail=.27f;bend=-48;noise=.29f;metal=.85f;break;
            case Voice.SpiritHaul:pitch=486;tail=.43f;bend=-281;noise=.22f;metal=.32f;break;
            case Voice.DrawLine:pitch=132;tail=.22f;bend=92;noise=.38f;metal=.07f;break;
            case Voice.DrawSoul:pitch=105;tail=.28f;bend=114;noise=.31f;metal=.36f;break;
            case Voice.SoulHook:pitch=315;tail=.30f;bend=259;noise=.20f;metal=.53f;break;
            default:pitch=136;tail=.35f;bend=-85;noise=.51f;metal=.21f;break;
        }
        const int sampleRate=22050;
        int samples=Mathf.CeilToInt(tail*sampleRate);
        var pcm=new float[samples];var rng=new System.Random(973+(int)voice);
        float lowpass=0;
        for(int i=0;i<samples;i++) {
            float sec=i/(float)sampleRate,u=sec/tail;
            float phase=2f*Mathf.PI*sec*(pitch+.5f*bend*u);
            float envelope=Mathf.Min(1f,sec/.010f)*(1f-u)*(1f-u);
            float chime=.22f*Mathf.Sin(2.72f*phase)*Mathf.Exp(-6f*u)+.13f*Mathf.Sin(4.18f*phase)*Mathf.Exp(-13f*u);
            if(voice==Voice.WakeAnswer)
                chime+=.22f*Mathf.Sin(1.50f*phase)*(1f-Mathf.Exp(-12f*u));
            lowpass=.79f*lowpass+.21f*(2f*(float)rng.NextDouble()-1f);
            pcm[i]=envelope*(.45f*Mathf.Sin(phase)+metal*chime+noise*lowpass);
        }
        var clip=AudioClip.Create("Illaoi "+voice,samples,1,sampleRate,false);
        if(clip==null) return null;
        clip.SetData(pcm,0);return clip;
    }
}
