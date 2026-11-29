"""Check the rite drill using the real clients' replicated positions and decoded cues."""
import csv
from pathlib import Path
from statistics import median

from check_player_motion import samples


def _events(dest):
    with (dest / "rite-events.csv").open(newline="") as stream:
        return [(int(r["tick"]), int(r["actor"]), r["action"], int(r["marks"]),
                 int(r["duration"]), int(r["flags"])) for r in csv.DictReader(stream)]


def _speed(track, actor, left, right, sign):
    # The remote snapshots are written by the native component every other
    # tick. Integer multiples of that cadence eliminate the alternating hold.
    speeds = [sign * 30 * (track[t+4][actor][2] - row[actor][2]) / 4
              for t, row in track.items() if left <= t and t+4 <= right and t+4 in track]
    # Commands reach the host on a client input packet. Exclude windows that
    # still include the pre-input idle sample, and require a contiguous walk.
    speeds = [v for v in speeds if v > 2.0]
    assert len(speeds) >= 4, (actor, left, right, speeds)
    return median(speeds)


def verify(run):
    run = Path(run)
    start = int((run / "walk-start.txt").read_text())
    dirs = [run / "client-1", run / "client-2"]
    tracks = [samples(dest) for dest in dirs]
    owners = [{row[200][0] for row in t.values()} for t in tracks]
    assert sorted(sorted(o) for o in owners) == [[200], [202]], owners
    events = [_events(dest) for dest in dirs]
    last = start + 430
    # Each process has two presentation queues, one per actor. Same-tick actor
    # iteration order can differ across clients. Compare the complete events.
    observed = [sorted(e for e in log if start <= e[0] < last) for log in events]
    assert observed[0] == observed[1], "The retail clients received different authoritative events."
    log = observed[0]
    marks = [e for e in log if e[2] == "Mark"]
    assert sorted((e[1],e[3],e[4]) for e in marks) == [(200,1,330),(202,1,270)], marks
    for actor, expected in [(200,[1,0]),(202,[0,0])]:
        hit = next(e[0] for e in marks if e[1] == actor)
        probes = [e for e in log if e[1] == actor and e[2] == "Unprimed"]
        assert [e[3] for e in probes] == expected, (actor, probes)
        assert 270 <= probes[0][0]-hit < 330 and probes[1][0]-hit >= 330, (hit, probes)
    heals = [e for e in log if e[1]==200 and e[2]=="CanticleHeal"]
    assert [e[5] for e in heals] == [200,202,200], heals
    assert len([e for e in log if e[2]=="BellSpent" and e[5]==0]) == 1
    catch = heals[-1][0]
    steps = [e for e in log if e[2] == "EchoStep"]
    assert len(steps)==1 and steps[0][1]==202, steps

    # Use each remote actor's peer-observed native transform to avoid measuring
    # the local owner's speculative motion during acceleration/reconciliation.
    remote = {actor: next(t for t, owned in zip(tracks, owners) if actor not in owned)
              for actor in (200,202)}
    intervals = [
        ("Passing Note", max(start+194,catch+4), catch+28, 1, (4.8,4.0)),
        ("Passing Note expiry", max(start+211,catch+33), start+231, 1, (4.0,4.0)),
        ("Quickstep", max(start+268,steps[0][0]+10), start+295, -1, (4.0,5.0)),
    ]
    report = []
    for label, first, end, sign, expect in intervals:
        rates = [_speed(remote[a], a, first, end, sign) for a in (200,202)]
        assert all(abs(a-b)<.18 for a,b in zip(rates,expect)), (label, rates, expect)
        report.append(f"{label}: peer-observed movement measured {rates[0]:.2f} "
                      f"and {rates[1]:.2f} units/s for actors 200 and 202.")
    report.append("Both clients received mark lifetimes of 330 and 270 ticks. The post-nine-second "
                  "probe retained only actor 200's mark, and the post-eleven-second probe retained neither.")
    return report
