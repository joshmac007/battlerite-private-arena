"""Check the one-sample cursor flick and exposed-spirit sequence on both peers."""
import math
import re
from itertools import groupby
from pathlib import Path

from verify_illaoi_kit import plateau, point, rows


def verify(run):
    run = Path(run)
    start = int((run / "walk-start.txt").read_text())
    logs, owners, report = [], set(), []
    for name in ("client-1", "client-2"):
        dest = run / name
        events = rows(dest / "illaoi-events.csv")
        logs.append(events)
        def one(action):
            found = [e for e in events if e["action"] == action and e["actor"] == "200"]
            assert len(found) == 1, (name, action, found)
            return found[0]
        line, anchor, swing, spent, impact = map(one, ("SpiritLine", "SpiritAnchor", "IdolStrike", "SpiritSpent", "IdolImpact"))
        tick = lambda e: int(e["tick"])
        assert start < tick(line) < tick(anchor) < tick(swing)
        assert tick(spent) == tick(impact) == tick(swing) + 10 < tick(anchor) + 120
        assert int(spent["flags"]) == 8 and int(impact["flags"]) == 0
        assert point(anchor) == point(spent) and math.dist(point(anchor), (2, 0)) < .2
        assert abs(int(line["heading"]) - 16384) < 800
        expected = math.atan2(point(anchor)[0]-point(swing)[0], point(anchor)[1]-point(swing)[1]) * 65536 / (2*math.pi)
        assert abs((int(swing["heading"])-expected+32768)%65536-32768)<4000
        track = rows(dest / "champion-positions.csv")
        owner = {int(s["controlled"]) for s in track}
        assert len(owner) == 1
        owners.update(owner)
        caster = plateau(track, 200, tick(swing)-5, tick(swing)+3)
        body = plateau(track, 202, tick(swing)-5, tick(swing)+3)
        assert math.dist(caster, point(line)) > .65 and caster[1] < -.2, caster
        gap = math.dist(body, point(anchor))
        assert gap > 2 and math.dist(caster, body) > 2.75, (caster, body, gap)
        vitals = rows(dest / "support-vitals.csv")
        def history(actor, key):
            return [v for v, _ in groupby(round(float(r[key])) for r in vitals if int(r["actor"])==actor and int(r["tick"])>=start)]
        assert history(202,"hp")==[190,182,174] and history(200,"energy")==[0,8,16]
        report.append(f"{name} saw a single eastward Spirit Line, a {math.dist(caster,point(line)):.2f}-unit sidestep and one swing at the spirit. Vesper was {gap:.2f} units from it and lost 8 health.")
    assert owners == {200,202}
    assert sorted(tuple(sorted(e.items())) for e in logs[0]) == sorted(tuple(sorted(e.items())) for e in logs[1])
    host = (run/"host.txt").read_text()
    edges = re.findall(r"Private input edge peer=0 actor=200 seq=(\d+) captured=(\d+) tick=(\d+) aim=([^}]+})[^\n]*?pressed=(Ability[12])(?:\r?$)", host, re.M)
    assert [e[-1] for e in edges] == ["Ability2", "Ability1"], edges
    assert int(edges[1][0]) > int(edges[0][0]) and all(abs(int(e[2])-int(e[1]))<=30 for e in edges)
    receipts = re.findall(r"Private cue receipts peer=(\d+) confirmed=(\d+) retries=(\d+)",host)
    assert {int(peer):int(count) for peer,count,_ in receipts} == {0:len(logs[0]),1:len(logs[1])}, receipts
    report.append("Both one-sample presses arrived as distinct private input edges with their original aim. Neither action fired twice.")
    return report
