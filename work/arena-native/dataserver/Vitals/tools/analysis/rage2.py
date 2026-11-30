import sys,os,collections;sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from vl import *
F=['Rage','CastingAbilityType','IsCasting']
for rep in REPS[:1]:
    ents,ms=load(rep)
    for k,v in sorted(champs(ents).items(),key=lambda x:x[0][2]):
        if v['ty']!='Swordmaster':continue
        tl=timeline(v,F);ts=sorted(tl);lastchg=None;casts=[]
        for a,b in zip(ts,ts[1:]):
            if tl[b]['CastingAbilityType']!=tl[a]['CastingAbilityType'] and tl[b]['CastingAbilityType'] not in ('{None}',None): casts.append((b,tl[b]['CastingAbilityType']))
            r0,r1=tl[a]['Rage'],tl[b]['Rage']
            if r0!=r1:
                if r1<r0:
                    rc=[c for c in casts if b-40<=c[0]<=b]
                    print(v['ty'],b,r0,'->',r1,'since last change',b-lastchg,'recent casts',rc)
                lastchg=b
