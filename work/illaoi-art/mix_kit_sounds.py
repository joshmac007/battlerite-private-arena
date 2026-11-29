"""Render Illaoi's authored dry cue track on the timebase of a native.mp4 capture."""
import argparse
import bisect
import csv
import json
import math
import os
import re
import struct
import subprocess
import tempfile
import wave
from array import array
from collections import Counter
from pathlib import Path
from film_clock import clock

# Compile and run the shipping synthesis and dispatch C# itself. These offline
# Unity shims collect the clip and volume supplied to AudioSource.Play().
SHIM = r"""
using System;
using System.IO;
using UnityEngine;
namespace UnityEngine {
    public struct Vector3 {}
    public class UnityException : Exception {}
    public class Object { public static void Destroy(object o,float seconds) {} }
    public class Transform { public Vector3 position; }
    public class GameObject {
        public Transform transform=new Transform();
        public GameObject(string label) {}
        public T AddComponent<T>() where T:new() {return new T();}
    }
    public static class AudioListener {public static float volume=1f;}
    public class AudioClip {
        public string name; public float[] data; public int rate;
        public float length {get {return (float)data.Length/rate;}}
        public static AudioClip Create(string name,int count,int channels,int hz,bool stream) {
            return new AudioClip{name=name,rate=hz};
        }
        public void SetData(float[] pcm,int offset) {data=pcm;}
    }
    public class AudioSource {
        public bool playOnAwake,loop;public float spatialBlend,minDistance,maxDistance,dopplerLevel,volume;
        public AudioClip clip;
        public void Play() {Collect.last=clip;Collect.volume=volume;}
        public void PlayDelayed(float delay) {Play();}
    }
    public static class Mathf {
        public const float PI=(float)Math.PI;
        public static int CeilToInt(float x){return (int)Math.Ceiling(x);}
        public static float Min(float a,float b){return Math.Min(a,b);}
        public static float Exp(float x){return (float)Math.Exp(x);}
        public static float Sin(float x){return (float)Math.Sin(x);}
    }
}
class Collect {
    public static AudioClip last;public static float volume;
    static void Main(string[] args) {
        using(var output=new BinaryWriter(File.Create(args[0]))) {
            string line;
            while((line=Console.ReadLine())!=null) {
                var fields=line.Split(',');
                last=null;
                if(fields[0]=="SpiritIntake")
                    IllaoiAudio.SpiritIntake(fields[1]=="1",new Vector3());
                else {
                    var cue=(VesperCue.Action)Enum.Parse(typeof(VesperCue.Action),fields[0]);
                    IllaoiAudio.Play(cue,new Vector3(),int.Parse(fields[1]),int.Parse(fields[2]));
                }
                if(last==null) {output.Write(0);continue;}
                output.Write(last.data.Length);output.Write(last.rate);output.Write(volume);
                foreach(float sample in last.data) output.Write(sample);
            }
        }
    }
}
"""


def sounds(keys):
    """Return PCM for each distinct logged action/flags pair that emits a clip."""
    native = Path(__file__).resolve().parents[1] / "native-retail"
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    with tempfile.TemporaryDirectory(prefix="illaoi-film-audio-") as tmp:
        temp = Path(tmp)
        shim, exe, pcm = temp/"Collect.cs", temp/"Collect.exe", temp/"clips.pcm"
        shim.write_text(SHIM, encoding="utf-8")
        subprocess.run([compiler, "/nologo", "/nowarn:0649", "/optimize+", "/out:"+str(exe),
                        shim, native/"IllaoiAudio.cs", native/"VesperCue.cs"], check=True)
        subprocess.run([exe, pcm], input="".join(f"{cue},{flag},{marks}\n" for cue,flag,marks in keys),
                       text=True, check=True)
        found = {}
        with pcm.open("rb") as stream:
            for key in keys:
                size, = struct.unpack("<i",stream.read(4))
                if not size:
                    continue
                hz, gain = struct.unpack("<if",stream.read(8))
                if hz != 22050:
                    raise ValueError(f"Unexpected client sample rate {hz}")
                samples = array("f")
                samples.fromfile(stream,size)
                found[key] = gain, samples
        return found


