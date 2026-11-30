import sys,os,collections;sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from vl import *
F=['Health','MaxRecoveryHealth','Energy','IsDead']
runs=[];erun=[]
for rep in REPS:
    ents,ms=load(rep)
    for k,v in champs(ents).items():
        tl=timeline(v,F);ts=sorted(tl)
        start=None
        for t in ts:
            p=tl[t]
            if p['Health'] is None:continue
            gap=p['MaxRecoveryHealth']-p['Health']
            if start is None or tl[start]['Health']!=p['Health'] or tl[start]['MaxRecoveryHealth']!=p['MaxRecoveryHealth']:
                if start is not None and gap0>0.5 and p['IsDead']==0: runs.append(t-start)
                start=t;gap0=gap
        # energy constant runs below 100
        st=None
        for t in ts:
            e=tl[t]['Energy']
            if st is None or tl[st]['Energy']!=e:
                if st is not None and e0<100: erun.append(t-st)
                st=t;e0=e
runs.sort();erun.sort()
print('health-below-MRH constant runs (ticks): n',len(runs),'max',runs[-10:],'>=150:',sum(r>=150 for r in runs),'>=300',sum(r>=300 for r in runs))
print('energy-below-100 constant runs: n',len(erun),'max',erun[-10:],'>=300',sum(r>=300 for r in erun))
