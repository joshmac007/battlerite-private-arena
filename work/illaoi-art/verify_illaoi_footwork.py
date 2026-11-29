"""Measure native-scale sole drift during full planted intervals of an exported Run clip."""
import argparse
import math
from pathlib import Path
from verify_illaoi_motion import read_model,world_pose,rotate

SCALE=.93
TRAVEL_PER_CLIP=3.2


def slerp(q1,q2,u):
    dot=sum(a*b for a,b in zip(q1,q2))
    if dot<0:
        dot=-dot;q2=tuple(-a for a in q2)
    if dot>.9995:
        q=tuple(a+(b-a)*u for a,b in zip(q1,q2))
        size=math.sqrt(sum(a*a for a in q))
        return tuple(a/size for a in q)
    theta=math.acos(min(1,dot))
    a,b=math.sin((1-u)*theta)/math.sin(theta),math.sin(u*theta)/math.sin(theta)
    return tuple(a*x+b*y for x,y in zip(q1,q2))


def sole_transform(a,b,t,parents,bone):
    mixed=[(tuple(x+(y-x)*t for x,y in zip(p1,p2)),slerp(q1,q2,t))
           for (p1,q1),(p2,q2) in zip(a,b)]
    pos,quat=world_pose(mixed,parents)[bone]
    return tuple(x+y for x,y in zip(pos,rotate(quat,(0,-.13,.16))))


def foot_errors(model):
    names,parents,clips,_=read_model(model)
    f=clips["Run"][:-1]
    n=len(f)
    spans=[]
    for side in ("L","R"):
        foot=names.index("Foot."+side)
        # Select heel-down intervals from the measured ankle height itself,
        # without using generator phase, key indices or plant metadata.
        y=[world_pose(frame,parents)[foot][0][1] for frame in f]
        floor=min(y)
        contact=[abs(y[j]-floor)<.001 and abs(y[(j+1)%n]-floor)<.001 for j in range(n)]
        starts=[j for j in range(n) if contact[j] and not contact[j-1]]
        for start in starts:
            count=1
            while contact[(start+count)%n]:count+=1
            trace=[]
            for k in range(count*12+1):
                absolute=start+k/12;j=math.floor(absolute);fraction=absolute-j
                x,ypos,z=sole_transform(f[j%n],f[(j+1)%n],fraction,parents,foot)
                trace.append((x*SCALE,ypos*SCALE,z*SCALE+absolute/n*TRAVEL_PER_CLIP))
            errors=[math.dist(trace[0],sample) for sample in trace]
            spans.append((side,count/n*TRAVEL_PER_CLIP,errors[-1],max(errors),
                          math.sqrt(sum(x*x for x in errors)/len(errors))))
    print(model.name,len(spans),"full alternating contact intervals per 3.2u")
    for side,root,net,peak,rms in spans:
        print(f" {side} root advanced {root:.4f}   end drift {net:.6f}   peak {peak:.6f}  RMS {rms:.6f} world units")
    return spans


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("model",type=Path)
    parser.add_argument("--compare",type=Path)
    args=parser.parse_args()
    if args.compare:foot_errors(args.compare)
    samples=foot_errors(args.model)
    assert len(samples)==4 and all(max(r[2:])<.006 for r in samples)
