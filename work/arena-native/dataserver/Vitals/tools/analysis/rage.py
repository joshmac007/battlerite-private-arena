import sys,os,collections;sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from vl import *
F=['Rage','RageTickTimer','Damage','Energy','IsDead','CastingAbilityType']
for rep in REPS:
    ents,ms=load(rep)
    for k,v in sorted(champs(ents).items(),key=lambda x:x[0][2]):
        tl=timeline(v,F);ts=sorted(tl);trans=collections.Counter();mx=0;ex=[]
        for a,b in zip(ts,ts[1:]):
            r0,r1=tl[a]['Rage'],tl[b]['Rage'];mx=max(mx,r1)
            if r0!=r1:
                dmg=tl[b]['Damage']>tl[a]['Damage'] or tl[b]['Energy']>tl[a]['Energy']
                trans[(r0,r1,'hit' if dmg else '-')]+=1
                if len(ex)<6 and r1<r0: ex.append((b,r0,r1,tl[a]['CastingAbilityType'],round(tl[a]['RageTickTimer'],2)))
        print(rep,v['ty'],k[:2],'max',mx,dict(trans),ex)
