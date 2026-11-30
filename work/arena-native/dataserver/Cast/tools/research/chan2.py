import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
CH=['FireStormChannel','FireStormWildfireChannel','DireThornsChannel','PrismaticStrikeChannel','RetributionChannel','SnowConeChannel','SunriseTrance']
agg=collections.defaultdict(lambda: collections.defaultdict(collections.Counter))
for rn,r in R.items():
    champs={}
    for e in r['spawns']:
        if 'SpawnPosition' in e['f']: champs['#%d'%e['idx']]=e
    for b in r['spawns']:
        if b['type'] not in CH or not b.get('rm'): continue
        own=b['f'].get('Target') or b['f'].get('Owner'); c=champs.get(own)
        if not c: agg[b['type']]['noowner'][own]+=1; continue
        st={}; byt={}
        for t,f in r['upd'][(c['idx'],c['gen'])]:
            if t>b['rm']+10: break
            st.update({k:v for k,v in f.items() if k in ('IsCasting','IsPostCasting','CastingAbilityType','IsMovementImpaired','MovementSpeed','Velocity')})
            byt[t]=dict(st)
        last={}
        for t in range(b['t']-2,b['rm']+4):
            if t in byt: last=byt[t]
            k=t-b['t'] if t<b['rm']-2 else 'rm%+d'%(t-b['rm'])
            agg[b['type']][k]['C%s P%s I%s'%(last.get('IsCasting'),last.get('IsPostCasting'),last.get('IsMovementImpaired'))]+=1
for ty in CH:
    print('==',ty)
    for k,v in agg[ty].items():
        print('   ',k,dict(v.most_common(3)))
