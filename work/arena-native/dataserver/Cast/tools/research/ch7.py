import sys, collections; sys.path.insert(0,'.')
from ch import lives, R
from ch6 import hits2
def sim2(rel,hits,ms,cd,boost,par,soonest=False,shift=0,slack=0,maxc=3):
    msf=lambda t: ms.get(t, ms[min(ms,key=lambda k:abs(k-t))]+ (t-min(ms,key=lambda k:abs(k-t)))*33.5)
    ev=[(msf(t+shift),0) for t in rel]+[(msf(t),1) for t,_,n,_ in hits]
    ev.sort()
    timers=[]; charges=maxc; last=None; viol=[]
    for now,k in ev:
        if last is not None:
            dt=now-last
            if par:
                nt=[]
                for x in timers:
                    if x<=dt: charges+=1
                    else: nt.append(x-dt)
                timers=nt
            else:
                while timers and dt>0:
                    if timers[0]<=dt: dt-=timers[0]; timers.pop(0); charges+=1
                    else: timers[0]-=dt; dt=0
        last=now
        if k==0:
            if charges<=0:
                m=min(timers)
                if m>slack: viol.append(m)
                timers.remove(m); charges+=1
            charges-=1; timers.append(cd*1000)
        else:
            if not timers: continue
            if par and not soonest: timers=[x-boost*1000 for x in timers]
            else:
                i=timers.index(min(timers)) if par else 0
                timers[i]-=boost*1000
            # settle
            nt=[]
            for x in timers:
                if x<=0: charges+=1
                else: nt.append(x)
            timers=nt
    return viol
L=[(x, hits2(x[0],x[1],x[2])) for x in lives()]
for label,par,soon,shift in [('seq',False,False,0),('par-all',True,False,0),('par-soonest',True,True,0),('par-all start',True,False,-13),('seq start',False,False,-13),('par-soonest start',True,True,-13)]:
    row=[]
    for bm in (0,0.5,0.75,1.0,1.25,1.5):
        nv=sum(len(sim2(rel,h,ms,cd,boost*bm,par,soon,shift,slack=170)) for (rn,c,ab,cd,boost,rel,hits,ms),h in L)
        row.append('%.2f:%d'%(bm,nv))
    print(label,' '.join(row))
