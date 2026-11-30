import sys, collections; sys.path.insert(0,'.')
from ch import lives, sim, R
from ch3 import energy_hits
L=[(x, energy_hits(x[0],x[1])) for x in lives()]
for seq in (True,False):
  for mode in ('cast','target'):
    row=[]
    for bm in (0,0.5,0.75,1.0,1.25,1.5,2.0):
        nv=0; n=0
        for (rn,c,ab,cd,boost,rel,hits,ms),h in L:
            v,m=sim(rel,h,ms,cd,boost*bm,mode,seq); nv+=len(v); n+=len(rel)
        row.append('%.2f:%d'%(bm,nv))
    print('seq' if seq else 'par', mode, ' '.join(row))
