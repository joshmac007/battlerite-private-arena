import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
FAM={'Astronomer':('CrescentStrikeAbility','CrescentStrikeSecondAbility','CrescentStrikeChargedAbility'),'Paladin':('HammerOfJusticeAbility','HammerOfJusticeSecondAbility','HammerOfJusticeChargedAbility')}
tot=collections.Counter(); bad=[]
for rn,r in R.items():
    ms=r['ms']
    for c in [e for e in r['spawns'] if e['type'] in FAM]:
        cid='#%d'%c['idx']; fam=FAM[c['type']]
        # first Rage=1 tick (round start full) -> model starts there
        ups=r['upd'][(c['idx'],c['gen'])]
        start=None; casts=[]; ca=None
        for t,f in ups:
            pass
            if 'CastingAbilityType' in f and f['CastingAbilityType']!=ca:
                ca=f['CastingAbilityType']
                if ca in fam: casts.append((t,ca))
        fights=[e['t'] for e in r['spawns'] if e['type']=='Announcement_CountdownFight' and c['t']<=e['t']<(c.get('rm') or 10**9)]
        if not fights: continue
        start=fights[0]
        rel=[e['t'] for e in r['spawns'] if e['f'].get('Owner')==cid and e['f'].get('AbilityType')==fam[2] and e['type']!='Weaken' and 'Buff' not in e['type']]
        rel=sorted(set(rel))
        boosts=[e['t'] for e in r['spawns'] if e['f'].get('Owner')==cid and e['type']=='Knockback' and e['f'].get('AbilityType')=='PrismaticStrikeAbility']
        for t,ca in casts:
            if t<start: continue
            last=[x for x in rel if x<t]
            if not last or last[-1]<start: ready=True
            else:
                t0=last[-1]
                prog=(ms[t]-ms[t0])/1000.0 + 4.0*sum(1 for b in boosts if t0<b<=t)
                ready = prog>=8.0-0.034
            pred = fam[2] if ready else 'normal'
            act = fam[2] if ca==fam[2] else 'normal'
            tot[(c['type'],pred==act)]+=1
            if pred!=act: bad.append((rn,c['type'],t,ca,pred, round(prog,2) if last and last[-1]>=start else None))
print(tot)
for b in bad[:40]: print(b)
