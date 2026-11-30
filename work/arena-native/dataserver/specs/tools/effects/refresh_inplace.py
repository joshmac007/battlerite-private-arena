"""In-life Duration changes (same entity): is Duration' = newBase + Age (Age = seconds since spawn)?  Reports, for each change,
Duration' - Duration_prev and elapsed seconds since the previous set; residual = (Duration' - Duration_prev) - elapsed_since_prev_set.
Usage: python -I refresh_inplace.py"""
import sys,os,collections,statistics
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
res=collections.defaultdict(list)
for rep in REPLAYS:
    ents,ms=load(rep)
    for b in ents:
        h=b.hist.get("Duration",[])
        for (t0,d0),(t1,d1) in zip(h,h[1:]):
            el=(ms[t1]-ms[t0])/1000.0
            res[b.ty].append((d1-d0,el))
rows=[(ty,v) for ty,v in res.items()]
rows.sort(key=lambda r:-len(r[1]))
allres=[]
for ty,v in rows[:14]:
    r=[d-e for d,e in v];allres+=r
    print("%-28s n=%3d  dDuration-elapsed: median %.3f  min %.3f max %.3f  (dDuration>0: %d)"%(ty,len(v),statistics.median(r),min(r),max(r),sum(1 for d,_ in v if d>0)))
