"""MovementSpeed vs active buffs on the character. For each character, forward-fill MovementSpeed, list active buff types
(spawn<=t<removal) on it, and tabulate (champion, active set) -> distinct MovementSpeed values (ratio to the champion's
no-buff speed). Usage: python -I movespeed.py [--json out]"""
import sys,collections,os,json
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp()
def isChar(name):
    return any("Characters" in g.rows[i]["Path"] and g.is_ability(i)==False and 363090753 in g.ancestors(i) for i in ids_of(name)) 
def cvals(name):
    for i in ids_of(name):
        out={}
        for c in ("SlowFactor","HasteFactor","WeakenFactor","FortifyFactor","DamageReduction","SpeedFactor","SpeedModifier","DebuffFactor","EmpowerFactor","Factor","MaxHaste","BuffType","DebuffType"):
            r=g.const(i,c)
            if r:out[c]=r[1]
        return out
    return {}
rows=collections.defaultdict(lambda:collections.defaultdict(collections.Counter))
for rep in REPLAYS:
    ents,ms=load(rep)
    chars=[en for en in ents if "MovementSpeed" in en.hist or ("MaxHealth" in en.last)]
    chars=[en for en in ents if "MovementSpeed" in en.hist and "Health" in en.last]
    buffs=[en for en in ents if is_buff(en.ty) and "Target" in en.last]
    bytgt=collections.defaultdict(list)
    for b in buffs:bytgt[b.last["Target"]].append(b)
    for c in chars:
        ev=bytgt.get((c.e,c.g),[])
        t_end=c.end or max(ms)
        ms_hist=c.hist["MovementSpeed"]
        # per tick sample
        mi=0;cur=3.75
        pass
        for t in range(c.spawn,t_end,1):
            while mi<len(ms_hist) and ms_hist[mi][0]<=t:cur=ms_hist[mi][1];mi+=1
            act=tuple(sorted(set(b.ty for b in ev if b.spawn<=t and (b.end is None or b.end>t))))
            rows[c.ty][act][round(cur,3)]+=1
out={}
for ty,d in rows.items():
    base=max(d[()].items(),key=lambda kv:kv[1])[0] if () in d else None
    out[ty]={"base":base,"sets":{"+".join(k) or "-":dict(v) for k,v in d.items()}}
    print("==",ty,"base(no buffs, mode)=",base)
    for k,v in sorted(d.items(),key=lambda kv:-sum(kv[1].values()))[:12]:
        print("   %-50s %s"%("+".join(k) or "-",dict(v.most_common(4))))
if "--json" in sys.argv: json.dump(out,open(sys.argv[sys.argv.index("--json")+1],"w"),indent=1)
