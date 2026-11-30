import sys,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp()
for name in sys.argv[1:]:
    for i in ids_of(name):
        r=g.rows[i]
        print("==",name,i,r["Path"],"anc",[g.name(a) for a in g.ancestors(i)][:6])
        seen=set()
        for a in [i]+g.ancestors(i):
            for c in g.rows[a]["Constants"]:
                if c["Name"] in seen or c["ValueType"] in("EffectAsset","LocalizationAsset","SpriteAsset","ModelAsset","AnimationAsset"):continue
                seen.add(c["Name"])
                if a==i or a in (40,):print("   %s%s = %s (%s)"%("" if a==i else "[Buff] ",c["Name"],c["Value"][:60],c["ValueType"]))
        print("   states:",", ".join(s["Name"] for s in r["States"]))
