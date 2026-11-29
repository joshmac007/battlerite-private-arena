"""Check overlap-safe and clear-through Breaker Step in two actual client worlds."""
import math
from collections import Counter
from itertools import groupby
from pathlib import Path

from verify_illaoi_kit import rows, plateau, point


def verify(run):
    run = Path(run)
    start = int((run / "walk-start.txt").read_text())
    views = [run / "client-1", run / "client-2"]
    logs = [rows(view / "illaoi-events.csv") for view in views]
    assert Counter(tuple(sorted(e.items())) for e in logs[0]) == Counter(tuple(sorted(e.items())) for e in logs[1]), "Different dash events"
    steps = sorted((e for e in logs[0] if e["action"] == "BreakerStep"), key=lambda e:int(e["tick"]))
    assert [(int(e["actor"]),int(e["flags"])) for e in steps] == [(200,8),(200,8)], steps
    assert 120 <= int(steps[1]["tick"])-int(steps[0]["tick"]) <= 170
    assert abs(float(steps[0]["x"])-.98)<.03 and abs(float(steps[1]["x"])-4.43)<.04, steps
    owners = set()
    report = []
    for dest in views:
        positions = rows(dest / "champion-positions.csv")
        owner = {int(r["controlled"]) for r in positions}
        assert len(owner)==1
        owners.update(owner)
        types=rows(dest / "champion-types.csv")
        assert {int(r["actor"]):int(r["type"]) for r in types}=={200:1937802518,202:1937802501}
        vitals = rows(dest / "support-vitals.csv")
        def history(actor, key):
            return [k for k,_ in groupby(round(float(r[key])) for r in vitals if int(r["actor"])==actor and int(r["tick"])>=start)]
        assert history(202,"hp")==[190,182,174] and history(200,"hp")==[190], history(202,"hp")
        # This drill begins at zero energy; each damaging step earns 8.
        assert history(200,"energy")==[0,8,16], history(200,"energy")
        for index,event in enumerate(steps):
            tick=int(event["tick"])
            before=plateau(positions,200,tick-12,tick-4)
            after=plateau(positions,200,tick+10,tick+24)
            enemy=plateau(positions,202,tick+10,tick+24)
            assert math.dist(after,point(event))<.04 and math.dist(enemy,(2,0))<.04,(after,enemy,event)
            gap=math.dist(after,enemy)
            if index==0:
                assert after[0]<enemy[0] and abs(gap-1.02)<.04 and math.dist(before,(0,0))<.04,(after,enemy,gap)
            else:
                assert before[0]<enemy[0]<after[0] and abs(math.dist(before,after)-3.45)<.04,(before,enemy,after)
            detail=f"stopped {gap:.2f} units short of Vesper" if index==0 else f"traveled {math.dist(before,after):.2f} units through Vesper"
            report.append(f"{dest.name} observed Illaoi {detail} and deal 8 damage.")
    assert owners=={200,202}
    return report
