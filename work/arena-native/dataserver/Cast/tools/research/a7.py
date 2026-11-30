import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
rows=collections.defaultdict(list)
for rn,r in R.items():
    ms=r['ms']
    # releases: spawns with AbilityType, owner
    for b in r['spawns']:
        if b['type'] not in ('RecastBuff','SpiritGuideRecastBuff','SoulTransferRecastBuff'): continue
        own=b['f'].get('Owner'); ab=b['f'].get('AbilityType'); recab=b['f'].get('RecastAbility'); dur=float(b['f'].get('Duration','nan'))
        # source release = latest spawn by owner with AbilityType==ab, tick<=b.t, not a buff
        src=[e for e in r['spawns'] if e['f'].get('Owner')==own and e['f'].get('AbilityType')==ab and e['t']<=b['t'] and e is not b and 'Recast' not in e['type']]
        src=max(src,key=lambda e:e['t']) if src else None
        # recast release: spawn with AbilityType==recab by owner within [b.t, rm+3]
        rm=b.get('rm')
        rc=[e for e in r['spawns'] if e['f'].get('Owner')==own and e['f'].get('AbilityType')==recab and b['t']<=e['t']<=(rm or 10**9)+3]
        rc=min(rc,key=lambda e:e['t']) if rc else None
        # owner champ casting type at rm
        rows[(b['type'],ab)].append(dict(src=(b['t']-src['t'], src['type']) if src else None, life=(rm-b['t']) if rm else None, lifems=(ms[rm]-ms[b['t']]) if rm else None, dur=dur, recast=(rc['t']-b['t'], rc['t']-(rm or 0)) if rc else None, slot=b['f'].get('RecastSlotId'), recab=recab))
for k,v in rows.items():
    print('==',k,len(v),'recastAbility',collections.Counter(x['recab'] for x in v),'slot',collections.Counter(x['slot'] for x in v),'dur',collections.Counter(x['dur'] for x in v))
    print('  spawn-src', collections.Counter(x['src'] for x in v).most_common(6))
    print('  recast used', sum(1 for x in v if x['recast']), ' rel(spawn, rm):', collections.Counter(x['recast'] for x in v if x['recast']).most_common(12))
    print('  life (unused):', collections.Counter((x['life'],round(x['lifems']/1000,2)) for x in v if not x['recast'] and x['life']).most_common(8))
    print('  life (used):', collections.Counter(x['life'] for x in v if x['recast']).most_common(12))
