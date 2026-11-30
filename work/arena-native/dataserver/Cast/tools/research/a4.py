import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
jumps=collections.Counter(); full=[]; cast_when_active=collections.Counter(); seg=[]
for rn,r in R.items():
    for c in [e for e in r['spawns'] if e['type'] in ('Astronomer','Paladin')]:
        prev=None; rage=None; active=None; ca=None
        for t,f in r['upd'][(c['idx'],c['gen'])]:
            if 'RageTickTimer' in f:
                v=float(f['RageTickTimer'])
                if prev is not None and prev[0]!=t:
                    d=v-prev[1]
                    if not (0.03<d<0.036) and v!=0: jumps[(c['type'],round(d,2))]+=1; 
                    if not (0.03<d<0.036) and v!=0 and len(full)<30: full.append((rn,c['type'],t,prev[1],v))
                prev=(t,v)
            if 'Rage' in f and f['Rage']!=rage:
                if f['Rage']=='1': seg.append((rn,c['type'],t,prev[1] if prev else None))
                rage=f['Rage']
            if 'CastingAbilityType' in f and f['CastingAbilityType']!=ca:
                ca=f['CastingAbilityType']
                if ca!='0': cast_when_active[(ca,rage)]+=1
print(jumps.most_common(20)); print(full[:30])
import statistics
print('timer at Rage=1:', collections.Counter(round(x[3],1) if x[3] else None for x in seg).most_common(20))
for k,v in sorted(cast_when_active.items()):
    if 'Crescent' in k[0] or 'Hammer' in k[0]: print(k,v)
