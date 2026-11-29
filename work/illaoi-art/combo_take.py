"""Export the uninterrupted native combo and a half-speed replay of its opening."""
import bisect
import csv
import json
import subprocess
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

folder,output=map(Path,sys.argv[1:])
sync=json.loads((folder/'sync.json').read_text())
client=Path(sync['client'])
assert (client.parent/'independent-players.txt').is_file()
with (client/'illaoi-events.csv').open() as stream:
    events=list(csv.DictReader(stream))
samples=sync['samples']
ticks=[s[0] for s in samples]
def stamp(tick):
    i=bisect.bisect_left(ticks,tick)
    assert 0<i<len(ticks),tick
    a,b=samples[i-1:i+1]
    return a[1]+(tick-a[0])*(b[1]-a[1])/(b[0]-a[0])
def cue(name,last=False):
    matches=[int(row['tick']) for row in events if row['actor']=='200' and row['action']==name]
    return stamp(matches[-1 if last else 0])
def ff(*args):
    subprocess.run(['ffmpeg','-hide_banner','-loglevel','error','-nostdin','-y',*map(str,args)],check=True)
def font(file,size):
    return ImageFont.truetype('C:/Windows/Fonts/'+file,size)
def panel(name,keys,note,filename):
    im=Image.new('RGB',(1440,112),'#102329')
    d=ImageDraw.Draw(im)
    d.line((0,1,1440,1),fill='#c5aa76',width=3)
    d.text((28,13),name,font=font('segoeuib.ttf',18),fill='#83dcca')
    d.text((28,43),keys,font=font('georgia.ttf',34),fill='#fff2d6')
    d.text((615,49),note,font=font('segoeui.ttf',21),fill='#e0ece7')
    im.save(filename)

start=stamp(int((client.parent/'walk-start.txt').read_text()))-.35
clips=[
    (start,stamp(int((client.parent/'walk-start.txt').read_text())+204),1,
     'PRIVATE BATTLERITE   /   REAL TIME','Idol combo into brace','Q and Space are queued before the previous strike lands.'),
    (cue('IdolStrike')-.24,cue('TentacleSlam')+.5,2,
     'OPENING REPLAY   /   HALF SPEED','M1  /  Q  /  Space','Watch the idol release, the step through Vesper, then the wall.'),
]
paths=[]
for i,(begin,end,stretch,label,title,note) in enumerate(clips):
    image=folder/f'flow-panel-{i}.png'
    panel(label,title,note,image)
    path=folder/f'flow-cut-{i}.mp4'
    crop='crop=iw*.57:ih*.68:(iw-ow)*.60:(ih-oh)*.46,'
    filters=(f'[0:v]{crop}setpts={stretch}*(PTS-STARTPTS),fps=30,scale=1440:698:force_original_aspect_ratio=decrease:flags=lanczos,'
             'pad=1440:698:(ow-iw)/2:(oh-ih)/2,setsar=1[g];[g][1:v]vstack,format=yuv420p[v];'
             f'[2:a]atempo={1/stretch},apad[a]')
    ff('-ss',begin,'-t',end-begin,'-i',folder/'native.mp4','-loop',1,'-i',image,
       '-ss',begin,'-t',end-begin,'-i',folder/'kit-sounds.wav','-filter_complex_threads',4,
       '-filter_complex',filters,'-map','[v]','-map','[a]','-t',(end-begin)*stretch,
       '-c:v','libx264','-threads',4,'-crf',16,'-preset','veryfast','-c:a','aac','-b:a','128k',path)
    paths.append(path)
manifest=folder/'flow-edits.txt'
manifest.write_text(''.join("file '"+p.resolve().as_posix()+"'\n" for p in paths))
ff('-f','concat','-safe',0,'-i',manifest,'-map','0:v','-map','0:a','-c','copy','-movflags','+faststart',output)
ff('-xerror','-i',output,'-f','null','-')
