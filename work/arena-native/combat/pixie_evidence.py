"""Match each v410 Pixie to its owner, companion position and copied Soul Bolts."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire
from trick_shot_impacts import actor_states

ABILITY, PIXIE, COPY, BOLT = 1294678396, 1112644163, 871644270, 574221259


def measure(header, game, reader, actor_reader):
    replay = Path(header["file"])
    registry = game/"Battlerite/NetworkStructure.bin"
    objects, _ = object_histories(replay,registry,reader,{PIXIE,COPY,BOLT},all_fields=True,precise_vectors=True)
    summons = [o for o in objects if o["type"]==PIXIE]
    windows = [t for o in summons for t in range(o["tick"],o["end"]+1,25)]
    types = header["championIds"]
    actors = trace(replay,registry,actor_reader,windows,types,full_history_types=types,include_world_clock=True)
    state = actor_states(actors,("Health","Energy","Team","x","y"))
    result = []
    for summon in summons:
        start,end = summon["tick"],summon["end"]
        f = summon["samples"][0]["fields"]
        owner = entity(f["Owner"])
        assert entity(f["Target"])==owner and int(f["AbilityType"])==stock_wire(registry,ABILITY)
        positions = {s["tick"]:vector(s["fields"]["Position"]) for s in summon["samples"] if "Position" in s["fields"]}
        bolts = [o for o in objects if o["type"] in (BOLT,COPY) and start<=o["tick"]<end and
                 entity(o["samples"][0]["fields"]["Owner"])==owner]
        base = {o["tick"] for o in bolts if o["type"]==BOLT}
        copies = []
        for o in bolts:
            if o["type"]!=COPY:
                continue
            hit = (o.get("removal") or {}).get(-2094430326)
            target = hit[1] if hit else None
            impact = o["end"]
            before = state(target,impact-1) if target else None
            shot = o["samples"][0]["fields"]
            copies.append(dict(release=o["tick"],impact=impact,matchedPrimary=o["tick"] in base,
                               origin=vector(shot["StartPosition"]),direction=vector(shot["Direction"]),range=float(shot["Range"]),
                               target=target,ownerEnergyChange=state(owner,impact)["Energy"]-state(owner,impact-1)["Energy"],
                               ownerHealthChange=state(owner,impact)["Health"]-state(owner,impact-1)["Health"],
                               targetHealthChange=round(state(target,impact)["Health"]-before["Health"],3) if before else None))
        trajectory = []
        for t in range(start,end):
            if t in positions:
                position = positions[t]
            caster = state(owner,t)
            trajectory.append(dict(tick=t,millis=actors["clockMillis"][t],owner=[caster["x"],caster["y"]],pixie=position))
        result.append(dict(start=start,end=end,seconds=(summon["endMillis"]-summon["millis"])/1000,
                           energyChange=state(owner,start)["Energy"]-state(owner,start-1)["Energy"],
                           primaryTicks=sorted(base),trajectory=trajectory,copies=copies))
    return dict(gameplayVersion=header["version"],recording=replay.name,map=header["map"],summons=result,
                scope="Positions are post-snapshot observations. Vitals are net changes at impact. The cursor is not recorded.")


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","game","reader","actors","output"):
        p.add_argument(name,type=Path)
    args=p.parse_args()
    header,=[h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines())
             if Path(h["file"]).name=="261124-053721.clientreplay"]
    report=measure(header,args.game,args.reader,args.actors)
    args.output.write_text(json.dumps(report,separators=(",",":"))+"\n",encoding="utf8")
    print(len(report["summons"]),"summons and",sum(len(o["copies"]) for o in report["summons"]),"copied bolts")
