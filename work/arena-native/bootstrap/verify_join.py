"""Verify each real private client's independently controlled stock hero and native Arena state."""
from pathlib import Path
import csv
import math
import re
import sys


def verify(run):
    expected = [tuple(map(float, row.split(','))) for row in (run/'seats.csv').read_text().splitlines()]
    ids = [int(row[0]) for row in expected]
    start = int((run/'go.txt').read_text())
    host = {}
    for row in csv.reader((run/'host.csv').open()):
        host[int(row[0])] = {a: tuple(map(float,row[1+2*i:3+2*i])) for i,a in enumerate(ids)}
    result, owners = [], set()
    for client in sorted(run.glob('client-*')):
        observed = {}
        controlled = set()
        for tick, own, actor, typ, team, x, y, health in csv.reader((client/'native.csv').open()):
            t, actor = int(tick), int(actor)
            if start-12 <= t <= start+36*len(ids)+45:
                observed.setdefault(t,{})[actor] = (float(x),float(y))
                controlled.add(int(own))
        assert len(controlled) == 1,(client,controlled)
        owner = controlled.pop()
        assert owner in ids and owner not in owners,(client,owner)
        owners.add(owner)
        n = len(ids)
        checks=[]
        for step in range(n+1):
            if step==0:
                target=start-9
            else:
                # Each client samples native controls at its own render rate.
                # Locate its last authoritative movement within the assigned
                # input window before comparing a settled rendered position.
                actor=ids[step-1]
                window=start+36*(step-1)
                host_ticks=sorted(host)
                moved=[b for a,b in zip(host_ticks,host_ticks[1:]) if
                       window-3<=b<window+39 and math.dist(host[b][actor],host[a][actor])>.03]
                assert moved and moved[-1]<window+39,(actor,window,moved)
                target=moved[-1]+6
            t = min((t for t in observed if t in host and set(observed[t])==set(ids)),key=lambda t:abs(t-target))
            assert abs(t-target)<=6,(client,target,t)
            differences=[math.dist(host[t][a],observed[t][a]) for a in ids]
            assert max(differences)<.12,(client,t,ids[differences.index(max(differences))],max(differences))
            checks.append(t)
        for i,a in enumerate(ids):
            before,after=(observed[t] for t in checks[i:i+2])
            assert math.dist(before[a],after[a])>.70,(client,a,before[a],after[a])
            refs=[b for b in ids if b!=a]
            assert max(math.dist(before[b],after[b]) for b in refs)<.15,(client,a,refs)
        rounds=(client/'rounds.txt').read_text()
        assert 'CurrentRound=1 RoundsToWin=3 TeamSize='+str(n//2)+' Team1Score=0 Team2Score=0 IsMatchStarted=True KeepEverythingAtSpawn=False' in rounds
        assert 'CurrentRound=2 RoundsToWin=3 TeamSize='+str(n//2)+' Team1Score=1 Team2Score=0 IsMatchStarted=True KeepEverythingAtSpawn=True' in rounds
        invalid=(client/'client.log').read_text(errors='ignore').count('Failed to GetTypeId for game object { Id: 0 Gen: 0}')
        assert invalid==0,(client,'native prediction references an unset object',invalid)
        result.append(f'{client.name} owned {owner}/1; all {n} movements independently observed and settled within 0.12 world units; Fighting, score 1-0 and next round verified.')
    assert set(ids)==owners,owners
    return result


if __name__ == '__main__':
    print('\n'.join(verify(Path(sys.argv[1]))))
