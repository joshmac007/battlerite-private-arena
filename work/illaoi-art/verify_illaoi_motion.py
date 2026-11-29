"""Check sampled Battlerite poses in the exported model, independently of Blender."""
import argparse
import io
import math
import struct
from pathlib import Path

EXPECTED={"Idle","Run","Idol Strike","Call and Response","Spirit Line","Soul Claim","Breaker Step",
          "Stone Brace","Deep Brace","Brace Counter","Undertow","Idol's Wake"}


NEW_CLIPS={"Slam Recovery","Spirit Haul","Harsh Lesson Hit","Harsh Lesson Miss"}


def read_model(path):
    stream=io.BytesIO(path.read_bytes())
    def read(fmt):
        return struct.unpack("<"+fmt,stream.read(struct.calcsize("<"+fmt)))
    def count():
        return read("i")[0]
    def name():
        return stream.read(read("B")[0]).decode()
    assert count()==0x31534156
    parents=[]
    names=[]
    for i in range(count()):
        names.append(name());parents.append(count());read("7f")
        assert -1<=parents[i]<i
    for _ in range(count()):
        name();read("3f")
        stream.seek(28*count(),1)
        stream.seek(4*count(),1)
    cut=stream.tell()
    clips={}
    for _ in range(count()):
        clip=name()
        fps,length=read("fi")
        assert fps==30 and length>=2
        frames=[]
        for _ in range(length):
            row=[]
            for bone in parents:
                values=read("7f")
                p,q=values[:3],values[3:]
                assert all(math.isfinite(v) for v in values)
                assert abs(sum(v*v for v in q)-1)<.00001
                row.append((p,q))
            frames.append(row)
        clips[clip]=frames
    assert not stream.read() and set(clips) in (EXPECTED,EXPECTED|NEW_CLIPS)
    return names,parents,clips,stream.getvalue()[:cut]


def mul(a,b):
    x,y,z,w=a;u,v,s,t=b
    return (w*u+x*t+y*s-z*v,w*v-x*s+y*t+z*u,w*s+x*v-y*u+z*t,w*t-x*u-y*v-z*s)


def rotate(q,p):
    return mul(mul(q,(*p,0)),(-q[0],-q[1],-q[2],q[3]))[:3]


def world_pose(frame,parents):
    out=[]
    for (p,q),parent in zip(frame,parents):
        if parent<0:
            out.append((p,q))
        else:
            shift,spin=out[parent]
            out.append((tuple(x+y for x,y in zip(shift,rotate(spin,p))),mul(spin,q)))
    return out


def angle(a,b):
    dot=abs(sum(x*y for x,y in zip(a,b)))/math.sqrt(sum(x*x for x in a)*sum(y*y for y in b))
    return 2*math.degrees(math.acos(min(1.,dot)))


def idol_vertices(prefix,idol_index):
    stream=io.BytesIO(prefix)
    def count():
        return struct.unpack("<i",stream.read(4))[0]
    def skip_name():
        stream.seek(stream.read(1)[0],1)
    count()
    for _ in range(count()):
        skip_name()
        stream.seek(32,1)
    points=set()
    for _ in range(count()):
        skip_name()
        stream.seek(12,1)
        for _ in range(count()):
            x,y,z,_,_,_,bone=struct.unpack("<6fi",stream.read(28))
            if bone==idol_index:
                points.add((x,y,z))
        stream.seek(4*count(),1)
    assert points
    return points


