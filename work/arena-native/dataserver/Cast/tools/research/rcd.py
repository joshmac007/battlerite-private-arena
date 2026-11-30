import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
PAIRS=[('LunarStrikeAbility','LesserLunarStrikeAbility',12),('SpiritGuideAbility','SpiritGuideRecastAbility',8),('EvilClutchAbility','WhiplashAbility',8)]
for base,rec,cd in PAIRS:
    a=[];b=[];n=[]
    for rn,r in R.items():
        ms=r['ms']
        byown=collections.defaultdict(list)
        for e in r['spawns']:
            ab=e['f'].get('AbilityType')
            if ab in (base,rec) and 'Buff' not in e['type'] and e['type'] not in ('Knockback','Immobilize','LunarStrikePetrify','EffectEventSpell'):
                byown[e['f'].get('Owner')].append((e['t'],ab))
        for o,l in byown.items():
            l=sorted(set(l))
            for i,(t,ab) in enumerate(l):
                if ab!=base: continue
                nxt=[x for x in l[i+1:] if x[1]==base]
                if not nxt: continue
                t2=nxt[0][0]
                recs=[x for x in l[i+1:] if x[1]==rec and x[0]<t2]
                g=(ms[t2]-ms[t])/1000
                if recs: a.append((round(g,2), round((ms[t2]-ms[recs[0][0]])/1000,2)))
                else: n.append(round(g,2))
    print(base,'cd',cd,'with recast (base->base, recast->base) smallest:',sorted(a)[:6],' by recast gap:',sorted(a,key=lambda x:x[1])[:6],' no recast smallest:',sorted(n)[:6])
