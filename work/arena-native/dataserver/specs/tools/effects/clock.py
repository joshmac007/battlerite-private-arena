"""Replay clock: ms per tick, and buff lifetime in ms vs Duration (is the world step 33.33 ms or 34 ms?). Usage: python -I clock.py"""
import sys,collections,os,statistics
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
for rep in REPLAYS:
    ents,ms=load(rep)
    ts=sorted(ms);d=collections.Counter(ms[b]-ms[a] for a,b in zip(ts,ts[1:]) if b-a==1)
    print(rep,"ticks",ts[0],ts[-1],"ms/tick over span %.3f"%((ms[ts[-1]]-ms[ts[0]])/(ts[-1]-ts[0])),"step histogram",d.most_common(4))
    life=[]
    for en in ents:
        if en.ty in("Stun","Immobilize","Weaken") and en.end and en.hist.get("Duration"):
            D=en.hist["Duration"][0][1]
            if abs(en.end-en.spawn-D*30)<=1:life.append((ms[en.end]-ms[en.spawn])/1000.0/D)
    if life:print("   natural-end lifetime(ms)/Duration: median %.4f min %.4f max %.4f n=%d"%(statistics.median(life),min(life),max(life),len(life)))