def inspect(path,reference):
    names,parents,clips,prefix=read_model(path)
    idol=names.index("Idol")
    vertices=idol_vertices(prefix,idol)
    if reference:
        old=read_model(reference)
        assert prefix==old[3],"Rig or mesh changed in a motion-only revision"
        if "Spirit Haul" in old[2]:
            for name in set(clips)-{"Idol Strike","Spirit Line","Soul Claim"}:
                assert clips[name]==old[2][name],name+" changed outside the authored revision"
    for clip,frames in clips.items():
        assert all(f[names.index("Root")]==frames[0][names.index("Root")] for f in frames)
        if clip in ("Idle","Run"):
            assert frames[0]==frames[-1],clip+" has a loop seam"
            left=[angle(b[1],a[1]) for a,b in zip(frames[-2],frames[-1])]
            right=[angle(b[1],a[1]) for a,b in zip(frames[0],frames[1])]
            assert max(abs(a-b) for a,b in zip(left,right))<5,clip+" discontinuous loop velocity"
        worlds=[world_pose(f,parents) for f in frames]
        clearance=float("inf")
        for row in worlds:
            origin,rotation=row[idol]
            a,b,c=(rotate(rotation,v)[1] for v in ((1,0,0),(0,1,0),(0,0,1)))
            clearance=min(clearance,min(a*x+b*y+c*z for x,y,z in vertices)+origin[1])
        assert clearance>=0,(clip,"idol crosses the arena floor",clearance)
        foot_heights=[tuple(f[names.index("Foot."+side)][0][1] for side in ("L","R")) for f in worlds]
        minfoot=min(x for pair in foot_heights for x in pair)
        assert minfoot>.151,(clip,"floor penetration",minfoot)
        if clip=="Run":
            for held,raised in foot_heights:
                assert abs(min(held,raised)-.16)<.003
            assert max(y for _,y in foot_heights)>.30
        if clip not in ("Run","Idle"):
            secondary=["Sash","Braids","Idol","Hand.R","Hand.L"]
            assert all(max(angle(frames[0][names.index(n)][1],f[names.index(n)][1]) for f in frames)>.4 for n in secondary)
        maxstep=max(angle(a[1],b[1]) for prior,later in zip(frames,frames[1:]) for a,b in zip(prior,later))
        assert maxstep<69,(clip,"excess single-tick rotation",maxstep)
        print(f"{clip:18} {len(frames):>2} samples    min ankle {minfoot:.3f}    idol clearance {clearance:.3f}    max angular step {maxstep:.1f} deg")
    # Track actual distal material points at the host's primary contact/release ticks.
    beats={"Idol Strike":[(8,"Idol")],"Call and Response":[(12,"Idol"),(30,"Hand.L")],
           "Spirit Line":[(6,"Hand.L")],"Soul Claim":[(6,"Hand.L")],"Breaker Step":[(3,"Chest")],
           "Brace Counter":[(6,"Idol")],"Undertow":[(15,"Hand.L")],"Idol's Wake":[(15,"Idol"),(33,"Idol")]}
    if "Spirit Haul" in clips:
        beats["Idol Strike"]=[(10,"Idol")]
        beats["Spirit Line"]=[(9,"Hand.L")]
        beats["Soul Claim"]=[(11,"Hand.L")]
        beats["Call and Response"]=[(12,"Idol")]
        beats["Idol's Wake"]=[(15,"Idol")]
        beats["Harsh Lesson Hit"]=[(3,"Idol")]
        def point(clip,tick,bone):
            return world_pose(clips[clip][tick],parents)[names.index(bone)][0]
        q="Call and Response"
        assert point(q,8,"Idol")[1]-point(q,8,"Head")[1]>.45
        assert math.dist(point(q,12,"Idol"),point("Slam Recovery",0,"Idol"))<.045
        assert math.dist(point("Spirit Line",9,"Hand.L"),point("Spirit Haul",0,"Hand.L"))<.025
        for throw,release in (("Spirit Line",9),("Soul Claim",11)):
            # The arm signals the windup early, remains drawn back, and only
            # fully extends when the native projectile begins moving.
            hand=lambda k:point(throw,k,"Hand.L")
            assert math.dist(hand(0),hand(2))>.16
            assert hand(release)[2]-hand(release-3)[2]>.4
            assert hand(release)[2]>.82 and math.dist(hand(release),hand(release-1))>.12
        idol_at=lambda k:point("Idol Strike",k,"Idol")
        assert idol_at(10)[0]-idol_at(12)[0]>.30,"Idol did not follow through after impact"
        assert math.dist(idol_at(15),idol_at(0))<math.dist(idol_at(12),idol_at(0))*.60,"Idol is still committed at repeat"
        retreat=point("Spirit Haul",2,"Hand.L")[2]-point("Spirit Haul",10,"Hand.L")[2]
        assert retreat>.80 and point("Spirit Haul",10,"Head")[2]<-.085
        hit=point("Harsh Lesson Hit",6,"Idol")
        miss=point("Harsh Lesson Miss",6,"Idol")
        assert miss[0]-hit[0]>.75 and miss[1]-hit[1]>.8
        wake="Idol's Wake"
        for side in ("L","R"):
            bone="Foot."+side
            assert point(wake,10,bone)[1]-point(wake,3,bone)[1]>.75
            assert all(abs(point(wake,t,bone)[1]-.16)<.002 for t in range(15,len(clips[wake])))
        assert point(wake,33,"Chest")[1]-point(wake,17,"Chest")[1]>.10
        print(f"  Hook retracts {retreat:.3f}u. Both feet remain planted from Wake landing through recovery.")
    for name,events in beats.items():
        poses=[world_pose(f,parents) for f in clips[name]]
        for tick,bone in events:
            i=names.index(bone)
            travel=math.dist(poses[tick-2][i][0],poses[tick][i][0])
            if bone=="Idol":
                center,rotation=poses[tick][i]
                impact=tuple(a+b for a,b in zip(center,rotate(rotation,(.11,-.20,.08))))
                assert impact[2]>.52 and abs(impact[0])<.45,(name,tick,"idol off the forward lane",impact)
                if name!="Idol Strike" and name!="Brace Counter":
                    assert impact[1]<.64,(name,tick,"idol misses ground contact",impact)
            assert travel>.08,(name,tick,"missing impact/throw motion",travel)
            print(f"  {name} at +{tick}t   {bone} travelled {travel:.3f}u in its last 2 ticks")


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("model",type=Path)
    parser.add_argument("--same-geometry",type=Path)
    args=parser.parse_args()
    inspect(args.model,args.same_geometry)
