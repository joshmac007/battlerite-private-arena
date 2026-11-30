import sys; sys.path.insert(0,'.')
from ch import lives
for rn,c,ab,cd,boost,rel,hits,ms in lives():
    if not rel: continue
    s=[]
    for i,t in enumerate(rel):
        s.append('%d(+%.2f)'%(t, (ms[t]-ms[rel[i-1]])/1000 if i else 0))
    print(rn,c['type'],c['t'],' '.join(s))
