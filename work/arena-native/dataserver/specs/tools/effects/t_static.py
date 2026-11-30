import sys,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
ents=[x for r in REPLAYS for x in load(r)[0]]
n=0
for en in ents:
    if en.ty==sys.argv[1] and (len(en.hist.get("Stacks",[]))>0 or len(sys.argv)>2):
        print(en.e,en.g,"spawn",en.spawn,"end",en.end,{k:v[:6] for k,v in en.hist.items()})
        n+=1
        if n>6:break
