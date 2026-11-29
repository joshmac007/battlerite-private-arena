"""Cut the game-window footage at the corresponding native ability events."""
from pathlib import Path
import bisect
import json
import re
import subprocess
import time
from PIL import Image, ImageDraw, ImageFont

root=Path(__file__).resolve().parent
stage=Path("D:/Vesper Private Training/verification/ability-film")
out=root.parents[1]/"outputs/Vesper - In-game ability highlights.mp4"
scenes=[
    ("bank","Undertone",0,"Mark",0,1.4,1.35,"Undertone + Chime",
     "Plant a tuning fork, sidestep, then bank a shot into the dummy.",[("undertone","M2"),("chime","M1")]),
    ("echo","EchoStep",0,"Backbeat",0,1.0,1.45,"Echo Step, Ring the Echo + Backbeat",
     "Fire from the echo you left behind. With Aftertone, the next dash can be recast to return.",[("echo-step","SPACE"),("ring-the-echo","M1"),("backbeat","SPACE")]),
    ("gate","Tollgate",0,"GateSpent",0,1.25,1.75,"Tollgate + Discord",
     "Set a gate behind the marked dummy. Discord pushes it across the line.",[("tollgate","Q"),("discord","EX M2")]),
    ("support","Hush",0,"CanticleHeal",2,1.15,1.55,"Hush + Canticle",
     "Guard an ally to drop a bell. Canticle picks it up and heals on the return.",[("hush","E"),("canticle","R")]),
    ("support","Sanctuary",0,"BellDrop",1,1.5,1.85,"Sanctuary",
     "Link the two champions before impact. The shared guard absorbs 20 damage.",[("sanctuary","EX E")]),
    ("knell","Chime",0,"KnellRelease",0,1.0,1.8,"Resonance + Death Knell",
     "Build three marks. An interrupted cast keeps them. The next Death Knell takes the last 36 HP.",[("resonance","MARKS"),("death-knell","F")]),
]
fontdir=Path("C:/Windows/Fonts")
font=lambda name,size:ImageFont.truetype(str(fontdir/name),size)
def panel(path,title,description,icons):
    canvas=Image.new("RGB",(1600,144),"#0d2025")
    d=ImageDraw.Draw(canvas)
    d.rectangle((0,0,1600,2),fill="#c4a76b")
    d.text((42,13),"VESPER   /   THE BELLKEEPER",font=font("segoeuib.ttf",17),fill="#a4d9cb")
    d.text((40,39),title,font=font("georgia.ttf",38),fill="#fff4df")
    d.text((42,98),description,font=font("segoeui.ttf",23),fill="#e1e7e5")
    for i,(slug,key) in enumerate(icons):
        x=1600-36-90*(len(icons)-i)
        icon=Image.open(root/"deliver/icons"/(slug+".png")).convert("RGB").resize((75,75),Image.Resampling.LANCZOS)
        canvas.paste(icon,(x,18));d.rectangle((x-1,17,x+75,93),outline="#9f8759",width=1)
        d.text((x+37.5,102),key,anchor="mt",font=font("segoeuib.ttf",16),fill="#efd09b")
    canvas.save(path)

def cue_times(folder):
    for _ in range(180):
        if (folder/"sync.json").is_file() and any(folder.glob("health-check-*/independent-players.txt")): break
        time.sleep(1)
    sync=json.loads((folder/"sync.json").read_text())
    directory=Path(sync["client"])
    assert (directory.parent/"independent-players.txt").is_file()
    orig=sync["samples"]
    assert orig[-1][1]>18
    samples=[s for i,s in enumerate(orig) if not i or s[0]>orig[i-1][0]]
    ticks=[s[0] for s in samples]
    found={}
    for event,tick in re.findall(r"cue=(\w+) actor=200/1 role=local tick=(\d+)",(directory/"art-runtime.txt").read_text()):
        t=int(tick); i=bisect.bisect_left(ticks,t)
        if i==0 or i==len(ticks):continue
        a,b=samples[i-1:i+1]
        sec=a[1]+(t-a[0])*(b[1]-a[1])/(b[0]-a[0])
        found.setdefault(event,[]).append(sec)
    return found

def call(*args):
    subprocess.run(["ffmpeg","-y","-hide_banner","-loglevel","error",*map(str,args)],check=True)

total=0
chapters=[";FFMETADATA1","title=Vesper | In-game ability highlights","comment=Private Battlerite Training | native game-window capture"]
segments=[]
for index,(mode,first,n,last,m,lead,tail,title,body,icons) in enumerate(scenes):
    folder=stage/mode;timeline=cue_times(folder)
    start=max(0,timeline[first][n]-lead)
    frames=round((timeline[last][m]+tail-start)*30)
    png=stage/f"label-{index}.png"; panel(png,title,body,icons)
    dest=stage/f"clip-{index}.mp4"
    call("-ss",f"{start:.6f}","-i",folder/"native.mp4","-loop","1","-framerate","30","-i",png,"-filter_complex_threads","4","-filter_complex",
         "[0:v]crop=1440:680:(iw-1440)/2:ih-680,scale=1600:756:flags=lanczos,setsar=1[game];[1:v]format=yuv420p[bar];[game][bar]vstack=inputs=2,format=yuv420p",
         "-frames:v",frames,"-an","-c:v","libx264","-threads","5","-preset","veryfast","-crf","17",dest)
    segments.append("file '"+dest.as_posix()+"'")
    a,b=round(total*1000/30),round((total+frames)*1000/30)
    chapters+=["[CHAPTER]","TIMEBASE=1/1000",f"START={a}",f"END={b}","title="+title]
    print(title,round(start,2),frames,"frames",flush=True)
    total+=frames
(stage/"clips.txt").write_text("\n".join(segments)+"\n",encoding="utf8")
(stage/"chapters.txt").write_text("\n".join(chapters)+"\n",encoding="utf8")
call("-f","concat","-safe","0","-i",stage/"clips.txt","-f","ffmetadata","-i",stage/"chapters.txt",
     "-map","0:v","-map_metadata","1","-map_chapters","1","-c:v","copy","-movflags","+faststart",out)
print(out,round(total/30,2),"seconds")
