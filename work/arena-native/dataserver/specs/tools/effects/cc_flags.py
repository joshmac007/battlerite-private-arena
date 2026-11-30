"""Distribution of Buff-template CC classification constants: ResistanceTypeFlag, CCBarType, BuffResistanceFlags, Level, CanBeDispelled.
Usage: python -I cc_flags.py"""
import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp()
tab=collections.defaultdict(list)
for i,r in g.rows.items():
    if 40 in g.ancestors(i) or i==40:
        c=g.const(i,"ResistanceTypeFlag")
        tab[c[1].split()[-1] if c else "?"].append(r["Name"])
print("ResistanceTypeFlag value -> count, examples (all Buff descendants, %d rows)"%sum(len(v) for v in tab.values()))
for k,v in sorted(tab.items(),key=lambda kv:-len(kv[1])):print("  %6s %4d  %s"%(k,len(v),sorted(set(v))[:8]))
for cname in ("Level","CanBeDispelled","DestroyOnDamage","MaxStacks","MaxPerOwnerOnTarget","MaxOnTarget","BuffResistanceFlags","BuffResistanceValue"):
    c=collections.Counter()
    for i,r in g.rows.items():
        if 40 in g.ancestors(i):
            x=g.const(i,cname);c[x[1] if x else None]+=1
    print(cname,c.most_common(8))
# DispelLevel / RemoveFlags consumers
import re
for nm in ("DispelLevel","RemoveFlags","BuffResistanceFlags","BuffResistanceValue","ShieldAmount","ShieldValue","DebuffShield"):
    vals=collections.Counter();n=0
    for r in g.rows.values():
        for c in r["Constants"]:
            if c["Name"]==nm:n+=1;vals[c["Value"][:30]]+=1
    print(nm,"objects:",n,vals.most_common(6))
