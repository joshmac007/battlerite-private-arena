"""Collect retail summon lifetimes, throws and copied releases for The Prestige."""
import argparse
from collections import Counter
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from trick_shot_impacts import actor_states

ABILITY, THROW, IMAGE, TEXT = 1749310323, 1254354767, 1790910122, 1719313351
CARDS = {840760244, 624923570}
GRAND = 465423928
CONTACT_TYPES = {574221259,871644270,37028856,100153,524050210,1736058159,1344667619,342726782,1610903509}


def measure(game, header, reader, actor_reader):
    reg = game / "Battlerite/NetworkStructure.bin"
    path = Path(header["file"])
    objects, _ = object_histories(path,reg,reader,CARDS | CONTACT_TYPES | {THROW,IMAGE,TEXT,GRAND,39},all_fields=True)
    throws = [o for o in objects if o["type"] == THROW]
    actors = trace(path,reg,actor_reader,[o["tick"] for o in throws],header["championIds"],full_history_types=header["championIds"])
    state = actor_states(actors)
    wire = stock_wire(reg,ABILITY)
    cases = []
    for throw in throws:
        start = throw["tick"]
        fields = throw["samples"][0]["fields"]
        owner = entity(fields["Owner"])
        assert int(fields["AbilityType"]) == wire
        def related(kind, tick):
            return [o for o in objects if o["type"] == kind and o["tick"] == tick and
                    entity(o["samples"][0]["fields"].get("Owner","")) == owner]
        image, = related(IMAGE,throw["end"])
        first = image["samples"][0]["fields"]
        health = []
        for sample in image["samples"]:
            if "Health" in sample["fields"]:
                value = float(sample["fields"]["Health"])
                if not health or health[-1]["value"] != value:
                    health.append({"tick":sample["tick"],"value":value})
        label, = related(TEXT,image["tick"])
        assert entity(label["samples"][0]["fields"]["Target"]) == tuple(image["entity"])
        releases = []
        contacts = []
        for o in objects:
            removal = o.get("removal") or {}
            for key in (-2094430326,-1157246415):
                if key in removal and removal[key][1]==tuple(image["entity"]):
                    shooter=entity(o["samples"][0]["fields"]["Owner"])
                    at=o["end"]
                    contacts.append({"tick":at,"type":o["type"],"release":o["tick"],"owner":shooter,
                                     "before":state(shooter,at-1),"after":state(shooter,at)})
            if o["type"] not in CARDS | {GRAND} or not image["tick"] <= o["tick"] < image["end"]:
                continue
            launch = o["samples"][0]["fields"]
            if entity(launch["Owner"]) == owner:
                releases.append({"age":o["tick"]-image["tick"],"type":o["type"],
                                 "origin":vector(launch["StartPosition"]),"direction":vector(launch["Direction"])})
        cases.append({"release":start,"throwOrigin":vector(fields["StartPosition"]),"destination":vector(fields["TargetPosition"]),
                      "spawn":image["tick"],"position":vector(first["Position"]),"heading":vector(first["AimDirection"]),
                      "entity":image["entity"],"health":float(first["Health"]),"observedHealth":health,
                      "projectileContacts":sorted(contacts,key=lambda h:h["tick"]),"duration":float(first["Duration"]),
                      "energyBefore":state(owner,start-1).get("Energy"),"energyAfter":state(owner,start).get("Energy"),
                      "expiry":image["end"],"textExpiry":label["end"],"ownedCopies":releases,
                      "castStates":[[s["tick"]-image["tick"],s["fields"]["CurrentCastAbility"]] for s in image["samples"] if "CurrentCastAbility" in s["fields"]],
                      "spawnPushes":[o["samples"][0]["fields"] for o in related(39,image["tick"]) if int(o["samples"][0]["fields"].get("AbilityType",-1))==wire]})
    return {"recording":path.name,"gameplayVersion":header["version"],"map":header["map"],"cases":cases}


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for key in ("game","headers","reader","actor_reader","output"):
        p.add_argument(key,type=Path)
    a=p.parse_args()
    header, = [h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())
               if Path(h["file"]).name=="261124-053721.clientreplay"]
    result=measure(a.game,header,a.reader,a.actor_reader)
    a.output.write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
    print(len(result["cases"]),"summons",Counter(o["type"] for c in result["cases"] for o in c["ownedCopies"]))
