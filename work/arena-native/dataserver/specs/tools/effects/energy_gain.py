"""Energy gain on hit: for each champion, positive Energy deltas on ticks where the
character's own Damage stat rose (it just dealt damage), tallied against the EnergyGain
constants of that champion kit (Path Characters/<Champ>/...). Usage: python -I energy_gain.py"""
import sys,collections,os,re
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp()
eg=collections.defaultdict(lambda:collections.defaultdict(list))
for r in g.rows.values():
    m=re.match(r"Characters[\\/]([^\\/]+)",r["Path"])
    if not m:continue
    for c in r["Constants"]:
        if c["Name"]=="EnergyGain":
            try:eg[m.group(1)][float(c["Value"])].append(r["Name"])
            except:pass
dm=collections.defaultdict(collections.Counter);tot=collections.Counter()
for rep in REPLAYS:
    ents,ms=load(rep)
    for c in ents:
        if "Energy" not in c.hist or "Damage" not in c.hist:continue
        dts={t for t,_ in c.hist["Damage"]}
        dprev=0.0;rise=set()
        for t,v in c.hist["Damage"]:
            if v>dprev+1e-6:rise.add(t)
            dprev=v
        eprev=0.0
        for t,v in c.hist["Energy"]:
            if v>eprev+1e-6 and t in rise:
                dm[c.ty][round(v-eprev,2)]+=1;tot[c.ty]+=1
            eprev=v
for ty in sorted(dm,key=lambda k:-tot[k])[:12]:
    known=eg.get(ty,{})
    top=dm[ty].most_common(6)
    print("%-12s events=%3d top deltas=%s"%(ty,tot[ty],top))
    print("             EnergyGain constants in kit: %s"%sorted(((k,len(v)) for k,v in known.items()),key=lambda x:-x[1])[:8])
    hit=sum(n for d,n in dm[ty].items() if d in known);print("             share of rise-ticks whose delta equals a kit EnergyGain value: %.2f"%(hit/tot[ty]))
