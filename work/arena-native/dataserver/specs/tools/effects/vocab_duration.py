"""For each buff spawn: which constant of its AbilityType object (inherited lookup) equals the synced Duration / SlowFactor?
Tallies (buffType, constantName) pairs, n and share. Usage: python -I vocab_duration.py [--json out]"""
import sys,collections,os,json,re
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp()
def allconsts(i):
    out={}
    for a in [i]+g.ancestors(i):
        for c in g.rows[a]["Constants"]:
            if c["Name"] not in out and c["ValueType"] in("Float","Int"):
                try:out[c["Name"]]=float(c["Value"])
                except:pass
    return out
cache={}
_f={}
def folder(path):
    if not _f:
        for r in g.rows.values():_f.setdefault(r['Path'],[]).append(r['Id'])
    return _f.get(path,[])
def consts(i):
    if i not in cache:cache[i]=allconsts(i)
    return cache[i]
tally=collections.defaultdict(collections.Counter);tot=collections.Counter();noabil=collections.Counter()
field=sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith("--") else "Duration"
for rep in REPLAYS:
    ents,ms=load(rep)
    for en in ents:
        if not is_buff(en.ty) or field not in en.last: continue
        v=en.hist[field][0][1]
        at=en.last.get("AbilityType")
        m=re.match(r"\{(-?\d+)\}",at) if isinstance(at,str) else None
        tot[en.ty]+=1
        if not m or int(m.group(1)) not in g.rows:noabil[en.ty]+=1;continue
        i=int(m.group(1))
        path=g.rows[i]["Path"]
        hit=set()
        for j in folder(path)+g.byname.get(en.ty,[]):
            for k,x in consts(j).items():
                if abs(x-v)<1e-3 and v!=0 and (j in g.byname.get(en.ty,[]) or g.rows[j]["Name"]!=g.rows[i]["Name"] or True):hit.add((g.rows[j]["Name"] if j in g.byname.get(en.ty,[]) else "~folder")+"."+k)
        for k in hit:tally[en.ty][k]+=1
        if not hit:tally[en.ty]["<none>"]+=1
for ty,c in sorted(tally.items(),key=lambda kv:-tot[kv[0]])[:45]:
    print("%-28s n=%3d noAbilityType=%d  %s"%(ty,tot[ty],noabil[ty],c.most_common(6)))
