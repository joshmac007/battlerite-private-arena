"""Build synchronized review contact sheets from the actual recorded client window."""
import argparse,bisect,csv,io,json,subprocess
from pathlib import Path
from PIL import Image,ImageDraw
def render(folder,kind,output):
    meta=json.loads((folder/'sync.json').read_text());samples=meta['samples'];st=[x[0] for x in samples]
    events=list(csv.DictReader((Path(meta['client'])/'illaoi-events.csv').open()))
    actor=[(r['action'],int(r['tick'])) for r in events if r['actor']=='200']
    def cue(name):return next(v for k,v in actor if k==name)
    if kind=='flow':
        moments=[('M1',cue('IdolStrike')+d) for d in (0,4,8,11)]
        moments += [('Q / Space',cue('IdolSlam')+d) for d in (-2,1,4,7)]
    else:
        t=cue('SpiritAnchor');end=next((v for k,v in actor if v>t and k in ('SpiritSpent','SpiritAnchor')),t+120)
        moments=[('Exposed spirit',round(t+(end-t)*u)) for u in (.05,.18,.3,.42,.53,.68,.81,.95)]
    width,height=460,220
    out=Image.new('RGB',(2*width,4*(height+20)),'#192632');draw=ImageDraw.Draw(out)
    for j,(name,tick) in enumerate(moments):
        i=bisect.bisect_left(st,tick)
        if i<=0 or i>=len(st):continue
        a,b=samples[i-1:i+1];pts=a[1]+(tick-a[0])*(b[1]-a[1])/(b[0]-a[0])
        frame=Image.open(io.BytesIO(subprocess.check_output(['ffmpeg','-v','error','-nostdin','-ss',str(pts),'-i',str(folder/'native.mp4'),'-frames:v','1','-f','image2pipe','-c:v','png','pipe:1']))).convert('RGB')
        cx,cy=frame.width//2,frame.height//2
        frame=frame.crop((cx-width//2,cy-height//2,cx+width//2,cy+height//2))
        x=(j%2)*width;y=(j//2)*(height+20);out.paste(frame,(x,y))
        draw.text((x+7,y+height+2),f'{name} | {pts:.3f} s | tick {tick}',fill='white')
    out.save(output,quality=95)
if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('folder',type=Path);parser.add_argument('kind',choices=['flow','spirit']);parser.add_argument('output',type=Path)
    args=parser.parse_args();render(args.folder,args.kind,args.output)
