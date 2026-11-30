"""Reapply / stacking rules: observed concurrency of same-type buffs vs MaxStacks/MaxOnTarget/MaxPerOwnerOnTarget,
and whether a spawn replaces (same-tick removal of) an older instance. Usage: python -I buff_reapply.py [--json out]"""
import sys,collections,os,json
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp()
def const(name,c):
    for i in ids_of(name):
        r=g.const(i,c)
        if r:
            try:return float(r[1])
            except:return r[1]
    return None
stats=collections.defaultdict(lambda:dict(n=0,replace=0,overlap_same_owner=0,overlap_other_owner=0,maxTarget=0,maxTargetOwner=0,wasStacks=0,maxStacksState=1))
for rep in REPLAYS:
    ents,ms=load(rep)
    bt=[en for en in ents if is_buff(en.ty) and "Target" in en.last]
    byTT=collections.defaultdict(list)
    for en in bt: byTT[(en.ty,en.last["Target"])].append(en)
    for (ty,tg),lst in byTT.items():
        s=stats[ty]
        lst.sort(key=lambda e:e.spawn)
        for en in lst:
            s["n"]+=1
            st=[v for _,v in en.hist.get("Stacks",[])]
            if st:s["maxStacksState"]=max(s["maxStacksState"],max(st))
            alive=[o for o in lst if o is not en and o.spawn<=en.spawn and (o.end is None or o.end>en.spawn)]
            same_tick=[o for o in lst if o is not en and o.end==en.spawn and o.spawn<en.spawn]
            if same_tick:s["replace"]+=1
            for o in alive:
                if o.last.get("Owner")==en.last.get("Owner"):s["overlap_same_owner"]+=1;break
            else:
                if alive:s["overlap_other_owner"]+=1
        # concurrency
        ev=sorted([(e.spawn,1) for e in lst]+[(e.end if e.end else 10**9,-1) for e in lst],key=lambda x:(x[0],x[1]))
        cur=0
        for _,d in ev:
            cur+=d;s["maxTarget"]=max(s["maxTarget"],cur)
out={}
print("%-30s %5s %6s %6s %6s | maxConcT | const MaxStacks/MaxOnTarget/MaxPerOwnerOnTarget | maxStacksState"%("type","n","repl","ovSame","ovOther"))
for ty,s in sorted(stats.items(),key=lambda kv:-kv[1]["n"])[:60]:
    c=(const(ty,"MaxStacks"),const(ty,"MaxOnTarget"),const(ty,"MaxPerOwnerOnTarget"))
    print("%-30s %5d %6d %6d %6d | %d | %s | %d"%(ty,s["n"],s["replace"],s["overlap_same_owner"],s["overlap_other_owner"],s["maxTarget"],c,s["maxStacksState"]))
    out[ty]=dict(s,consts=c)
if "--json" in sys.argv: json.dump(out,open(sys.argv[sys.argv.index("--json")+1],"w"),indent=1)
