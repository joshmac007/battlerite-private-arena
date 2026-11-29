"""Validate the exported runtime skin against the shipped skeleton and motion."""
import math
import struct
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from verify_illaoi_motion import read_model,world_pose,rotate

def check(path,before):
    f=path.open("rb")
    count=lambda:struct.unpack("<i",f.read(4))[0]
    name=lambda:f.read(f.read(1)[0]).decode()
    assert count()==0x31534156
    nb=count();bones=[]
    for _ in range(nb):
        bones.append(name());count();f.read(28)
    verts=tris=0;groups=count();idol=[];names=set();bound=set()
    for _ in range(groups):
        mat=name();names.add(mat);rgb=struct.unpack("<3f",f.read(12));assert all(0<=c<=1 for c in rgb)
        nv=count();assert nv>0;verts+=nv
        for i in range(nv):
            x,y,z,nx,ny,nz,b=struct.unpack("<6fi",f.read(28))
            assert all(math.isfinite(v) for v in (x,y,z,nx,ny,nz)) and 0<=b<nb
            bound.add(bones[b])
            if bones[b]=="Idol":idol.append((x,y,z))
        n=count();assert n>0 and n%3==0;idx=struct.unpack("<"+"i"*n,f.read(4*n));assert min(idx)>=0 and max(idx)<nv;tris+=n//3
    assert {"Hand.L","Hand.R","Head","Idol","Braids","Sash"}.issubset(bound)
    a=read_model(before);b=read_model(path)
    assert a[:3]==b[:3],"Existing motion or skeleton changed"
    cut=f.tell();f.close()
    assert path.read_bytes()[cut:]==before.read_bytes()[len(a[3]):],"Animation streams differ"
    # Check every vertex of the idol at every sampled frame. Rows of the
    # rotation operator allow direct dot products without repeated quaternions.
    min_y=100
    for frames in b[2].values():
        for row in frames:
            origin,rotation=world_pose(row,b[1])[bones.index("Idol")]
            axis=[rotate(rotation,p)[1] for p in [(1,0,0),(0,1,0),(0,0,1)]]
            low=min(x*axis[0]+y*axis[1]+z*axis[2]+origin[1] for x,y,z in idol)
            min_y=min(min_y,low)
    assert min_y>=0,(path,min_y)
    print(f"{nb} bones, {groups} draw groups, {verts:,} vertices, {tris:,} triangles, {path.stat().st_size:,} bytes.")
    print(f"All twelve clip streams are byte-identical. Lowest idol vertex across all sampled animations {min_y:.4f} units.")

if __name__=="__main__":
    check(Path(sys.argv[1]),Path(sys.argv[2]))
