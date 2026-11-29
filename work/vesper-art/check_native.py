"""Independently read the private asset exactly as the Unity reader consumes it."""
from pathlib import Path
import io, math, struct, zipfile
base=Path(__file__).resolve().parent
data=(base / "deliver/VesperArt.bin").read_bytes()
assert data==(base.parent / "native-retail/qa-client/VesperArt/VesperArt.bin").read_bytes()
with zipfile.ZipFile(base.parent.parent / "outputs/Vesper - Bellkeeper Art Pack.zip") as pack:
    assert data==pack.read("VesperArt.bin")
f=io.BytesIO(data)
def read(fmt):
    s=struct.Struct("<"+fmt)
    return s.unpack(f.read(s.size))
def integer():
    return read("i")[0]
def name():
    size=0
    for shift in range(0,35,7):
        v=read("B")[0]
        size|=(v&127)<<shift
        if v<128: break
    return f.read(size).decode()
def transform():
    p=read("7f")
    assert all(map(math.isfinite,p)) and abs(sum(x*x for x in p[3:])-1)<1e-4
    return p
assert integer()==0x31534156 and integer()==20
bones=[]
for i in range(20):
    bones.append(name())
    assert -1<=integer()<i
    transform()
assert len(set(bones))==20
assert integer()==15
total=0
for _ in range(15):
    mat=name()
    assert all(0<=c<=1 for c in read("3f"))
    n=integer()
    for i in range(n):
        v=read("6fi")
        assert all(map(math.isfinite,v)) and 0<=v[6]<20
    count=integer()
    tris=read(str(count)+"i")
    assert min(tris)>=0 and max(tris)<n and count%3==0
    total+=count//3
assert integer()==13
clips=set()
for _ in range(13):
    clip=name()
    clips.add(clip)
    fps,frames=read("fi")
    assert fps==30 and frames>=2
    poses=[[transform() for _ in bones] for j in range(frames)]
    assert any(sum((u-v)**2 for u,v in zip(a,b))>.00001 for pose in poses[1:] for a,b in zip(poses[0],pose))
assert len(clips)==13 and f.read()==b""
print("Private binary, released ZIP and installed art match. Verified 20 bones, 15 materials,",total,"triangles and 13 animated clips.")
