"""Check independently sampled native state on both sides of a private match."""
import csv
import re
import math
from pathlib import Path

def samples(dest):
    path=dest/"champion-positions.csv"
    if not path.exists():
        return {}
    history={}
    for r in csv.DictReader(path.read_text().splitlines()):
        if None in r.values():
            continue
        tick,actor=int(r["tick"]),int(r["actor"])
        history.setdefault(tick,{})[actor]=(int(r["controlled"]),float(r["x"]),float(r["y"]))
    return {t:row for t,row in history.items() if set(row)=={200,202}}

def verify(run):
    start=int((run/"walk-start.txt").read_text())
    tracks=[samples(run/f"client-{i}") for i in (1,2)]
    same=sorted(set(tracks[0]).intersection(tracks[1]))
    assert same, "No common observed gameplay ticks"
    summaries=[]
    for track in tracks:
        owners={row[200][0] for row in track.values() if row[200][0] in {200,202}}
        assert len(owners)==1, owners
        assert all(row[202][0]==row[200][0] for row in track.values())
        summaries.append(owners.pop())
    assert set(summaries)=={200,202},summaries
    def near(t):
        found=[v for v in same if abs(v-(start+t))<=8]
        assert found,"No paired sample near "+str(start+t)
        return min(found,key=lambda v:abs(v-(start+t)))
    checks=[near(t) for t in (-18,65,155,185)]
    rows=[tracks[0][t] for t in checks]
    assert all(abs(tracks[0][t][a][k]-tracks[1][t][a][k])<.08 for t in checks for a in (200,202) for k in (1,2)), "Clients disagree on position"
    close=lambda a,b:max(abs(a[1]-b[1]),abs(a[2]-b[2]))<.12
    assert rows[1][200][1]<rows[0][200][1]-.5 and abs(rows[1][200][2]-rows[0][200][2])<.12,rows
    assert close(rows[1][202],rows[0][202]) and close(rows[2][200],rows[1][200]),rows
    assert rows[2][202][2]>rows[1][202][2]+.5 and abs(rows[2][202][1]-rows[1][202][1])<.12,rows
    assert all(close(rows[2][a],rows[3][a]) for a in (200,202)),rows
    pattern=r"World tick=(\d+) actor200=\{X:([^ ]+) Y:([^}]+)\} actor202=\{X:([^ ]+) Y:([^}]+)\}"
    server={int(t):tuple(map(float,(x,y,xx,yy))) for t,x,y,xx,yy in re.findall(pattern,(run/"host.txt").read_text())}
    for t,row in zip(checks,rows):
        k=min(server,key=lambda k:abs(t-k))
        assert abs(t-k)<=8 and max(abs(x-y) for x,y in zip(row[200][1:]+row[202][1:],server[k]))<.12,(t,row,server[k])
    for i,track in enumerate(tracks,1):
        rigs={200:[],202:[]}
        with (run/f"client-{i}"/"rig-positions.csv").open() as f:
            for r in csv.DictReader(f):
                a,t=int(r["actor"]),int(r["tick"])
                point=(float(r["rigX"]),float(r["rigY"]))
                assert math.dist(point,(float(r["nativeX"]),float(r["nativeY"])))<.001
                if t in track:
                    assert math.dist(point,track[t][a][1:])<.02
                    rigs[a].append(point)
        assert all(len(v)>=10 and max(math.dist(v[0],p) for p in v)>3.0 for v in rigs.values()), "Visible rigs did not follow both players"
    desc=[f"Client {n+1} controlled actor {a}/1." for n,a in enumerate(summaries)]
    desc.extend(f"Tick {t}: 200/1 at {row[200][1:]}, 202/1 at {row[202][1:]}" for t,row in zip(checks,rows))
    return desc
