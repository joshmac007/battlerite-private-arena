import sys, collections; sys.path.insert(0,'.')
from ch import lives, sim, R
from ch3 import energy_hits
for x in lives():
    rn,c,ab,cd,boost,rel,hits,ms=x
    h=energy_hits(rn,c)
    v,m=sim(rel,h,ms,cd,boost,'cast',True)
    if v:
        print(rn,c['type'],c['t'],'viol',[int(a) for a in v])
