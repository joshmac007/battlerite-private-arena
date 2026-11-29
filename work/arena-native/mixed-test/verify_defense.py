import argparse
import csv
import math
import re
import sys
from pathlib import Path

from verify_mixed import require, verify
from run_mixed import STOCK
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from replay_world import entries, stock_wire


def checks(run):
    for line in verify(run):
        print(line)
    require((run/"roster.txt").read_text()=="Illaoi,Bakko,Thorn,Bakko","Wrong four-player roster")
    host=(run/"host.txt").read_text()
    start=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",host)[1])
    for seat,button in [(1,"Ability4"),(2,"Ability1"),(1,"Ability5")]:
        ticks=[int(t) for t in re.findall(rf"Input tick=(\d+) seat={seat} pressed=[^\n]*{button}",host)]
        require(any(start<t<start+1050 for t in ticks),f"Missing normal {button} input from seat {seat}")
    # This short-lived effect can fall entirely between two rendered samples.
    # Require the original spawn on every recipient's own incoming game stream.
    registry=STOCK / "Battlerite/NetworkStructure.bin"
    dash_wire=stock_wire(registry,1029498819)
    dash_spawns=set()
    for client in sorted(run.glob("client-*")):
        recording,=(client / "Battlerite/ClientReplays").glob("*.clientreplay")
        spawn=next(((tick,entity,generation) for _,tick,entity,generation,wire,_ in entries(recording.read_bytes(),registry=registry)
                    if wire==dash_wire and start<tick<start+1050),None)
        require(spawn is not None,f"{client.name} never received the native Shield Dash spawn")
        dash_spawns.add(spawn)
        with (client/"mixed-defense.csv").open() as file:
            effects=list(csv.DictReader(file))
        def effect(kind,owner,target=None):
            return next(r for r in effects if int(r["type"])==kind and int(r["owner"])==owner and
                        (target is None or int(r["target"])==target))
        guard=int(effect(1447505334,210,210)["tick"])
        stunned=int(effect(34,210,212)["tick"])
        spark=int(effect(84456417,210)["tick"])
        dash=spawn[0]
        carry=int(effect(1902894321,210,212)["tick"])
        require(guard<stunned<=guard+45 and abs(spark-stunned)<=2,"Guard contact or its native stun was mistimed")
        require(dash<=carry<=dash+25 and dash>guard+45,"Dash missed the intended carry")
        with (client/"mixed-state.csv").open() as file:
            rows=list(csv.DictReader(file))
        def snap(actor,tick):
            return min((r for r in rows if int(r["actor"])==actor),key=lambda r:abs(int(r["tick"])-tick))
        require(int(snap(210,guard-5)["hp"])==260==int(snap(210,stunned+12)["hp"]),"Root Claw damaged defending Bakko")
        def distance(actor):
            a,b=snap(actor,dash-5),snap(actor,dash+35)
            return math.hypot(float(a["x"])-float(b["x"]),float(a["y"])-float(b["y"]))
        travel, carried=distance(210),distance(212)
        require(travel>1 and carried>1,f"{client.name} dash travel {travel} and enemy carry {carried}")
        with (client/"mixed-topbar.csv").open() as f:
            clock=[r for r in csv.DictReader(f) if r["round"]=="1" and r["phase"]=="1597037275" and r["uiStarted"]=="True"]
        # A shared GPU can deliver the first UI sample after the round has started.
        # Check the native round length and elapsed/remaining pair for each sample.
        require(clock and float(clock[-1]["timer"])<1 and
                any(float(r["timer"])>45 for r in clock) and
                all(float(r["uiRoundSeconds"])==90 and
                    abs(float(r["timer"])-max(0,90-float(r["uiInto"])))<.15 for r in clock),
                "Native round length, elapsed time or countdown to zero was wrong")
        print(f"{client.name}: Bulwark blocked the hostile claw at full HP, produced the melee impact and stunned Thorn. "
              f"Shield Dash moved Bakko {travel:.2f} and enemy Thorn {carried:.2f} units.")
        if not any(r["type"]=="1029498819" for r in effects):
            print("  This client sampled the owned carry status and both moving bodies; its samples missed the brief dash object.")
    require(len(dash_spawns)==1,"Recipients disagree on the Shield Dash spawn identity or tick")


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("run",type=Path)
    checks(parser.parse_args().run)
