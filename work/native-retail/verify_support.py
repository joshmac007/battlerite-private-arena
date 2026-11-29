"""Verify the two real clients' observed champion health, energy and support cues."""
import csv
import re
from pathlib import Path


def verify(run):
    run = Path(run)
    start = int((run / "walk-start.txt").read_text())
    host = (run / "host.txt").read_text()
    hits = [(int(actor), int(tick) - start, int(loss)) for actor, tick, loss in
            re.findall(r"Sparring hit actor=(\d+) tick=(\d+) loss=(\d+)", host)]
    assert [hit for hit in hits if hit[1] < 500] == [
        (200, 30, 22), (202, 135, 6), (200, 240, 22), (200, 450, 2)
    ], hits
    assert f"Sparring impact target=202 tick={start+345} connected=False" in host
    # Read each action from the champion's game state after network application.
    # Plateaus avoid depending on which tick in a render frame applies the snapshot.
    plateaus = [
        (2, 25, (190, 50), (190, 0)),
        (40, 95, (168, 50), (190, 0)),
        (138, 145, (168, 50), (184, 0)),
        (193, 207, (186, 25), (190, 0)),
        (250, 310, (164, 25), (190, 0)),
        (355, 410, (164, 25), (190, 0)),
        (459, 500, (162, 0), (190, 0)),
    ]
    owners = set()
    report = []
    for client in range(1, 3):
        dest = run / f"client-{client}"
        observed = {}
        controlled = set()
        with (dest / "support-vitals.csv").open(newline="") as stream:
            for row in csv.DictReader(stream):
                controlled.add(int(row["controlled"]))
                actors = observed.setdefault(int(row["tick"]) - start, {})
                actors[int(row["actor"])] = (float(row["hp"]), float(row["energy"]))
        assert len(controlled) == 1, controlled
        owners.update(controlled)
        for first, last, a, b in plateaus:
            states = [state for age, state in observed.items() if first <= age <= last]
            assert states and all(s == {200: a, 202: b} for s in states), (client, first, states)
        cues = (dest / "art-runtime.txt").read_text()
        assert "presentation error=" not in cues
        events = re.findall(r"cue=(\w+) actor=(\d+)/1 role=(?:local|remote) tick=(\d+)", cues)
        names = [name for name, actor, tick in events if int(actor)==200 and 0 <= int(tick)-start <= 500]
        for name, count in {"Hush": 1, "BellDrop": 2, "Canticle": 1, "BellSpent": 1,
                            "CanticleHeal": 3, "Sanctuary": 1}.items():
            assert names.count(name) == count, (client, name, names)
        all_names = [name for name, _, tick in events if 0 <= int(tick)-start <= 500]
        assert all_names.count("DummyWindup") == 5 and all_names.count("DummyImpact") == 5, (client, all_names)
        report.append(f"Client {client} observed Hush absorb 16, a charged Canticle return heal 10, "
                      "a dodged telegraph, and Sanctuary absorb 20 from the linked ally.")
    assert owners == {200,202}, owners
    return report
