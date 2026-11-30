"""DoT tick schedule: Health decreases on the Target during Ignite (Duration 4.5, TickCount 4, Damage 2) and Barbs/HeartsBuff.
For each buff instance (not replaced early) lists tick offsets (from spawn) of Health changes on the target and their size.
Usage: python -I ticks_ignite.py <BuffType> [more]"""
import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
want=sys.argv[1:] or ["Ignite"]
for ty in want:
    off=collections.Counter();sizes=collections.Counter();n=0;cnt=collections.Counter()
    for rep in REPLAYS:
        ents,ms=load(rep)
        byid={(e.e,e.g):e for e in ents}
        for b in ents:
            if b.ty!=ty or b.end is None or "Target" not in b.last:continue
            d=b.hist.get("Duration",[(0,0)])[0][1]
            if (b.end-b.spawn)<0.9*d*30:continue   # lived (almost) its full Duration
            tg=byid.get(b.last["Target"])
            if tg is None or "Health" not in tg.hist:continue
            hh=[(t,v) for t,v in tg.hist["Health"] if b.spawn<=t<=b.end+1]
            prev=tg.val("Health",b.spawn-1)
            n+=1;c=0
            for t,v in hh:
                if prev is not None and v<prev-1e-6:
                    off[t-b.spawn]+=1;sizes[round(prev-v,2)]+=1;c+=1
                prev=v
            cnt[c]+=1
    print(ty,"instances (full-length):",n,"health-drop count per instance:",sorted(cnt.items()))
    print("  offsets (ticks from spawn):",sorted(off.items(),key=lambda kv:-kv[1])[:16])
    print("  drop sizes:",sizes.most_common(8))
