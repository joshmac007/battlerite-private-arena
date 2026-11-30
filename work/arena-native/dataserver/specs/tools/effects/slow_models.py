"""Tests candidate stacking models for concurrent slows against observed MovementSpeed (from movespeed2.py samples).
float32 arithmetic and truncation to 0.01 (wire precision) are modelled. Usage: python -I slow_models.py"""
import json,os,sys,math,collections,struct
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import SCRATCH
def f32(x):return struct.unpack("f",struct.pack("f",x))[0]
def q(x):return math.floor(f32(x)*100+1e-9)/100.0   # wire: (int)(v*10^p) truncation, precision 2
S=json.load(open(os.path.join(SCRATCH,"ms_pair_samples.json")))
def pred(model,base,facs):
    if model=="mult":
        v=f32(base)
        for f in facs:v=f32(v*f32(1-f))
        return v
    if model=="add":return f32(base*f32(1-sum(facs)))
    if model=="max":return f32(base*f32(1-max(facs)))
    if model=="minspeed":return f32(base*f32(min(1-f for f in facs)))
    if model=="mba":  # MultiplicativeBaseAdd: base + sum(base * (-f))
        v=f32(base)
        for f in facs:v=f32(v+f32(base*f32(-f)))
        return v
res=collections.defaultdict(lambda:[0,0])
single=[0,0]
detail=collections.defaultdict(list)
for rep,ty,t,base,cur,bf in S:
    slows=[sf for n,sf in bf if n=="Slow" and sf is not None]
    ign=[n for n,_ in bf if n=="Ignite"]
    if ign: slows=slows+[0.1]
    if len(slows)>=1:
        k="slows=%d%s"%(len(slows),"(incl Ignite 0.1)" if ign else "")
        for m in ("mult","add","max","mba"):
            p=q(pred(m,base,slows))
            ok=abs(p-cur)<0.0101
            exact=abs(p-cur)<1e-6
            res[(k,m)][0]+=exact;res[(k,m)][1]+=1
            res[(k,m+"~1q")][0]+=ok;res[(k,m+"~1q")][1]+=1
        if len(slows)==2 and ign:detail["two"].append((base,slows,cur))
for k,v in sorted(res.items()):print(k,"%d/%d"%tuple(v))
for d in detail["two"][:12]:print("two slows:",d,"mult=%.3f add=%.3f max=%.3f"%(q(pred("mult",d[0],d[1])),q(pred("add",d[0],d[1])),q(pred("max",d[0],d[1]))))
