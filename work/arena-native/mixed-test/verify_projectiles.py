import csv
from pathlib import Path
import re
import sys


def check(ok, message):
    if not ok:
        raise ValueError(message)


def verify(folder):
    host = (folder/"host.txt").read_text()
    fight = int(re.search(r"Arena tick=(\d+) phase=Fighting round=1", host)[1])
    fog = int(re.search(r"Arena tick=(\d+) phase=SuddenDeath round=1", host)[1])
    attacks = [int(x) for x in re.findall(r"Input tick=(\d+) seat=1 pressed=[^\n]*Ability2", host) if fight <= int(x) < fog]
    hits = [(int(t),int(a),int(v),int(h)) for t,a,v,h in re.findall(r"Hit tick=(\d+) attacker=(\d+) target=(\d+) slot=BloodAxe loss=(\d+)",host)
            if fight <= int(t) < fog]
    check(len(attacks) == 2 and attacks[1]-attacks[0] >= 105, "Expected exactly two native M2 inputs separated by stock cooldown")
    check(len(hits) == 1 and hits[0][1:] == (1,0,16), f"Expected one 16-damage Bakko hit, got {hits}")
    for dest in sorted(folder.glob("client-*")):
        with (dest/"mixed-projectiles.csv").open() as f:
            observed = list(csv.DictReader(f))
        windows = []
        for shot in (500,501):
            # The client keeps a type-index tombstone after destruction. An empty
            # owner + zero direction are its cleared state, outside the flight.
            records = [r for r in observed if int(r["id"]) == shot]
            samples = [r for r in records if int(r["owner"]) != 0]
            check(len(samples)>0,f"{dest.name} did not observe projectile {shot}")
            check(all(int(r["owner"]) == 210 and int(r["type"]) == 143096614 for r in samples), "Native identity or owner mismatch")
            dx,dy = float(samples[0]["dirX"]),float(samples[0]["dirY"])
            check(dx < -.95 and abs(dy)<.25 if shot == 500 else dy > .99 and abs(dx)<.02, "Wrong launch heading")
            windows.append((min(int(r["tick"]) for r in samples),max(int(r["tick"]) for r in samples)))
            check(any(int(r["tick"]) > windows[-1][1] and int(r["owner"])==0 for r in records),
                  "Projectile ownership did not clear after stopping")
        with (dest/"mixed-state.csv").open() as f:
            rows = [r for r in csv.DictReader(f) if int(r["round"])==1 and int(r["phase"])==1597037275]
        for actor, expected in [(200,174),(210,260),(212,260),(214,260)]:
            hp = [int(r["hp"]) for r in rows if int(r["actor"]) == actor and windows[1][1]+5 < int(r["tick"]) < min(fog,windows[1][1]+100)]
            check(hp and all(h==expected for h in hp), f"{dest.name} saw unexpected post-miss health for {actor}")
        with (dest / "mixed-topbar.csv").open() as f:
            clock = [r for r in csv.DictReader(f) if r["round"]=="1" and r["phase"]=="1597037275" and r["uiStarted"]=="True"]
        check(len(clock)>10 and max(float(r["timer"]) for r in clock)>50 and min(float(r["timer"]) for r in clock)<=0,
              f"{dest.name} did not display the countdown into sudden death.")
        print(f"{dest.name}: Blood Axe 500 hit actor 200; Blood Axe 501 flew north and missed. "
              f"Both were observed with owner 210. Native HUD counted down to sudden death.")


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
