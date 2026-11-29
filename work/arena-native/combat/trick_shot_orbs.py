"""Match Zander's card removals to a live center orb and measure public vitals."""
import argparse
import json
from bisect import bisect_right
from collections import defaultdict
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from compare_trick_shot import LEFT, RIGHT, TYPES
from replay_world import Coverage, resolved_snapshots
from trick_shot_impacts import actor_states

ORB = 1626604741
CARD_TYPES = TYPES | {840760244, 624923570}
TARGET = -2094430326


def measure(header, game, reader, actors):
    replay = Path(header["file"])
    registry = game/"Battlerite/NetworkStructure.bin"
    objects, coverage = object_histories(replay, registry, reader, CARD_TYPES | {ORB}, all_fields=True, precise_vectors=True)
    orbs = {tuple(o["entity"]): o for o in objects if o["type"] == ORB}
    clock = {t: ms for _,t,ms,_,_ in resolved_snapshots(replay.read_bytes(), Coverage(), registry)}
    heroes = header["championIds"]
    actor_rows=trace(replay, registry, actors, [], heroes, full_history_types=heroes)
    actor_types={(s["actor"],s["generation"]):s["type"] for s in actor_rows["samples"]}
    vitals=actor_states(actor_rows, ("Energy","Health","MaxRecoveryHealth","Team","x","y"))
    history = {}
    for key, orb in orbs.items():
        # Mount Araz's single map Rune is at (0,0). The v410 orb has 60 initial health.
        states = [(orb["tick"], {"health":60., "position":[0.,0.]})]
        for sample in orb["samples"]:
            fields = sample["fields"]
            state = dict(states[-1][1])
            if "Health" in fields: state["health"] = float(fields["Health"])
            if "Position" in fields: state["position"] = vector(fields["Position"])
            states.append((sample["tick"],state))
        history[key] = ([t for t,_ in states], [s for _,s in states])
    def at(key,tick):
        ticks,states = history[key]
        return states[bisect_right(ticks,tick)-1]
    volleys = defaultdict(list)
    hits = defaultdict(list)
    impacts = defaultdict(list)
    for obj in objects:
        if obj["type"] not in CARD_TYPES or not obj["end"]: continue
        f = obj["samples"][0]["fields"]
        owner = entity(f["Owner"])
        target = (obj.get("removal") or {}).get(TARGET)
        target = target[1] if target else None
        card = dict(type=obj["type"], end=obj["end"], target=target)
        if target:impacts[owner,obj["end"]].append(card)
        group = owner,obj["tick"],f["StartPosition"],f["Direction"]
        volleys[group].append(card)
        if target in orbs and orbs[target]["tick"] <= obj["end"] <= (orbs[target]["end"] or obj["end"]):
            hits[group,target].append(card)
    cases = []
    for (group,target), contacts in sorted(hits.items(), key=lambda pair:pair[0][0][1]):
        owner,launch,origin,direction = group
        cards = volleys[group]
        base_pair=sorted(c["type"] for c in cards)==sorted((LEFT,RIGHT))
        ticks = sorted({c["end"] for c in contacts})
        bodies=[(key,other) for key,other in volleys.items() if key[:2]==group[:2] and key!=group
                and any(c["type"] in (LEFT,RIGHT) and c["end"] in ticks and c["target"] not in (None,target) for c in other)]
        body_pose=None
        if bodies:
            (body_group,body_cards),=bodies
            body_pose=dict(origin=vector(body_group[2]),heading=vector(body_group[3]))
            cards=cards+body_cards
        others={c["target"] for c in cards if c["target"] and c["target"]!=target}
        blocker,=others or {None}
        end = max(c["end"] for c in cards)
        observations = []
        for t in ticks:
            observations.append(dict(tick=t, cards=[c["type"] for c in contacts if c["end"]==t],
                healthBefore=at(target,t-1)["health"], healthAfter=0 if orbs[target]["end"]==t else at(target,t)["health"],
                otherCardTargets=[card for card in impacts[owner,t] if card["target"]!=target],
                blockerHealthAfter=vitals(blocker,t)["Health"] if blocker else None,
                ownerBefore=vitals(owner,t-1), ownerAfter=vitals(owner,t)))
        def step(t):
            s=dict(millis=clock[t]-clock[launch],orb=at(target,t)["position"])
            if blocker:
                pos=vitals(blocker,t)
                s["blocker"]=[pos["x"],pos["y"]]
            return s
        cases.append(dict(launch=launch,origin=vector(origin),heading=vector(direction),owner=owner,target=target,
            blockerType=actor_types.get(blocker), blockerTeam=int(vitals(blocker,launch)["Team"]) if blocker else None,
            ownerAtLaunch=vitals(owner,launch),blockerAtLaunch=vitals(blocker,launch) if blocker else None,
            casterTeam=int(vitals(owner,launch)["Team"]),
            orbEnd=orbs[target]["end"],cards=cards,contacts=observations,
            path=[step(t) for t in range(launch,end+1)],
            basePair=base_pair,bodyPose=body_pose))
    return dict(gameplayVersion=header["version"],map=header["map"],recording=replay.name,decodedSnapshots=coverage.decoded,
        scope="Grouped by original emitter position, heading, owner and launch tick. Orb health and owner vitals are net changes including simultaneous interactions. Orb positions after removal are the last recorded position.",cases=cases)


if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for field in ("headers","game","reader","actors","output"):
        parser.add_argument(field,type=Path)
    args=parser.parse_args()
    headers=[json.loads(s) for s in args.headers.read_text("utf-8-sig").splitlines()]
    original,=[h for h in headers if h.get("version")==410 and 1496688063 in h.get("championIds",[])
               and h["map"]=="37bc7bd5353c26b4e93cb844b3c67c12"]
    data=measure(original,args.game,args.reader,args.actors)
    args.output.write_text(json.dumps(data,indent=2)+"\n")
    print(len(data["cases"]),"original volleys hit the orb")