def render(folder, output):
    sync = json.loads((folder/"sync.json").read_text(encoding="utf-8-sig"))
    client = Path(sync["client"])
    if not client.is_absolute():
        client = folder/client
    with (client/"illaoi-events.csv").open(encoding="utf-8-sig") as stream:
        events = [(int(r["tick"]), (r["action"], int(r["flags"]), int(r["marks"])))
                  for r in csv.DictReader(stream) if r["actor"]=="200"]
    samples = sync["samples"]
    to_seconds=clock(folder)
    ticks = [t for t,_ in samples]
    # The in-game emitter for a confirmed Step strikes at the victim crossing.
    # Use that seat's recorded scheduling delay on the dry film track too.
    presentation=(client/"art-runtime.txt").read_text()
    delays={int(t):float(d) for t,d in re.findall(r"step audio tick=(\d+) delay=([\d.eE+-]+)",presentation)}
    cast_delays={(kind,int(t)):float(delay) for kind,t,delay in re.findall(
        r"cast timing kind=(\w+) tick=(\d+) snapshot=-?\d+ at=[\d.eE+-]+ delay=([\d.eE+-]+)",presentation)}
    if len(ticks)<2 or any(b<a or t2<t1 for (a,t1),(b,t2) in zip(samples,samples[1:])):
        raise ValueError("Capture needs nondecreasing tick/time samples")
    duration = float(subprocess.check_output(
        ["ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=duration",
         "-of", "default=nk=1:nw=1", folder/"native.mp4"],text=True))
    hz=22050
    mix=array("f",[0.0])*round(duration*hz)
    scheduled=[]
    for tick,key in events:
        if tick<ticks[0] or tick>ticks[-1]:
            continue
        stamp=to_seconds(tick)
        if key[0]=="BreakerStep":
            stamp+=delays.get(tick,0)
        elif (key[0],tick) in cast_delays:
            delay=cast_delays[key[0],tick]
            if key[0] in ("SpiritLine","SoulClaim") and delay>.06:
                scheduled.append((stamp,("SpiritIntake",int(key[0]=="SoulClaim"),0),tick))
            stamp+=delay
        elif key[0]=="SoulClaim":
            # Original six-tick captures shared the normal Hook voice.
            key=("SpiritLine",key[1],key[2])
        scheduled.append((stamp,key,tick))
    clips=sounds(sorted({key for _,key,_ in scheduled}))
    starts=[]
    for stamp,key,tick in scheduled:
        if key not in clips:
            continue
        start=round(stamp*hz)
        gain, pcm=clips[key]
        for j in range(max(0,-start),min(len(pcm),len(mix)-start)):
            mix[start+j]+=gain*pcm[j]
        starts.append((stamp,key[0],tick))
    if not starts:
        raise ValueError("No audible Illaoi events fall inside the synchronized capture")
    peak=max(map(abs,mix))
    if peak>1:
        raise ValueError(f"Peak {peak:.3f} exceeds PCM headroom")
    with wave.open(str(output),"wb") as wav:
        wav.setparams((1,2,hz,len(mix),"NONE","not compressed"))
        wav.writeframes(array("h",(round(max(-1,min(1,v))*32767) for v in mix)).tobytes())
    print(f"{output}\nPCM mono {hz} Hz, {len(mix)/hz:.4f} s, {len(starts)} observed cues, "
          f"peak {20*math.log10(peak):.1f} dBFS")
    print(f"Tick {starts[0][2]} ({starts[0][1]}) begins at native.mp4 +{starts[0][0]:.4f} s.")
    print(", ".join(f"{name} x{count}" for name,count in sorted(Counter(v[1] for v in starts).items())))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture",type=Path)
    parser.add_argument("--output",type=Path)
    args=parser.parse_args()
    render(args.capture,args.output or args.capture/"kit-sounds.wav")
