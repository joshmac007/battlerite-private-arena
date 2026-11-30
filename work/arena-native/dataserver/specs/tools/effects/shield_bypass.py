"""Health drops while Shield stays untouched: which buffs were active on the victim? Usage: python -I shield_bypass.py"""
import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
cnt=collections.Counter();tot=0;sizes=collections.Counter()
for rep in REPLAYS:
    ents,ms=load(rep)
    buffs=[b for b in ents if is_buff(b.ty) and "Target" in b.last]
    for c in ents:
        if not("Health" in c.last and "Shield" in c.hist):continue
        hp=None
        for t in sorted(set(t for t,_ in c.hist["Health"])):
            h=c.val("Health",t);s=c.val("Shield",t) or 0;sp=c.val("Shield",t-1) or 0
            if hp is not None and hp-h>1e-6 and sp>1e-6 and s>=sp-1e-6:
                tot+=1;sizes[round(hp-h,2)]+=1
                for b in buffs:
                    if b.last["Target"]==(c.e,c.g) and b.spawn<=t<=(b.end or 10**9) and b.ty not in("ArenaInventoryManagerBuff","RoundFinishedCC"):cnt[b.ty]+=1
            hp=h
print("events",tot,"sizes",sizes.most_common(6));print(cnt.most_common(12))
