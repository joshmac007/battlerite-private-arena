"""Verify a native close combo, two real buffered presses and walking between casts."""
import math
import re
from collections import Counter
from itertools import groupby
from pathlib import Path

from verify_illaoi_kit import plateau, point, rows


def verify(run):
    run=Path(run)
    start=int((run/"walk-start.txt").read_text())
    views=[run/"client-1",run/"client-2"]
    logs=[rows(d/"illaoi-events.csv") for d in views]
    assert Counter(tuple(sorted(e.items())) for e in logs[0])==Counter(tuple(sorted(e.items())) for e in logs[1]),"Different combat cues across views"
    def events(action,actor=200):
        return sorted((e for e in logs[0] if e["action"]==action and int(e["actor"])==actor),key=lambda e:int(e["tick"]))
    def one(action):
        found=events(action)
        assert len(found)==1,(action,found)
        return found[0]
    def time(e):
        return int(e["tick"])
    swing=events("IdolStrike"); impact=events("IdolImpact")
    assert len(swing)==len(impact)==2 and all(time(j)-time(i)==10 and int(j["flags"])==1 for i,j in zip(swing,impact))
    q=one("IdolCall"); wall=one("TentacleCall"); first=one("IdolSlam"); second=one("TentacleSlam")
    dash=one("BreakerStep"); lesson=one("LessonCall"); slam=one("LessonSlam")
    assert time(q)==time(impact[0])==time(wall) and time(first)==time(q)+12 and time(second)==time(q)+30
    assert time(dash)==time(first)==time(lesson) and time(slam)==time(dash)+15
    assert int(dash["flags"])==8 and all(int(e["flags"])&128 for e in (first,second,slam))
    assert point(wall)==point(lesson)==point(slam)
    assert time(one("TentacleMend"))==time(slam) and int(one("TentacleMend")["flags"])==1
    guard=one("StoneBrace"); block=one("BraceCaught"); counter=one("BraceCounter")
    assert time(guard)<=time(block)<time(guard)+24 and time(counter)==time(block)+6<time(swing[1])
    assert int(block["flags"])==int(counter["flags"])==8 and len(events("Chime",202))==2
    host=(run/"host.txt").read_text()
    early=[]
    for button,release in (("Ability4",time(q)),("Ability3",time(dash))):
        entries=re.findall(r"Illaoi buffer tick=(\d+) slot="+button+r" release=(\d+)",host)
        pairs=[(int(a),int(b)) for a,b in entries if int(b)==release]
        assert len(pairs)==1 and 0<release-pairs[0][0]<=6,(button,release,entries)
        assert f"Illaoi buffer dispatch tick={release} slot={button}" in host
        early.append(release-pairs[0][0])

    owners=set()
    report=[]
    for dest in views:
        track=rows(dest/"champion-positions.csv")
        owned={int(r["controlled"]) for r in track}
        assert len(owned)==1
        owners.update(owned)
        types=rows(dest/"champion-types.csv")
        assert {int(r["actor"]):int(r["type"]) for r in types}=={200:1937802518,202:1937802501}
        initial=plateau(track,200,start-8,start-2)
        cast=plateau(track,200,time(swing[0])-9,time(swing[0])-2)
        land=plateau(track,200,time(dash)+8,time(dash)+16)
        finish=plateau(track,200,start+196,start+206)
        assert .25<math.dist(initial,cast)<.95 and math.dist(cast,point(swing[0]))<.13,(initial,cast,swing[0])
        assert abs(math.dist(cast,land)-3.45)<.13 and math.dist(land,point(dash))<.13,(cast,land,dash)
        assert finish[1]-land[1]>1.3 and math.dist(land,point(swing[1]))<.13,(finish,land,swing[1])
        vitals=rows(dest/"support-vitals.csv")
        def history(actor,key):
            return [k for k,_ in groupby(round(float(r[key])) for r in vitals if int(r["actor"])==actor and int(r["tick"])>=start)]
        assert history(200,"hp")==[190,182,183] and history(200,"energy")==[0,8,16,24],(history(200,"hp"),history(200,"energy"))
        hp=history(202,"hp")
        assert hp[0]==190 and hp[-1]==106 and {180,160,148,124,116,106}.issubset(hp),hp
        art=(dest/"art-runtime.txt").read_text()
        assert "presentation error=" not in art
        for actor,expected_loss in ((200,8),(202,84)):
            hits=re.findall(r"^hurt actor="+str(actor)+r" tick=(\d+) lost=(\d+) hp=\d+ clip=",art,re.M)
            reactions=re.findall(r"^recoil actor="+str(actor)+r" tick=(\d+) degrees=([\d.]+) clip=",art,re.M)
            losses=[int(loss) for tick,loss in hits if start<=int(tick)<=start+206]
            angles=[float(angle) for tick,angle in reactions if start<=int(tick)<=start+206]
            assert sum(losses)==expected_loss and angles and all(3<angle<=14 for angle in angles),(actor,losses,angles)
        report.append(f"{dest.name} rendered hit recoil on both champions, with damage cues accounting for 8 HP on Illaoi and 84 HP on Vesper.")
        motion=[f for f in rows(dest/"illaoi-motion.csv") if start<=int(f["tick"])<=start+206]
        clips=[(name,list(samples)) for name,samples in groupby(motion,key=lambda f:f["clip"])]
        names=[name for name,_ in clips]
        first_swing=names.index("Idol Strike")
        assert names[first_swing:first_swing+3]==["Idol Strike","Call and Response","Harsh Lesson Hit"],names
        brace=names.index("Stone Brace")
        attack=brace+2
        if names[attack]=="Idle":
            # A neutral transition may start on the last render before the
            # next cue. Count it as an interruption if it contributes a visible
            # pose or persists beyond one simulation tick.
            neutral=clips[attack][1]
            assert max(float(f["blend"]) for f in neutral)<.05
            assert float(neutral[-1]["time"])-float(neutral[0]["time"])<=1/30
            attack+=1
        assert names[brace:brace+2]==["Stone Brace","Brace Counter"] and names[attack:attack+2]==["Idol Strike","Run"],names
        for clip,frames in clips[first_swing:]:
            if clip in ("Idle","Run"):continue
            weights=[float(f["blend"]) for f in frames]
            assert weights[0]<.05 and any(0<w<1 for w in weights) and max(weights)>.99,(clip,weights)
        step_frames=clips[first_swing+2][1]
        intermediate=[f for f in step_frames if .08<math.dist((float(f["x"]),float(f["z"])),point(dash))<3.35]
        assert intermediate and math.dist((float(step_frames[-1]["x"]),float(step_frames[-1]["z"])),point(dash))<.12
        walk_offsets=[math.hypot(float(f["x"])-float(f["groundX"]),float(f["z"])-float(f["groundZ"]))
                      for f in motion if f["clip"]=="Run"]
        assert any(.003<offset<.20 for offset in walk_offsets), "Walk did not interpolate between snapshots"
        report.append(f"{dest.name} rendered the three opening casts consecutively and blended from the riposte directly into the running stride.")
        report.append(f"{dest.name} saw Illaoi walk {math.dist(initial,cast):.2f} units into melee, cross Vesper with a {math.dist(cast,land):.2f}-unit dash, then walk {math.dist(land,finish):.2f} units after her riposte.")
    assert owners=={200,202}
    report.append(f"Q arrived {early[0]} ticks before the first swing landed. Space arrived {early[1]} ticks before the idol slam. Both casts fired on the first eligible tick. Stone Brace countered Chime for 8, and the following melee swing dealt 10.")
    return report
