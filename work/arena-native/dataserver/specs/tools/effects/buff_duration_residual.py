"""Lifetime (removal tick - first spawn tick) minus Duration*30, per buff type. Usage: python -I buff_duration_residual.py [type ...]"""
import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
want=sys.argv[1:] or ["Stun","Weaken","GradualSlow","Immobilize","Knockback","GlacialPrism","Panic","ElectricShield","Barbs","Slow"]
res=collections.defaultdict(list)
for rep in REPLAYS:
    ents,ms=load(rep)
    for en in ents:
        if en.ty in want and en.end:
            d=en.hist.get("Duration",[]);d0=d[0][1] if d else 0.0
            res[en.ty].append((en.end-en.spawn-d0*30,d0,len(d)))
for ty in want:
    r=res.get(ty,[])
    if not r:continue
    c=collections.Counter(round(x[0]) for x in r)
    print("%-16s n=%d  residual ticks (life-30*Duration) histogram: %s"%(ty,len(r),sorted(c.items())[:14]))
    c2=collections.Counter(x[1] for x in r)
    print("     Duration values:",sorted(c2.items())[:10])
