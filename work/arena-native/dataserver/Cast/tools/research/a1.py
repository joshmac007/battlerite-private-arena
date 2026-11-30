import sys; sys.path.insert(0,'.')
from load import load
R=load()
for rn,r in R.items():
    champs={e['idx']:e for e in r['spawns'] if e['type'] in ('Astronomer','Paladin')}
    for e in r['spawns']:
        if e['type'] in ('Astronomer','Paladin'): print(rn,'champ',e['type'],e['idx'],e['t'],e.get('rm'))
    break
