import sys,json,itertools,collections
from pathlib import Path
sys.path.insert(0,str(Path('work/training-lab/multiplayer').resolve()))
from match import Match
from bots import SparringPartners
from roster import RITES
tuning=json.loads(Path('outputs/Vesper.json').read_text())
from dataclasses import replace
from roster import ROSTER
kit=ROSTER['nacre']
kit['primary']=replace(kit['primary'],power=int(sys.argv[1]))
kit['travel']=replace(kit['travel'],shield=int(sys.argv[2]))
scores=collections.Counter()
rates={c:{r:[0,0] for r in RITES[c]} for c in ('vesper','nacre')}
for idx,(v,n) in enumerate(itertools.product(itertools.combinations(RITES['vesper'],2),itertools.combinations(RITES['nacre'],2))):
 for swap in (False,True):
    g=Match(tuning,lambda _:None)
    ai=SparringPartners(0)
    order=[('vesper',v),('nacre',n)]
    if swap:order.reverse()
    ai.players=[g.join(c,c,r) for c,r in order]
    for i in range(5000):
        now=i*.04+idx*3.79
        ai.tick(g,now)
        g.tick(now,.04)
        if g.phase=='finished':break
    winner=next((p.champion for p in ai.players if p.score==2),'timeout')
    scores[winner]+=1
    for c,rs in order:
        for r in rs:
            rates[c][r][0]+=int(winner==c);rates[c][r][1]+=1
print(dict(scores),rates)
(Path('work/team-arena')/('balance-'+sys.argv[1]+'-'+sys.argv[2]+'.json')).write_text(json.dumps(dict(matches=dict(scores),rites=rates),indent=2))

