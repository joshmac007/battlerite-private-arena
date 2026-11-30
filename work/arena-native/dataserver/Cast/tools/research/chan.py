import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
CH={'FireStormChannel':(1.0,0.2,'FireStormAbility'),'FireStormWildfireChannel':(1.5,0.2,'FireStormWildfireAbility'),'DireThornsChannel':(0.7,0.2,None),'PrismaticStrikeChannel':(0.3,0.3,None),'RetributionChannel':(0.12,0.3,None),'SnowConeChannel':(1.2,0.1,None),'SunriseTrance':(1.2,0,None)}
res=collections.defaultdict(collections.Counter); cast=collections.defaultdict(collections.Counter); ex=collections.defaultdict(list)
for rn,r in R.items():
    ms=r['ms']
    champs={}
    for e in r['spawns']:
        if 'SpawnPosition' in e['f']: champs['#%d'%e['idx']]=e
    for b in r['spawns']:
        if b['type'] not in CH or not b.get('rm'): continue
        dur,post,_=CH[b['type']]
        own=b['f'].get('Owner'); c=champs.get(own)
        life=b['rm']-b['t']; lifems=ms[b['rm']]-ms[b['t']]
        exp=int(round(30*(dur+post)))
        res[b['type']][life-exp]+=1
        # owner casting state: forward fill
        st={}; ic=[]
        if c:
            for t,f in r['upd'][(c['idx'],c['gen'])]:
                if t>b['rm']+15: break
                st.update({k:v for k,v in f.items() if k in ('IsCasting','IsPostCasting','CastingAbilityType','CastingAbilityIsCasting','IsDead')})
                if b['t']-1<=t: ic.append((t,dict(st)))
        # tick when IsCasting goes 0 after spawn
        end=None
        for t,s in ic:
            if t>=b['t'] and s.get('IsCasting')=='0': end=t; break
        cast[b['type']][(end-b['rm']) if end is not None else None]+=1
        if len(ex[b['type']])<3: ex[b['type']].append((rn,b['t'],b['rm'],life,lifems,[ (t,s.get('IsCasting'),s.get('IsPostCasting'),s.get('CastingAbilityType')) for t,s in ic if t in (b['t'],b['t']+1,b['rm']-1,b['rm'],b['rm']+1)]))
for k in res:
    print(k,'life-(30*(Dur+Post))',sorted(res[k].items(),key=lambda x:-x[1])[:8],' IsCasting off - rm:',sorted(cast[k].items(),key=lambda x:-x[1])[:6])
    for e in ex[k]: print('   ',e)
