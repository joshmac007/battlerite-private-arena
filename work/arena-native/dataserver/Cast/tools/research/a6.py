import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
cnt=collections.Counter()
for rn,r in R.items():
    ms=r['ms']
    for c in [e for e in r['spawns'] if e['type'] in ('Astronomer','Paladin')]:
        cid='#%d'%c['idx']; prev=None; rage='?'
        for t,f in r['upd'][(c['idx'],c['gen'])]:
            if 'Rage' in f: rage=f['Rage']
            if 'RageTickTimer' in f:
                v=float(f['RageTickTimer'])
                if prev and prev[0]!=t and v-prev[1]>0.5:
                    near=[(e['t']-t,e['type'],e['f'].get('Owner'),e['f'].get('Target')) for e in r['spawns'] if abs(e['t']-t)<=3 and (e['f'].get('Owner')==cid or e['f'].get('Target')==cid) and 'Effect' not in e['type']]
                    print(c['type'],rn,t,round(prev[1],2),'->',round(v,2),near)
                prev=(t,v)
