"""Knockback buff vs vocabulary: Duration == KnockbackDuration? planned distance |TargetPosition - start| == KnockbackRange? actual displacement?
Positions come from the transform tail (x,y) of the victim entity. Usage: python -I knockback.py"""
import sys,collections,os,re,math,statistics
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp()
_f={}
def folder(path):
    if not _f:
        for r in g.rows.values():_f.setdefault(r["Path"],[]).append(r["Id"])
    return _f.get(path,[])
def consts(path,name):
    out=set()
    for j in folder(path):
        for a in [j]+g.ancestors(j):
            for c in g.rows[a]["Constants"]:
                if c["Name"]==name:
                    try:out.add(round(float(c["Value"]),3))
                    except:pass
    return out
N=collections.Counter();resid=[];ratio=[]
for rep in REPLAYS:
    ents,ms=load(rep)
    byid={(e.e,e.g):e for e in ents}
    for b in ents:
        if b.ty!="Knockback" or not b.end or "Target" not in b.last:continue
        at=b.last.get("AbilityType");m=re.match(r"\{(-?\d+)\}",at) if isinstance(at,str) else None
        if not m or int(m.group(1)) not in g.rows:continue
        path=g.rows[int(m.group(1))]["Path"]
        D=b.hist.get("Duration",[(0,0)])[0][1]
        tg=byid.get(b.last["Target"])
        if tg is None or not tg.xy:continue
        xy={t:(x,y) for t,x,y in tg.xy}
        # position just before spawn and at end
        def pos(t,back=True):
            for k in range(0,40):
                tt=t-k if back else t+k
                if tt in xy:return xy[tt]
        p0=pos(b.spawn-1);p1=pos(b.end)
        if not p0 or not p1:continue
        N["n"]+=1
        kd=consts(path,"KnockbackDuration");kr=consts(path,"KnockbackRange")
        N["Duration==KnockbackDuration(folder)"]+= (round(D,3) in kd)
        disp=math.hypot(p1[0]-p0[0],p1[1]-p0[1])
        tp=b.last.get("TargetPosition")
        if isinstance(tp,tuple):
            plan=math.hypot(tp[0]-p0[0],tp[1]-p0[1]);N["has TargetPosition"]+=1
            N["planned==KnockbackRange"]+= any(abs(plan-r)<0.15 for r in kr)
            if plan>0.2:ratio.append(disp/plan)
        N["actual disp==KnockbackRange(+-0.15)"]+= any(abs(disp-r)<0.15 for r in kr)
        N["actual disp<=max KnockbackRange+0.15"]+= bool(kr) and disp<=max(kr)+0.15
        N["has KnockbackRange constant"]+=bool(kr)
print(dict(N))
if ratio:print("actual displacement / planned (|TargetPosition-start|): median %.3f p10 %.3f p90 %.3f n=%d"%(statistics.median(ratio),sorted(ratio)[len(ratio)//10],sorted(ratio)[len(ratio)*9//10],len(ratio)))
