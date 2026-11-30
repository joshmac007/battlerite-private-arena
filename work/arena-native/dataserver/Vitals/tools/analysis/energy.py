import sys,os,collections;sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from vl import *
F=['Energy','Health','MaxRecoveryHealth','Rage','IsDead','CastingAbilityType']
drops=collections.Counter();mx=0;spawn=[];drain=collections.Counter()
for rep in REPS:
    ents,ms=load(rep)
    ch=champs(ents)
    byty=collections.defaultdict(list)
    for k,v in sorted(ch.items(),key=lambda x:x[0][2]): byty[(v['ty'],)].append(v)
    for (ty,),lst in byty.items():
        prev=None
        for v in lst:
            tl=timeline(v,F);ts=sorted(tl)
            first=tl[ts[0]];last=tl[ts[-1]]
            spawn.append((rep,ty,v['spawn'],'spawn E',first['Energy'],'H',first['Health'],'M',first['MaxRecoveryHealth'],'Rage',first['Rage'],'prevEnd E',None if prev is None else prev['Energy'],'prevH',None if prev is None else prev['Health'],'dead',None if prev is None else prev['IsDead']))
            prev=last
            run=0
            for a,b in zip(ts,ts[1:]):
                e0,e1=tl[a]['Energy'],tl[b]['Energy'];mx=max(mx,e1)
                if e1<e0:
                    d=e0-e1
                    if d==1: run+=1
                    else:
                        drops[(ty,d,str(tl[b]['CastingAbilityType']))]+=1
                else:
                    if run: drain[(ty,run)]+=1
                    run=0
print('max energy',mx)
for x in spawn: print(x)
for k,n in sorted(drops.items()):print('DROP',k,n)
for k,n in sorted(drain.items()):print('DRAIN1/tick',k,n)
