"""Does application order matter for Ignite(-10%) + Slow(x)? For ticks with exactly Ignite and one Slow (non-casting), compare observed MovementSpeed
with 'MBA then Multiplicative' (base*(1-0.1)*(1-sf)) and with 'Multiplicative then MBA' ((base*(1-sf)) - 0.1*base), split by which buff spawned first.
Usage: python -I order_check.py"""
import sys,collections,os,math
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
AMB={"ArenaInventoryManagerBuff","RoundFinishedCC","HideCharacterBuff","SpawnSummonBuff"}
def q(x):return math.floor(x*100+1e-9)/100
res=collections.Counter()
for rep in REPLAYS:
    ents,ms=load(rep)
    bytgt=collections.defaultdict(list)
    for b in ents:
        if is_buff(b.ty) and "Target" in b.last:bytgt[b.last["Target"]].append(b)
    for c in ents:
        if not("MovementSpeed" in c.hist and "Health" in c.last):continue
        lst=bytgt.get((c.e,c.g),[]);end=c.end or max(ms)
        clean=collections.Counter()
        for t in range(c.spawn,end):
            if not({b.ty for b in lst if b.spawn<=t<(b.end or 10**9)}-AMB) and not c.val("IsCasting",t) and not c.val("IsPostCasting",t):clean[c.val("MovementSpeed",t) or 3.75]+=1
        cl=[v for v,n in clean.most_common() if v!=3.75 or len(clean)==1]
        if not cl:continue
        base=cl[0]
        for t in range(c.spawn+1,end):
            if c.val("IsCasting",t) or c.val("IsPostCasting",t):continue
            act=[b for b in lst if b.spawn<=t-1 and t<(b.end or 10**9) and b.ty not in AMB]
            ig=[b for b in act if b.ty=="Ignite"];sl=[b for b in act if b.ty=="Slow"]
            if len(act)==2 and len(ig)==1 and len(sl)==1:
                sf=sl[0].last["SlowFactor"];obs=c.val("MovementSpeed",t)
                a=q(base*0.9*(1-sf));b2=q(base*(1-sf)-0.1*base);add=q(base*(1-sf-0.1))
                first="Ignite first" if ig[0].spawn<=sl[0].spawn else "Slow first"
                res[(first,"obs==MBA-then-Mult" if abs(obs-a)<1e-6 else "other")]+=1
                res[(first,"obs==additive" if abs(obs-add)<1e-6 else "obs!=additive")]+=1
for k,v in sorted(res.items()):print(k,v)
