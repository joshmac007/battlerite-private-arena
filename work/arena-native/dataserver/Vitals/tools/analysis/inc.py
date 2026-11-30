import sys,os,json,collections;sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from vl import *
orb=set()
for c in json.load(open(r'C:\Users\joshm\Documents\battlerite-private-arena\outputs\Center orb - v410 team rewards.json'))['cases']: orb.add((c['recording'][:13],c['tick']))
F=['Health','MaxRecoveryHealth']
C=collections.Counter()
for rep in REPS:
    ents,ms=load(rep)
    rem=collections.defaultdict(list)
    for k,v in ents.items():
        if v['end'] is not None: rem[v['end']].append(v['ty'])
    for k,v in champs(ents).items():
        tl=timeline(v,F);ts=sorted(tl)
        for a,b in zip(ts,ts[1:]):
            p,q=tl[a],tl[b]
            if p['Health'] is None:continue
            dH=round(q['Health']-p['Health'],1);dM=round(q['MaxRecoveryHealth']-p['MaxRecoveryHealth'],1)
            if dM>0 and (rep,b) not in orb:
                gap=round(p['MaxRecoveryHealth']-p['Health'],1)
                C[(dH,dM)]+=1
                print(rep,v['ty'],b,'dH',dH,'dM',dM,'gap',gap,'H',p['Health'],'M',p['MaxRecoveryHealth'],[x for x in rem.get(b,[])+rem.get(b-1,[]) if x not in('Knockback',)][:6])
print(C.most_common())
