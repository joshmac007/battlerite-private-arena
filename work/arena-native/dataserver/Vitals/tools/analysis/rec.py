import sys,os;sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from vl import *
import collections
F=['Health','MaxRecoveryHealth','Shield','IsDead','ImmuneToHeals']
stats=collections.Counter();bad=[];gaps=collections.Counter();incs=[]
for rep in REPS:
    ents,ms=load(rep)
    for k,v in champs(ents).items():
        tl=timeline(v,F);ts=sorted(tl)
        for a,b in zip(ts,ts[1:]):
            p,q=tl[a],tl[b]
            if p['Health'] is None:continue
            dH=q['Health']-p['Health'];dM=q['MaxRecoveryHealth']-p['MaxRecoveryHealth']
            if dH==0 and dM==0:continue
            if dH<0:
                pred=min(p['MaxRecoveryHealth'],q['Health']+40)
                ok=abs(pred-q['MaxRecoveryHealth'])<0.11
                stats['dmg_ok' if ok else 'dmg_bad']+=1
                if not ok: bad.append((rep,v['ty'],b,p,q))
            elif dH>0:
                if dM>0: stats['heal_with_mrh_up']+=1; incs.append((rep,v['ty'],b,p['Health'],q['Health'],p['MaxRecoveryHealth'],q['MaxRecoveryHealth']))
                elif q['Health']<=q['MaxRecoveryHealth']+0.051: stats['heal_le_mrh']+=1
                else: stats['heal_over_mrh']+=1; bad.append((rep,v['ty'],b,p,q))
                if dM<0: stats['heal_mrh_down']+=1
            else:
                stats['mrh_only_'+('up' if dM>0 else 'down')]+=1
                if dM>0: incs.append((rep,v['ty'],b,p['Health'],q['Health'],p['MaxRecoveryHealth'],q['MaxRecoveryHealth']))
                else: bad.append((rep,v['ty'],b,p,q))
            gaps[round(q['MaxRecoveryHealth']-q['Health'],1)>40.05]+=1
print(stats,gaps)
for x in bad[:25]:print('BAD',x)
print(len(incs))
for x in incs[:60]:print('INC',x)
