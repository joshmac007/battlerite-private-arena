"""Which wire-quantisation + arithmetic variant reproduces MovementSpeed for single Slow ticks? Usage: python -I quant.py"""
import json,os,sys,math,struct,collections
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import SCRATCH
def f32(x):return struct.unpack("f",struct.pack("f",x))[0]
S=json.load(open(os.path.join(SCRATCH,"ms_pair_samples.json")))
var={
 "f32 mult, trunc":lambda b,f:math.floor(f32(f32(b)*f32(1-f))*100)/100,
 "f32 mult, round":lambda b,f:round(f32(f32(b)*f32(1-f))*100)/100,
 "f64 mult, trunc":lambda b,f:math.floor(b*(1-f)*100+1e-9)/100,
 "f64 mult, trunc(no eps)":lambda b,f:math.floor(b*(1-f)*100)/100,
 "f32 mult, trunc(no eps)":lambda b,f:math.floor(f32(f32(b)*f32(1-f))*100)/100,
 "f32 (b-b*f), trunc":lambda b,f:math.floor(f32(f32(b)-f32(f32(b)*f32(f)))*100)/100,
}
n=0;res=collections.Counter();bad=collections.Counter()
for rep,ty,t,base,cur,bf in S:
    sl=[sf for nme,sf in bf if nme=="Slow" and sf is not None];ig=[x for x,_ in bf if x=="Ignite"]
    if len(sl)==1 and not ig:
        n+=1
        for k,fn in var.items():
            p=fn(base,sl[0])
            if abs(p-cur)<1e-6:res[k]+=1
            elif abs(p-cur)<0.0101:bad[(k,round(cur-p,2))]+=1
print(n,"single-slow samples")
for k in var:print("  %-28s exact %d/%d"%(k,res[k],n))
print(bad.most_common(6))
