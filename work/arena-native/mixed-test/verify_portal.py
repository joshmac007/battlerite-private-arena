"""Verify Portal travel, Showdown absorption and Zander's cooldown in the four native recordings."""
import argparse
import csv
import json
from pathlib import Path
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from raigon_sword_slash import RAIGON, SIRIUS, read
from zander_portal import PORTAL, ZANDER, measure


def encounter(replay,registry,reader,actors):
    champions=[1937802518,ZANDER,RAIGON,SIRIUS]
    record=measure(dict(file=replay,championIds=champions,map="private"),registry,reader,actors)
    cast,=record["cases"]
    assert cast["opens"]-cast["release"]==3
    assert cast["closes"]-cast["opens"] in (119,120,121)
    assert [t["target"][0] for t in cast["travelers"]]==[214,210]
    trips=[]
    for tr in cast["travelers"]:
        shield,=tr["shields"]
        assert tr["end"]-tr["start"] in range(39,44) and shield["start"]==tr["end"]
        start,end=tr["trajectory"][0]["world"],tr["trajectory"][-1]["world"]
        assert (start["x"]-end["x"])**2+(start["y"]-end["y"])**2>1
        trips.append(dict(target=tr["target"],entry=tr["start"],exit=tr["end"],shieldEnd=shield["end"],
                          start=[start["x"],start["y"]],landing=[end["x"],end["y"]]))
    assert trips[1]["shieldEnd"]-trips[1]["exit"] in (90,91)
    hits=[]
    for c in read(replay,registry,reader,actors,champions)["cases"]:
        assert c["targetTypes"]==[SIRIUS] and c["owner"][0]==212
        target,=c["targets"]
        hits.append(dict(tick=c["release"],before=target["before"]["Health"],after=target["after"]["Health"],
                         shieldBefore=target["before"]["Shield"],shieldAfter=target["after"]["Shield"]))
    assert [(h["before"],h["after"],h["shieldBefore"],h["shieldAfter"]) for h in hits]==[(210,210,12,2),(210,202,2,0)]
    return dict(release=cast["release"],opens=cast["opens"],closes=cast["closes"],trips=trips,hits=hits)


def main(args):
    registry=Path((args.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients=sorted(args.run.glob("client-*"))
    results=[encounter(next((client/"Battlerite/ClientReplays").glob("*.clientreplay")),registry,args.reader,args.actors) for client in clients]
    assert len(results)==4 and all(r==results[0] for r in results)
    with (clients[1]/"mixed-owner-slots.csv").open() as stream:
        slots=[r for r in csv.DictReader(stream) if r["hero"]=="210" and r["slot"]=="3" and int(r["abilityType"])==PORTAL]
    assert any(int(r["tick"])>=results[0]["release"] and float(r["cooldown"])==12 and float(r["end"])>0 for r in slots)
    report=dict(results[0],gameplayVersion=410,clients=[c.name for c in clients],run=args.run.name,
                hostSha256=(args.run/"host-sha256.txt").read_text().strip(),ownerCooldown=12)
    args.output.write_text(json.dumps(report,indent=2)+"\n")
    print("Four private replays agree on both passages, shield absorption, health and expiry.")


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","reader","actors","output"):parser.add_argument(arg,type=Path)
    main(parser.parse_args())
