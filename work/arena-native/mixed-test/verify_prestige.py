"""Verify each private client recorded the same funded Prestige cast and its copied projectiles."""
import argparse
import csv
from collections import Counter
import json
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from grand_conjuration_evidence import targets
from prestige_evidence import ABILITY, THROW, IMAGE, TEXT, CARDS, GRAND
from replay_world import stock_wire
from trick_shot_impacts import actor_states


def inspect(client, reg, reader, actors):
    replay, = (client/"Battlerite/ClientReplays").glob("*.clientreplay")
    originals = {100153,524050210,1782236708}
    objects, _ = object_histories(replay,reg,reader, originals | CARDS | {GRAND,THROW,IMAGE,TEXT},all_fields=True)
    throw, = [o for o in objects if o["type"]==THROW]
    image, = [o for o in objects if o["type"]==IMAGE]
    text, = [o for o in objects if o["type"]==TEXT]
    release = throw["tick"]
    fields = image["samples"][0]["fields"]
    assert image["tick"]==throw["end"]==release+1 and image["end"]==text["end"]==image["tick"]+180
    assert text["tick"]==image["tick"] and entity(text["samples"][0]["fields"]["Target"])==tuple(image["entity"])
    assert fields["Position"]==throw["samples"][0]["fields"]["TargetPosition"]
    assert float(fields["Health"])==50 and float(fields["Duration"])==6
    assert entity(fields["Owner"])==(214,1) and int(fields["AbilityType"])==stock_wire(reg,ABILITY)
    casts = [int(s["fields"]["CurrentCastAbility"]) for s in image["samples"] if "CurrentCastAbility" in s["fields"]]
    assert set(casts)=={0,1,2}
    copies = [o for o in objects if o["type"] in CARDS | {GRAND}]
    assert Counter(o["type"] for o in copies)=={840760244:2,624923570:2,GRAND:1}
    return_volley=max(o["tick"] for o in copies if o["type"] in CARDS)
    shots = []
    for copy in copies:
        at=copy["tick"]
        related={o["type"] for o in objects if o["tick"]==at}
        assert related==({GRAND,1782236708} if copy["type"]==GRAND else CARDS | {100153,524050210})
        launch=copy["samples"][0]["fields"]
        offset=math.dist(vector(launch["StartPosition"]),vector(fields["Position"]))
        assert abs(offset-(.5 if copy["type"]==GRAND else .8))<.025
        assert entity(launch["OriginalOwner"])==entity(launch["Owner"])==(214,1)
        impact=(copy.get("removal") or {}).get(-2094430326)
        if at==return_volley:
            assert impact and impact[1]==(214,1), "The returning card did not contact Zander"
        shots.append({"tick":at,"type":copy["type"],"origin":vector(launch["StartPosition"]),
                      "direction":vector(launch["Direction"]),"impactTarget":impact[1] if impact else None})
    kinds=[1496688063,1937802518,259914044]
    state=actor_states(trace(replay,reg,actors,[release],kinds,full_history_types=kinds))
    energy=[state((214,1),t)["Energy"] for t in (release-1,release)]
    assert energy==[100,0]
    impacts=[]
    for shot in (o for o in objects if o["type"] in (1782236708,GRAND)):
        for sample in shot["samples"]:
            victims=targets(sample["fields"].get("Targets",""))
            if victims:
                target=victims[0]
                at=sample["tick"]
                damage=state(target,at-1)["Health"]-state(target,at)["Health"]
                gain=state((214,1),at)["Energy"]-state((214,1),at-1)["Energy"]
                impacts.append({"tick":at,"projectile":shot["type"],"target":target,"damage":round(damage,1),"energyGained":gain})
                break
    impacts.sort(key=lambda h:h["tick"])
    assert len(impacts)==2 and impacts[0]["target"]==impacts[1]["target"]
    assert [h["damage"] for h in impacts]==[28,32.2]
    assert all(h["energyGained"]==(0 if h["projectile"]==GRAND else 10) for h in impacts)
    return {"release":release,"energy":energy,"spawn":image["tick"],"position":vector(fields["Position"]),
            "health":50,"expires":image["end"],"copySlots":casts,"shots":shots,"grandImpacts":impacts}


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("run","reader","actors","output"):
        p.add_argument(name,type=Path)
    a=p.parse_args()
    reg=Path((a.run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients=sorted(a.run.glob("client-*"))
    assert len(clients)==4
    captures=[inspect(c,reg,a.reader,a.actors) for c in clients]
    assert all(c==captures[0] for c in captures)
    with (clients[3]/"mixed-owner-slots.csv").open() as f:
        hud=[r for r in csv.DictReader(f) if r["hero"]=="214" and int(r["abilityType"])==ABILITY and float(r["end"])>0]
    assert hud and all(int(r["slot"])==6 and float(r["cooldown"])==1 for r in hud)
    result={"gameplayVersion":410,"run":a.run.name,"clients":[c.name for c in clients],"hostSha256":(a.run/"host-sha256.txt").read_text().strip(),
            "ownerHudSlot":6,"ownerCooldown":float(hud[0]["cooldown"]),**captures[0]}
    a.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
    print("All four native replays agree on payment, summon, copied releases and expiry. The owner recorded the ultimate cooldown.")
