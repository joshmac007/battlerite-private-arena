import bisect
import csv
import json
from pathlib import Path
import subprocess
import sys
from PIL import Image, ImageDraw

folder=Path(sys.argv[1])
target=Path(sys.argv[2])
sync=json.loads((folder/'sync.json').read_text(encoding='utf-8-sig'))
samples=sync['samples']
ticks=[s[0] for s in samples]
with (Path(sync['client'])/'illaoi-events.csv').open() as file:
    events=list(csv.DictReader(file))
branches=[('IdolCall',()),('BreakerStep',('hit',)),('BreakerStep',('miss',)),('SpiritAnchor',()),('SpiritSpent',()),('IdolsWake',())]
for action,condition in branches:
    dense=len(sys.argv)>3 and sys.argv[3]=='dash'
    if dense and action!='BreakerStep': continue
    seq=[e for e in events if e['action']==action and e['actor']=='200' and ticks[0]<=int(e['tick'])<ticks[-1]]
    if condition: seq=[e for e in seq if (int(e['flags'])>0)==(condition[0]=='hit')]
    if not seq: continue
    tick=int(seq[0]['tick'])
    i=max(1,bisect.bisect_left(ticks,tick))
    a,b=samples[i-1:i+1]
    center=a[1]+(tick-a[0])*(b[1]-a[1])/(b[0]-a[0])
    if (folder/'film-clock.json').is_file():
        sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
        from film_clock import clock
        center=clock(folder)(tick)
    start=max(0,center-.10)
    frames=list(range(3,15)) if dense else [0,3,6,9,12,15,18,21,25,30,35,40]
    select='+'.join(f'eq(n\\,{n})' for n in frames)
    vw,vh=350,205
    cmd=['ffmpeg','-hide_banner','-loglevel','error','-ss',str(start),'-i',str(folder/'native.mp4'),
        '-vf',f'fps=30,select={select},crop=iw*.34:ih*.48:(iw-ow)*.53:(ih-oh)*.48,scale={vw}:{vh}',
        '-fps_mode','vfr','-frames:v',str(len(frames)),'-pix_fmt','rgb24','-f','rawvideo','-']
    raw=subprocess.run(cmd,check=True,stdout=subprocess.PIPE).stdout
    size=vw*vh*3
    sheet=Image.new('RGB',(vw*4,(vh+18)*3))
    draw=ImageDraw.Draw(sheet)
    for j,frame in enumerate(frames):
        buf=raw[j*size:(j+1)*size]
        if len(buf)<size: break
        x=vw*(j%4); y=(vh+18)*(j//4)
        sheet.paste(Image.frombytes('RGB',(vw,vh),buf),(x,y))
        draw.text((x+4,y+vh+2),f'{action} {frame/30-.10:+.2f}s')
    suffix='-'+condition[0] if condition else ''
    target.mkdir(exist_ok=True,parents=True)
    sheet.save(target/(action+suffix+'.jpg'),quality=87)
