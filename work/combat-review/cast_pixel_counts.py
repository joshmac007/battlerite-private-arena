import argparse,csv,json,math,re,statistics,subprocess,sys
from pathlib import Path
from PIL import Image, ImageChops
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"illaoi-art"))
from film_clock import clock

def luma_mask(raw, threshold):
    return raw.point(lambda v:255 if threshold(v) else 0)

def batch(folder,action,ordinal,shift):
    sync=json.loads((folder/'sync.json').read_text());client=Path(sync['client'])
    events=list(csv.DictReader((client/'illaoi-events.csv').open()))
    tick=int([e for e in events if e['action']==action][ordinal]['tick'])
    estimated=clock(folder)(tick)
    first=math.floor((estimated-.28+shift)*60);nframes=64
    rw,rh=360,180
    def frames(crop):
        return subprocess.check_output(['ffmpeg','-v','error','-threads','2','-ss',str(first/60),'-i',folder/'native.mp4','-frames:v',str(nframes),'-vf','fps=60,'+crop,'-pix_fmt','rgb24','-f','rawvideo','-'])
    raw=frames(f'crop={rw}:{rh}:690:270')
    slot=0 if action=='IdolStrike' else 1
    hud=frames(f'crop=2:2:{628+slot*76}:630')
    records=[]
    reference=None
    for i in range(nframes):
        raster=raw[i*rw*rh*3:(i+1)*rw*rh*3]
        if not raster:break
        im=Image.frombytes('RGB',(rw,rh),raster)
        pose=im.crop((195,23,303,106))
        if reference is None: reference=pose
        difference=ImageChops.difference(reference,pose).convert('L')
        changed=sum(difference.histogram()[44:])
        r,g,b=im.split()
        mag=ImageChops.darker(luma_mask(r,lambda v:v>162),luma_mask(ImageChops.subtract(b,g),lambda v:v>30))
        mag=ImageChops.darker(mag,luma_mask(b,lambda v:v>172))
        # Bar lengths are read from flat HUD health-red pixels in the top of the arena crop.
        blood=ImageChops.darker(luma_mask(r,lambda v:v>=152),luma_mask(g,lambda v:v<=60))
        blood=ImageChops.darker(blood,luma_mask(b,lambda v:v<=60)).tobytes()
        runs=[m.end()-m.start() for y in range(12,74) for m in re.finditer(b'\xff{4,}',blood[y*rw:(y+1)*rw])]
        green=hud[i*12+7]
        records.append((first+i,green,max(runs) if runs else 0,mag.histogram()[255],changed))
    print('capture',folder,'action',action,'event',tick,'nominal',round(estimated,3))
    print('frame  HUDgreen  redHPsize   purple   / same-frame run')
    last=None
    for frame,green,blood,mag,changed in records:
        sig=(green>220,blood,mag//15,changed//100)
        if sig==last:continue
        print(f'{frame:5d} {green:5d} {blood:5d} {mag:6d} {changed:6d}')
        last=sig

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('folder',type=Path);p.add_argument('action');p.add_argument('ordinal',type=int);p.add_argument('--shift',type=float,default=0.)
    a=p.parse_args();batch(a.folder,a.action,a.ordinal,a.shift)
