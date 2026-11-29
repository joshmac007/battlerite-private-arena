"""Orthographic comparison of the actual CPU-generated meshes and ramp colors."""
from pathlib import Path
import math,struct
from PIL import Image,ImageDraw

root=Path(__file__).parent
def dot(a,b):
    return sum(x*y for x,y in zip(a,b))
def norm(v):
    s=math.sqrt(dot(v,v))
    return tuple(x/s for x in v)
def cross(a,b):
    return a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]
def sub(a,b): return tuple(x-y for x,y in zip(a,b))
def mesh(name,heading,size):
    buf=(root/f'tide-{name}.bin').read_bytes();n,k=struct.unpack_from('<ii',buf)
    positions=list(struct.iter_unpack('<3f',buf[8:8+n*12]))
    colors=list(struct.iter_unpack('<3f',buf[8+n*12:8+n*24]))
    tris=list(struct.iter_unpack('<3i',buf[8+n*24:]))
    eye=norm(heading);right=norm(cross((0,1,0),eye));up=cross(eye,right)
    projected=[(dot(p,right),-dot(p,up),dot(p,eye)) for p in positions]
    x,y,z=zip(*projected)
    w,h=size;scale=min((w-32)/(max(x)-min(x)),(h-32)/(max(y)-min(y)))
    cx=(min(x)+max(x))/2;cy=(min(y)+max(y))/2
    out=Image.new('RGB',(w,h),'#403f39');d=ImageDraw.Draw(out)
    for tri in sorted(tris,key=lambda f:sum(projected[i][2] for i in f)):
        a,b,c=[positions[i] for i in tri]
        if dot(cross(sub(b,a),sub(c,a)),eye)<0: continue
        rgb=tuple(round(255*min(1.0,sum(colors[i][ch] for i in tri)/3*1.32)**.77) for ch in range(3))
        d.polygon([((projected[i][0]-cx)*scale+w/2,(projected[i][1]-cy)*scale+h/2) for i in tri],fill=rgb)
    return out
items=[('before',(2,.65,-2.6)),('wind',(2,.65,-2.6)),('flat',(2.4,2,2.5)),('front',(1,1.5,-2.6)),('omni',(1,1.5,-2.6))]
out=Image.new('RGB',(1000,255),'#20262a');d=ImageDraw.Draw(out)
for j,(name,heading) in enumerate(items):
    p=mesh(name,heading,(400,442)).resize((200,221),Image.Resampling.LANCZOS)
    out.paste(p,(j*200,0));d.text((j*200+6,228),name,fill='white')
out.save(root/'tide-shell-study.jpg',quality=93)
