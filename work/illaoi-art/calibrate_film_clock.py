"""Measure native HUD cast flashes or the defender's red bar directly from encoded pixels."""
import argparse
import bisect
import csv
import itertools
import json
import math
import re
import statistics
import subprocess
from pathlib import Path
from PIL import Image,ImageChops
from film_clock import interp

def frames(folder,start,count,filter,hz=30):
    return subprocess.check_output(['ffmpeg','-v','error','-threads','3','-ss',f'{start:.6f}','-i',folder/'native.mp4',
        '-frames:v',str(count),'-vf',f'fps={hz},'+filter,'-pix_fmt','rgb24','-f','rawvideo','-'])

def measurements(folder,defender):
    sync=json.loads((folder/'sync.json').read_text())
    client=Path(sync['client'])
    samples=sorted(dict(sync['samples']).items())
    with (client/'illaoi-events.csv').open() as f:
        events=[r for r in csv.DictReader(f) if r['actor']=='200']
    size=subprocess.check_output(['ffprobe','-v','error','-select_streams','v:0','-show_entries','stream=width,height',
        '-of','csv=p=0',folder/'native.mp4'],text=True).strip()
    if size!='1720,720':
        raise ValueError(f'Expected the 1720×720 calibration capture. Found {size}.')
    if defender:
        anchors=[]
        for r in events:
            if r['action']!='BreakerStep': continue
            tick=int(r['tick']);estimated=interp(samples,tick)
            # Snap the beginning of the decode window to an actual movie frame.
            hz=60
            start=max(0,math.floor((estimated-.25)*hz)/hz)
            width,height=600,344
            raw=frames(folder,start,64,f'crop={width}:{height}:(iw-ow)/2:(ih-oh)/2',hz)
            n=width*height*3
            points=[]
            for i in range(0,len(raw),n):
                img=Image.frombytes('RGB',(width,height),raw[i:i+n])
                red,g,b=img.split()
                mask=ImageChops.darker(red.point(lambda x:255 if x>=150 else 0),g.point(lambda x:255 if x<=60 else 0))
                mask=ImageChops.darker(mask,b.point(lambda x:255 if x<=60 else 0)).tobytes()
                runs=[(m.end()-m.start(),(m.end()+m.start())/2,y)
                    for y in range(20,height-8) for m in re.finditer(b'\xff{18,}',mask[y*width:(y+1)*width])
                    if m.start()>12 and m.end()<width-12]
                if not runs: points.append(None);continue
                longest=max(x[0] for x in runs)
                band=[x for x in runs if x[0]>=longest-4]
                points.append(tuple(statistics.median(x[k] for x in band) for k in (1,2)))
            first=points[3];last=points[-4]
            if first is None or last is None or math.dist(first,last)<65: raise ValueError((r,first,last))
            dx,dy=last[0]-first[0],last[1]-first[1]
            frac=[None if p is None else ((p[0]-first[0])*dx+(p[1]-first[1])*dy)/(dx*dx+dy*dy) for p in points]
            travel=min(.18,int(r['duration'])*.1*.048)
            # Each new intermediate position marks the first frame displaying
            # that pose. Repeat frames add no independent timing information.
            intermediate=[(i,f) for i,f in enumerate(frac) if f is not None and .05<f<.95 and (i==0 or frac[i-1]!=f)]
            if len(intermediate)<2: raise ValueError(f'Insufficient decoded dash poses: {intermediate}')
            modeled=statistics.median(start+i/hz-f*travel for i,f in intermediate)
            takeoff=next(i for i,f in enumerate(frac) if f is not None and f>.015)
            onset=start+takeoff/hz
            detail={'firstVisibleMotion':onset,'linearFit':modeled,
                    'transit':[[round(start+i/hz,4),round(f,3)] for i,f in intermediate]}
            if int(r['flags'])>0:
                # The hit voice is deliberately delayed to the amber target
                # flash. Measure it independently from the moving enemy bar.
                delay=float(re.search(rf'step audio tick={tick} delay=([\d.eE+-]+)',(client/'art-runtime.txt').read_text()).group(1))
                area=90*70*3
                pixels=frames(folder,start,64,'crop=90:70:825:305',hz)
                counts=[sum(r>235 and g>165 and b<85 for r,g,b in zip(pixels[i:i+area:3],pixels[i+1:i+area:3],pixels[i+2:i+area:3]))
                        for i in range(0,len(pixels),area)]
                firstGold=next(i for i,c in enumerate(counts) if c>300)
                if firstGold==0 or counts[firstGold-1]>40: raise ValueError('Ambiguous amber onset')
                contact=start+firstGold/hz;onset=contact-delay
                detail.update(amberFirstFrame=contact,amberPixelsBefore=counts[firstGold-1],
                              amberPixelsAt=counts[firstGold],runtimeDelay=delay)
            anchors.append(dict(tick=tick,action='BreakerStep',seconds=onset,rawClock=estimated,
                evidence=detail))
    else:
        # Native private HUD button edges flash from ~197 to ~240 green on
        # the exact frame that handles a cast. The seven slots are 76px apart.
        raw=frames(folder,0,10000,'crop=530:6:595:627')
        n=530*6*3
        slots=[('IdolStrike',),('SpiritLine','SoulClaim'),('BreakerStep',),('IdolCall',),('StoneBrace','DeepBrace'),('Undertow',),('IdolsWake',)]
        anchors=[]
        for slot,actions in enumerate(slots):
            green=[raw[i*n+(530*4+33+slot*76)*3+1] for i in range(len(raw)//n)]
            ons=[g[0][0] for bright,items in itertools.groupby(enumerate(green),lambda p:p[1]>220)
                 for g in [list(items)] if bright and len(g)>=3]
            casts=[r for r in events if r['action'] in actions and samples[0][0]<=int(r['tick'])<=samples[-1][0]]
            if len(casts)!=len(ons): raise ValueError((actions,ons,[c['tick'] for c in casts]))
            for r,frame in zip(casts,ons):
                tick=int(r['tick'])
                anchors.append(dict(tick=tick,action=r['action'],seconds=frame/30,rawClock=interp(samples,tick),
                    evidence={'firstBrightFrame':frame,'greenBefore':green[frame-1],'greenAt':green[frame]}))
    anchors.sort(key=lambda a:a['tick'])
    path=folder/'film-clock.json'
    path.write_text(json.dumps({'source':'native.mp4','analysisFps':60 if defender else 30,'method':'defender travel' if defender else 'caster HUD transitions',
        'anchors':anchors},indent=2))
    print(path)
    for r in anchors:
        print(f"{r['action']:14s} {r['tick']:4d}   {r['seconds']:.4f}s  residual {r['seconds']-r['rawClock']:+.4f}s  {r['evidence']}")

if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('source',type=Path);ap.add_argument('--defender',action='store_true')
    args=ap.parse_args();measurements(args.source,args.defender)
