import sys; sys.path.insert(0,'.')
from load import load
R=load()
rn=sys.argv[1]; champ=sys.argv[2]; t0=int(sys.argv[3]); t1=int(sys.argv[4])
r=R[rn]
ch=[e for e in r['spawns'] if e['type']==champ]
for c in ch:
    if not (c['t']<=t1 and (c.get('rm') or 10**9)>=t0): continue
    cid='#%d'%c['idx']
    ev=[]
    for t,f in r['upd'][(c['idx'],c['gen'])]:
        if t0<=t<=t1:
            s={k:v for k,v in f.items() if k in ('IsCasting','CastingAbilityType','IsPostCasting','CastingAbilityIsCasting','Energy','MovementSpeed','IsMovementImpaired')}
            if s: ev.append((t,'  F '+' '.join('%s=%s'%kv for kv in s.items())))
    for e in r['spawns']:
        if t0<=e['t']<=t1 and (e['f'].get('Owner')==cid or e['f'].get('Target')==cid):
            ev.append((e['t'],'S %s (rm %s) tgt=%s own=%s ab=%s'%(e['type'],e.get('rm'),e['f'].get('Target'),e['f'].get('Owner'),e['f'].get('AbilityType'))))
    for t,s in sorted(ev,key=lambda x:x[0]): print(t,s)
