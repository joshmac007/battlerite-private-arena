"""Buffs whose synced Duration changes in-life: (spawn, end, [(tick, Duration)...]). Usage: python -I durchg.py <Type> [n]"""
import sys,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
k=0
for rep in REPLAYS:
    ents,ms=load(rep)
    for b in ents:
        if b.ty==sys.argv[1] and len(b.hist.get("Duration",[]))>1:
            print(rep,b.e,"spawn",b.spawn,"end",b.end,"life",(b.end or 0)-b.spawn,"Duration hist",[(t-b.spawn,v) for t,v in b.hist["Duration"]][:6],"Stacks",[(t-b.spawn,v) for t,v in b.hist.get("Stacks",[])][:4]);k+=1
            if k>=int(sys.argv[2] if len(sys.argv)>2 else 4):sys.exit()
