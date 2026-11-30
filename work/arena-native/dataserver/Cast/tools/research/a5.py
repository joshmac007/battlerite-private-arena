import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
out=collections.Counter(); ex=[]
for rn,r in R.items():
    ms=r['ms']
    for c in [e for e in r['spawns'] if e['type'] in ('Astronomer','Paladin')]:
        cid='#%d'%c['idx']
        rage=None; t0=None; timer={}; dead=False
        for t,f in r['upd'][(c['idx'],c['gen'])]:
            if 'RageTickTimer' in f: timer[t]=float(f['RageTickTimer'])
            if 'Rage' in f and f['Rage']!=rage:
                if f['Rage']=='0': t0=t
                elif t0 is not None:
                    d=ms[t]-ms[t0]; dt=t-t0
                    # hits by owner's crescent/hammer between
                    hits=[e for e in r['spawns'] if t0<e['t']<t and e['f'].get('Owner')==cid]
                    names=collections.Counter(e['type'] for e in hits)
                    out[(c['type'],round(d/1000,1))]+=1
                    ex.append((c['type'],rn,t0,t,dt,d, dict(names)))
                    t0=None
                rage=f['Rage']
for k,v in sorted(out.items()): print(k,v)
for e in ex:
    if abs(e[5]-8000)>300: print(e[:6], {k:v for k,v in e[6].items() if 'Effect' not in k})
