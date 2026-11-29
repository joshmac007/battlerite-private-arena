"""Read both real clients' native state, spell events and live positions."""
import csv
import math
from collections import Counter
from pathlib import Path

def rows(path):
    with path.open(newline="") as stream:
        return list(csv.DictReader(stream))

def verify(run):
    run=Path(run)
    expected_types={200:1937802518,202:1937802501}
    observed=[]
    owners=set()
    for seat in ("client-1","client-2"):
        dest=run/seat
        types=rows(dest/"champion-types.csv")
        assert {int(r["actor"]):int(r["type"]) for r in types}==expected_types,types[:8]
        assert all(int(r["type"])==expected_types[int(r["actor"])] for r in types)
        local={int(r["controlled"]) for r in types}
        assert len(local)==1
        owners.update(local)
        events=rows(dest/"illaoi-events.csv")
        observed.append(Counter(tuple(sorted(e.items())) for e in events))
        if (dest/"roster-result.txt").exists():
            roster=(dest/"roster-result.txt").read_text()
            for text in ("1937802518.in_roster=True","1937802518.primary=1937802519","1937802518.slot4=1937802520"):
                assert text in roster,text
    assert owners=={200,202}
    assert observed[0]==observed[1],"The clients disagree on authoritative spell cues"
    def of(kind,actor=200):
        return [e for e in events if e["action"]==kind and int(e["actor"])==actor]
    notes=["The clients independently controlled Illaoi (200) and Vesper (202). Both decoded the same spell events."]
    strikes=of("IdolImpact")
    assert any(int(e["flags"])==1 for e in strikes),"No confirmed basic attack"
    types=["IdolCall","TentacleCall","IdolSlam","TentacleSlam"]
    casts=[of(t) for t in types]
    assert len(casts[0])>=3 and all(len(c)==len(casts[0]) for c in casts)
    evades=0
    walk_evade=dash_evade=False
    outcomes=[]
    dash_ticks=[int(e["tick"]) for e in of("EchoStep",202)]
    for a,b,c,d in zip(*casts):
        start=int(a["tick"])
        assert int(b["tick"])==start and int(c["tick"])==start+12 and int(d["tick"])==start+30
        delta=(int(a["heading"])-int(b["heading"]))*math.tau/65536
        angle=math.degrees(math.acos(min(1,abs(math.cos(delta)))))
        assert angle>45 and math.dist((float(a["x"]),float(a["y"])),(float(b["x"]),float(b["y"])))>1
        first=bool(int(c["flags"])&128); second=bool(int(d["flags"])&128)
        outcomes.append((first,second))
        dashed=any(start-3<=t<=start+30 for t in dash_ticks)
        if not second:
            evades+=1
            dash_evade |= dashed
            walk_evade |= not dashed
        notes.append(f"Tick {start}: lanes crossed at {angle:.1f} degrees. Idol {'hit' if first else 'missed'}, tentacle {'hit' if second else 'missed'}. Echo Step {'used' if dashed else 'unused'}.")
    assert any(int(e["flags"])&128 for e in casts[3]) and any(int(e["flags"])&128 for e in casts[2]),notes
    assert walk_evade and dash_evade and evades>=2,notes
    assert outcomes==[(True,False),(False,True),(False,False),(True,True),(False,False)],notes
    assert of("DuelWon") and of("Chime",202),"Missing native counterattack or victory cue"
    for seat in ("client-1","client-2"):
        vitals=rows(run/seat/"support-vitals.csv")
        assert any(int(r["actor"])==202 and float(r["hp"])<180 for r in vitals)
        last={int(r["actor"]):float(r["hp"]) for r in vitals}
        assert last=={200:182,202:0},last
    notes.append("Vesper landed Chime. Both clients ended with Illaoi at 182 HP and Vesper at zero.")
    return notes
