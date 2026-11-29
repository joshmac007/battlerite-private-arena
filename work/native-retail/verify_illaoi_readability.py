"""Match the visible transitions on both clients to the same host decisions."""
from collections import Counter
from pathlib import Path
import math
import re
from verify_illaoi_kit import rows


def verify(run):
    clients = [Path(run) / name for name in ("client-1", "client-2")]
    feeds = [rows(client / "illaoi-events.csv") for client in clients]
    assert Counter(tuple(r.items()) for r in feeds[0]) == Counter(tuple(r.items()) for r in feeds[1]), "Cue parity"

    def casts(name):
        return [r for r in feeds[0] if r["action"] == name and r["actor"] == "200"]

    def tick(row):
        return int(row["tick"])

    def one(name):
        result, = casts(name)
        return result

    miss, hit = casts("BreakerStep")
    assert [int(miss["flags"]), int(hit["flags"])] == [0, 8], (miss, hit)
    q = one("IdolCall")
    assert tick(hit) < min(tick(r) for r in casts("WallAnchor")) == tick(q)
    assert all(tick(r) > tick(hit) for r in casts("LessonCall"))
    assert tick(one("IdolSlam")) - tick(q) == 12
    assert tick(one("TentacleSlam")) - tick(q) == 30
    anchor = one("SpiritAnchor")
    assert int(one("SpiritLine")["duration"]) == 9
    assert 9 <= tick(anchor) - tick(one("SpiritLine")) <= 22
    wake = one("IdolsWake")
    assert [tick(one(name))-tick(wake) for name in ("WakeInner", "WakeOuter")] == [15, 33]
    owners, hp, travel = set(), [], []
    for client in clients:
        art = (client / "art-runtime.txt").read_text()
        assert "presentation error=" not in art
        for row, clip in [(miss,"Harsh Lesson Miss"), (hit,"Harsh Lesson Hit"),
                          (q,"Call and Response"), (one("IdolSlam"),"Slam Recovery"),
                          (anchor,"Spirit Haul"), (wake,"Idol's Wake")]:
            assert re.search(r"cue="+row["action"]+r" .*?tick="+row["tick"]+r" .*?clip="+re.escape(clip)+r"$", art, re.M), (client, row, clip)
        assert re.search(r"spirit likeness vertices=[1-9]\d* tick="+anchor["tick"]+r"\b", art)
        binder = re.search(r"bound actor=200/1 role=(local|remote) .* clips=16 icons=(\d+) champion=Illaoi", art)
        assert binder and int(binder[2]) == (9 if binder[1]=="local" else 0)
        track = rows(client / "illaoi-motion.csv")
        for step, name in [(miss,"Harsh Lesson Miss"), (hit,"Harsh Lesson Hit")]:
            end = float(step["x"]),float(step["y"])
            length = int(step["duration"])*.1
            active = [r for r in track if abs(int(r["tick"])-tick(step))<=15 and r["clip"]==name]
            left = [math.dist((float(r["x"]),float(r["z"])),end) for r in active]
            assert left and min(left)<.15, (client.name, name, "missing travel or landing",left)
            landed = next(i for i,d in enumerate(left) if d<.15)
            assert all(b<=a+.05 for a,b in zip(left[:landed],left[1:landed+1])), (client.name,name,"dash reversed",left)
            fractions = [1-d/length for d in left[:landed]]
            timestamps = [float(r["time"]) for r in active]
            pair = next(((a,b) for a,pa in enumerate(fractions) for b,pb in enumerate(fractions)
                         if .12 <= pa <= .52 and .48 <= pb <= .88 and pb-pa >= .22
                         and timestamps[b]-timestamps[a] >= .03), None)
            assert pair is not None, (client.name,name,"missing early and late travel separated by a 30fps frame",fractions)
            hud = []
            for r in active:
                ht=float(r["hudTime"])
                i=min(range(len(timestamps)),key=lambda i:abs(timestamps[i]-ht))
                if abs(timestamps[i]-ht)>.003 or i>=landed or not .1<fractions[i]<.9: continue
                diff=math.dist((float(r["hudX"]),float(r["hudZ"])),(float(active[i]["x"]),float(active[i]["z"])))
                hud.append((i,diff))
            assert hud and max(d for _,d in hud)<.25,(client.name,name,"overhead bar diverged from the moving player",hud)
            a,b=pair
            travel.append(f"{client.name} {name} crossed {fractions[a]:.0%} and {fractions[b]:.0%} "
                          f"{1000*(timestamps[b]-timestamps[a]):.0f} ms apart. Maximum sampled HUD offset {max(d for _,d in hud):.2f}u.")
        owners.update(r["controlled"] for r in rows(client / "champion-positions.csv"))
        hp.append([r["hp"] for r in rows(client / "support-vitals.csv") if r["actor"] == "202"][-1])
    assert owners == {"200","202"} and hp[0] == hp[1]
    return [f"Opposite seats agreed on {len(feeds[0])} cues and {hp[0]} remaining HP.",
            "Miss and 8-damage Step used distinct clips before a wall existed. Q impacts at +12/+30. Wake impacts at +15/+33.",
            "Both seats captured the opponent mesh and switched to Spirit Haul at the host anchor.", *travel]
