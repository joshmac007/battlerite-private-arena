import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
rows=[]
for rep in REPLAYS:
    ents,ms=load(rep)
    for c in ents:
        if not("Health" in c.last and "Shield" in c.hist):continue
        ticks=sorted(set(t for t,_ in c.hist["Health"]))
        hp=None
        for t in ticks:
            h=c.val("Health",t);s=c.val("Shield",t) or 0;sp=c.val("Shield",t-1) or 0
            if hp is not None and hp-h>1e-6 and sp>1e-6:
                rows.append((rep,c.ty,t,round(hp-h,2),round(sp,2),round(s,2)))
            hp=h
c=collections.Counter()
for r in rows:
    dh,sb,sa=r[3],r[4],r[5]
    c["shield->0 (health took overflow)" if sa<1e-6 else ("shield reduced by <dh: shield partially absorbed, health also hit" if sa<sb-1e-6 else "shield untouched, health dropped")]+=1
print(c)
for r in rows[:14]:print(r)
print("--- shield untouched examples")
k=0
for r in rows:
    if r[5]>=r[4]-1e-6 and r[5]>1e-6:
        print(r);k+=1
        if k>12:break
c2=collections.Counter()
for r in rows:
    if r[5]<1e-6: c2["overflow: dh-vs-shield: dh>=sb" if r[3]>=r[4]-1e-6 else "shield->0 but dh<sb (shield also expired/removed or dmg split)"]+=1
print(c2)
