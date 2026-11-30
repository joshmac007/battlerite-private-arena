import sys, collections; sys.path.insert(0,'.')
from ch import lives, sim, R
def energy_hits(rn,c):
    r=R[rn]; prev=None; out=[]
    for t,f in r['upd'][(c['idx'],c['gen'])]:
        if 'Energy' in f:
            v=float(f['Energy'])
            if prev is not None and v>prev+0.5: out.append((t,'E',max(1,int(round((v-prev)/5.5))),None))
            prev=v
    return out
L=list(lives())
for name,mode,seq,src in [('E-cast-seq','cast',True,'E'),('E-target-seq','target',True,'E'),('E-cast-par','cast',False,'E'),('E+melee-target-seq','target',True,'EM')]:
    tot=collections.Counter(); vs=[]
    for rn,c,ab,cd,boost,rel,hits,ms in L:
        h=energy_hits(rn,c)
        v,m=sim(rel,h,ms,cd,boost,mode,seq)
        tot[c['type']+' casts']+=len(rel); tot[c['type']+' viol']+=len(v); vs+=v
    print(name, dict(tot), 'viol ms', sorted(int(x) for x in vs)[-10:])
