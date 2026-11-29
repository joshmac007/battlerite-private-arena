"""Inspect matched native frame crops around a captured cast, including its warning and contact."""
import argparse
import csv
import json
import math
import subprocess
import sys
from pathlib import Path
from PIL import Image,ImageDraw,ImageFont
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"illaoi-art"))
from film_clock import clock

def extract(folder,action,ordinal,out,shift):
    client=Path(json.loads((folder/"sync.json").read_text())["client"])
    events=list(csv.DictReader((client/"illaoi-events.csv").open()))
    cast=[r for r in events if r["action"]==action][ordinal]
    tick=int(cast["tick"])
    sec=clock(folder)(tick)
    first=max(0,math.floor((sec-.26+shift)*60))
    width,height=360,180
    x,y=690,270
    raw=subprocess.check_output(["ffmpeg","-v","error","-threads","2","-ss",str(first/60),
        "-i",folder/"native.mp4","-frames:v","56","-vf",f"fps=60,crop={width}:{height}:{x}:{y}",
        "-pix_fmt","rgb24","-f","rawvideo","-"])
    n=width*height*3
    picture=Image.new("RGB",(width*4,(height+20)*7))
    pen=ImageDraw.Draw(picture)
    for j,i in enumerate(range(0,56,2)):
        b=raw[i*n:(i+1)*n]
        if len(b)!=n:break
        img=Image.frombytes('RGB',(width,height),b)
        l=(j%4)*width;t=(j//4)*(height+20)
        picture.paste(img,(l,t))
        pen.text((l+7,t+height+2),f"{first+i:4d}  {(first+i)/60:7.3f}s    ({(first+i)/60-sec:+.3f})",fill="white")
    out.parent.mkdir(exist_ok=True,parents=True)
    picture.save(out,quality=88)
    print(action,ordinal,sec,folder)
if __name__=="__main__":
    ap=argparse.ArgumentParser()
    ap.add_argument("folder",type=Path);ap.add_argument("action");ap.add_argument("ordinal",type=int);ap.add_argument("out",type=Path)
    ap.add_argument("--shift",type=float,default=0)
    a=ap.parse_args();extract(a.folder,a.action,a.ordinal,a.out,a.shift)
