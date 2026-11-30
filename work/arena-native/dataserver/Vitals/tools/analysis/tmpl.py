import os
import json,sys
d=json.load(open(os.environ.get('GAMEPLAY_JSON','gameplay.json'),encoding='utf-8'))
rows={r['Id']:r for r in d['GameObjects']}
byname={}
for r in d['GameObjects']:byname.setdefault(r['Name'],[]).append(r['Id'])
def show(i,depth=0):
    r=rows[i]
    print('  '*depth+f"[{i}] {r['Name']} path={r.get('Path')} bases={r['BaseTypes']}")
    for c in r['Constants']:print('  '*depth+'   C',c['Name'],c['ValueType'],str(c['Value'])[:80])
    for s in r['States']:print('  '*depth+'   S',s['Name'],{k:v for k,v in s.items() if k not in('Name','Description','Tags','Filters')})
for n in sys.argv[1:]:
    ids=[int(n)] if n.isdigit() else byname.get(n,[])
    for i in ids: show(i)
