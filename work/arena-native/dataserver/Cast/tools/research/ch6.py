import sys, collections; sys.path.insert(0,'.')
from ch import lives, sim, R
def hits2(rn,c,ab):
    r=R[rn]; cid='#%d'%c['idx']; out=[]; prevE=None; prevH=None
    lands=set(e['rm'] for e in r['spawns'] if e['f'].get('Owner')==cid and e.get('rm') and e['f'].get('AbilityType'))
    for t,f in r['upd'][(c['idx'],c['gen'])]:
        g=0
        if 'Energy' in f:
            v=float(f['Energy'])
            if prevE is not None and v>prevE+0.5: g=1
            prevE=v
        if 'Health' in f:
            v=float(f['Health'])
            if prevH is not None and v>prevH+0.5 and t in lands and not g: g=1   # self-heal by own object (no energy)
            prevH=v
        if g: out.append((t,'H',1,None))
    return out
L=[(x, hits2(x[0],x[1],x[2])) for x in lives()]
for seq in (True,False):
    row=[]
    for bm in (0,0.5,0.75,0.9,1.0,1.1,1.25,1.5,2.0):
        nv=0
        for (rn,c,ab,cd,boost,rel,hits,ms),h in L:
            v,m=sim(rel,h,ms,cd,boost*bm,'cast',seq); nv+=len(v)
        row.append('%.2f:%d'%(bm,nv))
    print('seq' if seq else 'par', ' '.join(row))
