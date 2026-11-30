"""Buff resistance test: while a buff X with BuffResistanceFlags F (value V) is on a target, does a buff Y with
(ResistanceTypeFlag & F) != 0 ever spawn on that target?  Counts blocked-consistent vs violations, and the same for flags outside F.
Usage: python -I resistance.py"""
import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp()
def cint(name,c):
    for i in ids_of(name):
        r=g.const(i,c)
        if r:
            try:return int(r[1].split()[-1])
            except:return None
    return None
cache={}
def info(name):
    if name not in cache:cache[name]=(cint(name,"BuffResistanceFlags"),cint(name,"ResistanceTypeFlag"),cint(name,"Level") or 1)
    return cache[name]
res=collections.Counter();viol=collections.Counter()
for rep in REPLAYS:
    ents,ms=load(rep)
    buffs=[b for b in ents if is_buff(b.ty) and "Target" in b.last]
    bytgt=collections.defaultdict(list)
    for b in buffs:bytgt[b.last["Target"]].append(b)
    for tg,lst in bytgt.items():
        for x in lst:
            F,_,_=info(x.ty)
            if not F:continue
            for y in lst:
                if y is x or not(x.spawn<y.spawn<(x.end or 10**9)):continue
                _,R,L=info(y.ty)
                if not R:continue
                inF=bool(R&F)
                res[("in F" if inF else "not in F")]+=1
                if inF:viol[(x.ty,y.ty)]+=1
print("buffs spawning on a target during a resistance buff: category inside F:",res["in F"],"outside F:",res["not in F"])
print("top (resistance buff, spawned buff) pairs with category inside F:",viol.most_common(10))
