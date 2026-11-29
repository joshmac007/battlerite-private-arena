"""Verify the full private Illaoi drill from two independent retail clients' observations."""
import csv
import math
from collections import Counter
from itertools import groupby
from pathlib import Path
from statistics import median


def rows(path):
    with path.open(newline="") as stream:
        return list(csv.DictReader(stream))


def point(row):
    return float(row["x"]), float(row["y"])


def plateau(samples, actor, low, high):
    points = [point(r) for r in samples if int(r["actor"]) == actor and low <= int(r["tick"]) <= high]
    assert len(points) >= 2, (actor, low, high, len(points))
    return tuple(median(axis) for axis in zip(*points))


def verify(run):
    run = Path(run)
    start = int((run / "walk-start.txt").read_text())
    dirs = [run / "client-1", run / "client-2"]
    logs = [rows(d / "illaoi-events.csv") for d in dirs]
    assert Counter(tuple(sorted(r.items())) for r in logs[0]) == Counter(tuple(sorted(r.items())) for r in logs[1]), "The clients received different ability events"
    events = logs[0]

    def casts(action, actor=200):
        return sorted((r for r in events if r["action"] == action and int(r["actor"]) == actor), key=lambda r:int(r["tick"]))

    def only(action):
        group = casts(action)
        assert len(group) == 1, (action, group)
        return group[0]

    def flags(action):
        return [int(r["flags"]) for r in casts(action)]

    def t(e):
        return int(e["tick"])

    wake = only("IdolsWake")
    assert t(only("WakeInner")) == t(wake) + 15 and flags("WakeInner") == [20]
    assert t(only("WakeOuter")) == t(wake) + 33 and flags("WakeOuter") == [0]
    anchors, links = casts("SpiritAnchor"), casts("SpiritSpent")
    assert flags("SpiritLine") == [80] and flags("SoulClaim") == [80]
    assert flags("SpiritAnchor") == flags("SpiritSpent") == [8,12]
    for cast, anchor, link in zip((only("SpiritLine"),only("SoulClaim")),anchors,links):
        windup = 9 if cast["action"] == "SpiritLine" else 11
        assert int(cast["duration"]) == windup
        assert t(cast)+windup <= t(anchor) <= t(cast)+windup+13 and t(anchor) < t(link) < t(anchor)+120
        assert point(anchor) == point(link) and int(anchor["duration"]) == 120
    for link in links:
        assert any(t(impact)==t(link) and int(impact["flags"])==0 for impact in casts("IdolImpact"))
    assert flags("IdolImpact").count(1) == 7, "Missing direct melee hits"

    q = only("IdolCall")
    wall = only("TentacleCall")
    assert t(q) == t(wall) and t(only("IdolSlam")) == t(q)+12 and t(only("TentacleSlam")) == t(q)+30
    assert any(t(anchor)==t(q) and point(anchor)==point(wall) and int(anchor["duration"])==240 for anchor in casts("WallAnchor"))
    step = only("BreakerStep")
    command, = [r for r in casts("LessonCall") if int(r["marks"]) == 0]
    slam, = [r for r in casts("LessonSlam") if int(r["marks"]) == 0]
    assert flags("BreakerStep") == [8] and int(step["duration"]) == 45
    assert t(q) < t(step) < t(q)+240 and t(command)==t(step) and t(slam)==t(command)+15
    assert point(command)==point(wall)==point(slam) and int(slam["flags"])&128
    vessel_calls = [r for r in casts("LessonCall") if int(r["marks"]) == 1]
    vessel_slams = [r for r in casts("LessonSlam") if int(r["marks"]) == 1]
    assert len(vessel_calls) == len(vessel_slams) and len(vessel_calls) <= len(links)
    for windup, contact in zip(vessel_calls, vessel_slams):
        assert t(contact) == t(windup)+18 and point(contact) == point(windup)
    extra_hits = sum(bool(int(r["flags"]) & 128) for r in vessel_slams)
    healing = casts("TentacleMend")
    contacts = {t(r) for r in [slam, *vessel_slams] if int(r["flags"]) & 128}
    assert {t(r) for r in healing} == contacts and all(int(r["flags"]) == 1 for r in healing)

    caught, counter = casts("BraceCaught"), casts("BraceCounter")
    assert flags("StoneBrace")==[16] and flags("DeepBrace")==[24]
    assert flags("BraceCaught")==flags("BraceCounter")==[8,8]
    assert len(casts("Chime",202))==3
    for brace, block, hit in zip((only("StoneBrace"),only("DeepBrace")),caught,counter):
        assert t(brace)<=t(block)<t(brace)+24 and t(hit)==t(block)+6
    assert abs(math.cos(2*math.pi*(int(only("StoneBrace")["heading"])-int(only("DeepBrace")["heading"]))/65536)+1)<.12

    pool, pull = only("Undertow"), only("UndertowPull")
    assert flags("Undertow")==[20] and flags("UndertowPull")==[6] and t(pull)==t(pool)+15
    owners=set()
    summaries=[]
    for dest in dirs:
        types=rows(dest/"champion-types.csv")
        assert {int(r["actor"]):int(r["type"]) for r in types} == {200:1937802518,202:1937802501}
        owner={int(r["controlled"]) for r in types}
        assert len(owner)==1
        owners.update(owner)
        if (dest/"roster-result.txt").is_file():
            roster=(dest/"roster-result.txt").read_text()
            bar=[1937802519,1937802521,1937802522,1937802520,1937802523,1937802524,1937802525]
            assert all(f"1937802518.slot{i}={ability}" in roster for i,ability in enumerate(bar,1))
            assert all(f"{i}.{field}={target}" in roster for i,field,target in (
                (1937802521,"EXAbility",1937802526),(1937802523,"EXAbility",1937802527),
                (1937802528,"AbilityType",1937802521),(1937802529,"AbilityType",1937802522),
                (1937802530,"AbilityType",1937802523),(1937802531,"AbilityType",1937802524)))
            assert "error=" not in roster
        vitals=rows(dest/"support-vitals.csv")
        def history(actor,key):
            values=[round(float(r[key])) for r in vitals if int(r["actor"])==actor and int(r["tick"])>=start]
            return [k for k,_ in groupby(values)]
        assert history(200,"energy")==[100,0,8,16,24,32,40,48,56,64,72,80,55,63,38,13],history(200,"energy")
        assert history(200,"hp")==[190,182,*range(183,184+extra_hits)],history(200,"hp")
        hp=history(202,"hp")
        assert hp[:4]==[190,170,162,154] and hp[-1]==18-10*extra_hits and all(b<a for a,b in zip(hp,hp[1:])),hp

        positions=rows(dest/"champion-positions.csv")
        home=plateau(positions,200,t(step)-15,t(step)-5)
        landed=plateau(positions,200,t(step)+9,t(step)+19)
        dash_distance=math.dist(home,landed)
        # The locally controlled unit resolves native body separation after
        # the server dash. The other client reads the actual replicated origin.
        if owner == {202}:
            assert 4.44 <= dash_distance <= 4.56 and math.dist(landed,point(step))<.10,(home,landed,dash_distance)
        else:
            assert 4.2 <= dash_distance <= 5.05 and math.dist(landed,point(step))<.55,(home,landed,dash_distance)
        for anchor, link in zip(anchors,links):
            enemy=plateau(positions,202,t(link)-4,t(link)+4)
            assert math.dist(enemy,point(anchor))>1.7,(enemy,point(anchor))
        before=plateau(positions,202,t(pool)-10,t(pool)-2)
        after=plateau(positions,202,t(pull)+8,t(pull)+18)
        pool_distance=math.dist(before,point(pool))
        pulled=math.dist(before,after)
        assert 1.5 < pool_distance < 2.01 and 1.42 < pulled < 1.58 and math.dist(after,point(pool))<.55,(before,after,point(pool))
        view="local prediction" if owner=={200} else "remote replication"
        summaries.append(f"{dest.name} measured {dash_distance:.2f} units for Breaker Step ({view}) and a {pulled:.2f}-unit pull from {pool_distance:.2f} units off center.")
    assert owners=={200,202}
    return summaries + [f"Both clients observed two spirit links, the commanded wall slam, {extra_hits} Vessel hits and both guard counters. Illaoi finished at {183+extra_hits} health and 13 energy. Vesper finished at {18-10*extra_hits} health."]
