import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
def champstate(r, idx, t0, t1):
    ch=[e for e in r['spawns'] if e['idx']==idx and 'Health' in e['f'] or (e['idx']==idx and e['type'] in ('Astronomer','Psychopomp','Thorn','Swordmaster'))]
    out=[]
    for c in ch:
        for t,f in r['upd'][(c['idx'],c['gen'])]:
            if t0<=t<=t1:
                s={k:v for k,v in f.items() if k in ('CastingAbilityType','IsCasting','IsPostCasting','IsDead','IsMovementImpaired','IsInterrupted')}
                if s: out.append((t,s))
    return out
for rn,r in R.items():
    ms=r['ms']
    for b in r['spawns']:
        if 'RecastBuff' not in b['type'] or not b.get('rm'): continue
        own=b['f']['Owner']; recab=b['f'].get('RecastAbility'); dur=float(b['f']['Duration'])
        rc=[e for e in r['spawns'] if e['f'].get('Owner')==own and e['f'].get('AbilityType')==recab and b['t']<=e['t']<=b['rm']+3]
        if rc: continue
        life=ms[b['rm']]-ms[b['t']]
        print(rn,b['type'],b['f'].get('AbilityType'),'spawn',b['t'],'rm',b['rm'],'life ms',life,'excess',life-dur*1000)
        exp=b['t']+int(dur*30)
        prevt=None
        for t,s in champstate(r,int(own[1:]),exp-3,b['rm']+2):
            if t!=prevt: print('    ',t,s)
            prevt=t
