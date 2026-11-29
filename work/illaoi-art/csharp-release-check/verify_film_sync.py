from array import array
import json,math,re,statistics,subprocess,sys
from pathlib import Path
from PIL import Image,ImageChops

film=Path(sys.argv[1])
probe=json.loads(subprocess.check_output(['ffprobe','-v','error','-show_streams','-show_chapters','-of','json',film]))
chapters=probe['chapters']
assert len(chapters)==11
v=next(s for s in probe['streams'] if s['codec_type']=='video')
a=next(s for s in probe['streams'] if s['codec_type']=='audio')
assert int(v['nb_frames'])==744 and v['codec_name']=='h264' and a['codec_name']=='aac'
assert float(v['start_time'])<.002 and float(a['start_time'])<.002 and abs(float(v['duration'])-float(a['duration']))<.015
raw=subprocess.check_output(['ffmpeg','-v','error','-i',film,'-map','0:a:0','-f','s16le','-ac','1','-ar','22050','-'])
samples=array('h');samples.frombytes(raw)
for idx in [9,10]:
    beg=round(float(chapters[idx]['start_time'])*30)/30
    start=round(beg*22050)
    # AAC frame priming and pre-echo are included in this decoded waveform.
    onset=next(i for i in range(0,22050,22) if sum(x*x for x in samples[start+i:start+i+110])/110>22**2)/22050
    size=(160,130) if idx==10 else (660,362)
    rect='160:130:680:300' if idx==10 else '660:362:515:140'
    pix=subprocess.check_output(['ffmpeg','-v','error','-ss',str(beg),'-i',film,'-frames:v','32',
        '-vf','fps=30,crop='+rect,'-pix_fmt','rgb24','-f','rawvideo','-'])
    n=size[0]*size[1]*3
    vals=[]
    for i in range(0,len(pix),n):
        d=pix[i:i+n]
        if idx==10:
            vals.append(sum(r>235 and g>165 and b<85 for r,g,b in zip(d[::3],d[1::3],d[2::3])))
        else:
            img=Image.frombytes('RGB',size,d)
            r,g,b=img.split()
            mask=ImageChops.darker(r.point(lambda x:255 if x>150 else 0),g.point(lambda x:255 if x<60 else 0))
            mask=ImageChops.darker(mask,b.point(lambda x:255 if x<60 else 0)).tobytes()
            lines=[(m.end()-m.start(),(m.end()+m.start())*.5,y) for y in range(6,size[1]-6)
                       for m in re.finditer(b'\xff{22,}',mask[y*size[0]:(y+1)*size[0]])]
            longest=max(l[0] for l in lines)
            band=[l for l in lines if l[0]>=longest-3]
            vals.append(tuple(statistics.median(l[q] for l in band) for q in (1,2)))
    if idx==10:
        vis=next(i for i,p in enumerate(vals) if p>400)/30
    else:
        vis=next(i for i,p in enumerate(vals) if math.dist(vals[1],p)>5)/30
    print(chapters[idx]['tags']['title'],'AAC onset',round(onset,4),'visual frame',round(vis,4),'delta',round(onset-vis,4))
    assert abs(onset-vis)<.045
print('PASS',v['nb_frames'],'frames',v['duration'],'video',a['duration'],'audio',len(chapters),'chapters')
