import sys,os,collections;sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from vl import *
rows=[]
for rep in REPS:
    ents,ms=load(rep)
    for k,v in sorted(champs(ents).items(),key=lambda x:x[0][2]):
        dt=None
        for t,f in v['ev']:
            if f.get('IsDead')=='1' and dt is None:
                dt=t
                print(rep,v['ty'],k[:2],'deathtick',t,'ms',ms[t],{x:f[x] for x in f if x.startswith('Death') or x in('TimeOfDeath','Health','IsDead','Energy','MaxRecoveryHealth','Shield')})
                # neighbours
                prev=[(tt,ff.get('Health')) for tt,ff in v['ev'] if tt<t and 'Health' in ff][-1:]
                print('   prev health',prev,'end',v['end'],'end-death',(v['end'] or 0)-t)
                later=collections.OrderedDict()
                for tt,ff in v['ev']:
                    if t<tt<=t+400:
                        for x in ff:
                            if x not in later: later[x]=(tt,ff[x])
                print('   later fields',dict(list(later.items())[:30]))
