"""Edit live duel footage against the spell cues observed by the native client."""
import bisect
import csv
import json
import subprocess
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

folder=Path(sys.argv[1]).resolve()
base=Path(__file__).resolve().parent
out=base.parents[1]/"outputs"
assets=base.parent/"native-retail/qa-client/VesperArt/illaoi"
sync=json.loads((folder/"sync.json").read_text())
client=Path(sync["client"])
assert (client.parent/"independent-players.txt").is_file()
samples=sync["samples"];ticks=[row[0] for row in samples]
with (client/"illaoi-events.csv").open() as f: events=list(csv.DictReader(f))
def pts(kind,n=0):
    matches=[r for r in events if r["actor"]=="200" and r["action"]==kind]
    tick=int(matches[n]["tick"]); i=bisect.bisect_left(ticks,tick)
    assert 0<i<len(samples),(kind,tick)
    a,b=samples[i-1:i+1]
    return a[1]+(tick-a[0])*(b[1]-a[1])/(b[0]-a[0])
def ff(*args):
    subprocess.run(["ffmpeg","-nostdin","-y","-hide_banner","-loglevel","error",*map(str,args)],check=True)
def font(name,size):
    return ImageFont.truetype("C:/Windows/Fonts/"+name,size)
def bar(title,description,icon,path):
    panel=Image.new("RGB",(1600,146),"#111f25")
    d=ImageDraw.Draw(panel)
    d.rectangle((0,0,1599,2),fill="#b6945b")
    i=Image.open(assets/(icon+".png")).convert("RGB").resize((96,96),Image.Resampling.LANCZOS)
    panel.paste(i,(32,26));d.rectangle((31,25,128,122),outline="#c3a777")
    d.text((152,16),"ILLAOI  vs  VESPER",font=font("segoeuib.ttf",16),fill="#82d9c2")
    d.text((151,40),title,font=font("georgia.ttf",37),fill="#fff3db")
    d.text((152,99),description,font=font("segoeui.ttf",23),fill="#e4e8e8")
    panel.save(path)

parts=[
    ("Idol Strike into Call and Response","Illaoi swings the idol. Vesper takes the first slam, then walks clear of the wall tentacle.",
     pts("IdolStrike")-.85,pts("TentacleSlam")+1.10,"idol-strike"),
    ("Standing at the crossing","The idol deals 12. Six-tenths of a second later the tentacle deals another 24.",
     pts("IdolCall",3)-.95,pts("TentacleSlam",3)+1.25,"call-and-response"),
    ("A dash into the second lane","Echo Step clears the idol, but Vesper lands in the tentacle's path.",
     pts("IdolCall",1)-.95,pts("TentacleSlam",1)+1.25,"call-and-response"),
    ("A dash across both lanes","This time Vesper dashes across the line of attack and avoids both hits.",
     pts("IdolCall",2)-.95,pts("TentacleSlam",2)+1.25,"call-and-response"),
    ("Reading the cast","Vesper starts walking after the warning appears. Both attacks miss and Echo Step stays ready.",
     pts("IdolCall",4)-.95,pts("TentacleSlam",4)+1.25,"call-and-response"),
    ("The finishing swing","Both clients register the same result. Illaoi wins with 182 health.",
     pts("DuelWon")-2.15,min(33.95,pts("DuelWon")+1.4),"idol-strike"),
]
ref=folder/"native.mp4"; manifest=[]; chapters=[";FFMETADATA1","title=Illaoi vs Vesper | Private Battlerite"]
cursor=0
for i,(title,desc,start,end,icon) in enumerate(parts):
    img=folder/f"caption{i}.png"; bar(title,desc,icon,img)
    clip=folder/f"scene{i}.mp4"; start=max(0,start); frames=round((end-start)*30)
    ff("-ss",f"{start:.4f}","-i",ref,"-loop","1","-framerate","30","-i",img,"-filter_complex_threads","4",
       "-filter_complex","[0:v]crop=1432:675:(iw-1432)/2:ih-675,scale=1600:754:flags=lanczos,setsar=1[g];[1:v]format=yuv420p[p];[g][p]vstack=inputs=2,format=yuv420p",
       "-frames:v",frames,"-an","-c:v","libx264","-threads","5","-preset","veryfast","-crf","17",clip)
    manifest.append("file '"+clip.as_posix()+"'")
    chapters+=["[CHAPTER]","TIMEBASE=1/1000",f"START={round(cursor*1000/30)}",f"END={round((cursor+frames)*1000/30)}","title="+title]
    cursor+=frames
(folder/"scenes.txt").write_text("\n".join(manifest)+"\n")
(folder/"chapters.txt").write_text("\n".join(chapters)+"\n")
dest=out/"Illaoi vs Vesper - Native duel highlights.mp4"
ff("-f","concat","-safe","0","-i",folder/"scenes.txt","-f","ffmetadata","-i",folder/"chapters.txt",
   "-map","0:v","-map_chapters","1","-map_metadata","1","-c:v","copy","-movflags","+faststart",dest)
ff("-ss",str(pts("IdolCall",3)+.31),"-i",ref,"-frames:v","1",out/"Illaoi - Call and Response in Battlerite.png")
ff("-xerror","-i",dest,"-map","0:v:0","-f","null","-")
print(dest,round(cursor/30,2),"seconds",flush=True)
