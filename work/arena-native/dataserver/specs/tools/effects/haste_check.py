"""MovementSpeed ratio for a given buff alone and with Ignite (non-casting, non-mounted). Usage: python -I haste_check.py <BuffType>..."""
import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
AMB={"ArenaInventoryManagerBuff","RoundFinishedCC","HideCharacterBuff","SpawnSummonBuff"}
want=set(sys.argv[1:])
out=collections.defaultdict(collections.Counter)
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
            act={b.ty for b in lst if b.spawn<=t<(b.end or 10**9)}-AMB
            if not act and not c.val("IsCasting",t) and not c.val("IsPostCasting",t):clean[c.val("MovementSpeed",t) or 3.75]+=1
        cl=[v for v,n in clean.most_common() if v!=3.75 or len(clean)==1]
        if not cl:continue
        base=cl[0]
        for t in range(c.spawn,end):
            if c.val("IsCasting",t) or c.val("IsPostCasting",t):continue
            act={b.ty for b in lst if b.spawn<=t<(b.end or 10**9)}-AMB
            for w in want:
                if w in act and act<=want|{"Ignite"}:
                    out[(w,"+Ignite" if "Ignite" in act else "")][(round((c.val("MovementSpeed",t) or 3.75)/base,3),base)]+=1
for k,v in out.items():print(k,v.most_common(5))
