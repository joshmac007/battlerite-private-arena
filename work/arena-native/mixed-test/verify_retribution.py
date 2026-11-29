"""Check a charged Retribution hit, cooldown reduction and a second dash into empty space."""
import argparse
import csv
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from raigon_retribution import ABILITY, PUSH, SNARE, measure


def verify(run, reader, actors, output):
    clients = sorted(run.glob("client-*"))
    registry = Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    result = []
    for client in clients:
        replay, = (client/"Battlerite/ClientReplays").glob("*.clientreplay")
        header = dict(file=str(replay),championIds=[1937802518,1749055646,259914044,1496688063],map="private",version=410)
        casts = measure(header,registry,reader,actors)["cases"]
        assert len(casts)==2
        rows = []
        for c in casts:
            t = c["dashEnd"]-c["release"]+4
            rows.append(dict(release=c["release"],weaken=c["weaken"],dashTicks=c["dashEnd"]-c["release"],channelTicks=c["channelEnd"]-c["dashEnd"],
                             rageBefore=c["route"][1]["Rage"],rageAfter=c["route"][-1]["Rage"],
                             energyGain=c["route"][-1]["Energy"]-c["route"][1]["Energy"],
                             selfHealthChange=c["route"][t]["Health"]-c["route"][t-1]["Health"],
                             damage={str(e["kind"]):round(e["samples"][t-1]["Health"]-e["samples"][t]["Health"],2) for e in c["enemies"]},
                             statuses=sorted((o["type"],o["target"],float(o["fields"]["Duration"]),o["tick"]-c["dashEnd"]) for o in c["impacts"])))
        first, second = rows
        assert first["rageBefore"]==3 and first["rageAfter"]==0 and first["energyGain"]==7
        fraction=.5 if first["weaken"] else 1
        assert first["damage"]["1937802518"]==20*fraction and first["selfHealthChange"]==13*fraction
        assert first["statuses"]==[(PUSH,(200,1),.15,3),(SNARE,(200,1),1.4,3)]
        assert 1<=first["dashTicks"]<6 and first["channelTicks"]==4
        assert second["rageBefore"]==2 and second["rageAfter"]==0 and second["dashTicks"]==6 and second["channelTicks"]==4
        assert not second["statuses"] and second["energyGain"]==0 and not any(second["damage"].values())
        assert 90 <= second["release"]-first["release"] < 150
        result.append(rows)
    assert len(result)==4 and all(rows==result[0] for rows in result)
    log=(run/"host.txt").read_text()
    presses=[int(t) for t in re.findall(r"Input tick=(\d+) seat=1 pressed=Ability2\b",log)]
    assert len(presses)==3 and result[0][0]["release"]<presses[1]<presses[2]<=result[0][1]["release"]
    with (clients[1]/"mixed-owner-slots.csv").open() as f:
        deadlines=[float(r["end"]) for r in csv.DictReader(f) if r["hero"]=="210" and r["slot"]=="1" and int(r["abilityType"])==ABILITY and float(r["cooldown"])==5]
    assert any(b < a-.8 for a,b in zip(deadlines,deadlines[1:])),deadlines
    output.write_text(json.dumps(dict(version=410,run=run.name,clients=[p.name for p in clients],
        hostSha256=(run/"host-sha256.txt").read_text().strip(),ordinaryRmbPresses=presses,ownerDeadlines=sorted(set(deadlines)),casts=result[0]),indent=2)+"\n")
    print("Four clients matched on the charged hit, self-heal, snare, push, shortened cooldown and empty dash.")


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","reader","actors","output"):
        p.add_argument(arg,type=Path)
    verify(**vars(p.parse_args()))
