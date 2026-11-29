"""Prepare unlabeled real-time clips and time-ordered strips for independent review."""
import argparse
import bisect
import csv
import json
from pathlib import Path
import random
import subprocess


def make(folder, destination):
    sync = json.loads((folder / "sync.json").read_text())
    ticks, times = zip(*sync["samples"])
    with (Path(sync["client"]) / "illaoi-events.csv").open() as stream:
        events = list(csv.DictReader(stream))
    cuts = [("BreakerStep",0,.42,1.75), ("BreakerStep",1,.42,1.75),
            ("IdolCall",0,.42,2.05), ("SpiritLine",0,.35,2.55), ("IdolsWake",0,.40,2.65)]
    random.SystemRandom().shuffle(cuts)
    destination.mkdir(parents=True,exist_ok=True)
    key = {}
    for letter,(name,index,before,length) in zip("ABCDE",cuts):
        tick = int([r for r in events if r["action"]==name and r["actor"]=="200"][index]["tick"])
        i = bisect.bisect_left(ticks,tick)
        if not 0<i<len(ticks):
            raise ValueError((name,tick,ticks[0],ticks[-1]))
        when = times[i-1]+(tick-ticks[i-1])*(times[i]-times[i-1])/(ticks[i]-ticks[i-1])
        src = ["ffmpeg","-v","error","-nostdin","-y","-ss",str(max(0,when-before)),"-i",str(folder/"native.mp4")]
        portion = "crop=iw*0.69:ih*0.98:(iw-ow)*0.53:ih-oh"
        subprocess.run([*src,"-t",str(length),"-vf",portion+",fps=30","-an","-c:v","libx264","-crf","14",str(destination/(letter+".mp4"))],check=True)
        subprocess.run(["ffmpeg","-v","error","-y","-i",str(destination/(letter+".mp4")),"-vf",
                        "fps="+str(12/length)+",scale=420:-2,tile=3x4:padding=2:color=gray","-frames:v","1",
                        str(destination/(letter+".jpg"))],check=True)
        subprocess.run(["ffmpeg","-v","error","-y","-i",str(destination/(letter+".mp4")),"-vf",
                        "crop=iw*.60:ih*.56:(iw-ow)*.5:(ih-oh)*.44,fps="+str(16/length)+
                        ",scale=470:-2,tile=4x4:padding=2:color=gray","-frames:v","1",
                        str(destination/(letter+"-detail.jpg"))],check=True)
        key[letter] = [name,index,when]
    (folder / ("key-"+destination.name+".json")).write_text(json.dumps(key,indent=2))


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("folder",type=Path)
    parser.add_argument("destination",type=Path)
    args=parser.parse_args()
    make(args.folder,args.destination)
