"""Extract Raigon dash, channel, charge use, push and snare from one retail or private replay."""
import argparse
import json
from pathlib import Path
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import Coverage, resolved_snapshots, stock_types, stock_wire
from trick_shot_impacts import actor_states
from raigon_sword_slash import HEARTS, WEAKEN, TRANCE
from trick_shot_orbs import ORB

RAIGON, ABILITY, DASH, CHANNEL, SNARE, PUSH = 1749055646, 565246006, 511296024, 975022037, 2046833332, 39


def measure(header, registry, reader, actors):
    path = Path(header["file"])
    kinds = header["championIds"]
    objects, coverage = object_histories(path, registry, reader, {DASH, CHANNEL, SNARE, PUSH, HEARTS, WEAKEN, TRANCE, ORB}, all_fields=True, precise_vectors=True)
    obs = trace(path, registry, actors, [], kinds, full_history_types=kinds)
    rites = {}
    for s in obs["samples"]:
        f = s["fields"]
        if s["equippedBattlerites"]:
            rites[s["actor"],s["generation"]] = s["equippedBattlerites"]
        for key, name in (("IsTravelling","travel"), ("IsUnHitable","invulnerable")):
            if key in f:
                f[name] = int(f[key] == "True")
        if "AimDirection" in f:
            f["aimX"],f["aimY"] = vector(f["AimDirection"])
    at = actor_states(obs, ("x","y","Health","Rage","Energy","Shield","MaxRecoveryHealth","Team","aimX","aimY","travel","invulnerable"))
    clock, live, roster = {}, {}, {}
    types = stock_types(registry)
    audit = Coverage()
    for _,tick,ms,removed,changes in resolved_snapshots(path.read_bytes(),audit,registry):
        for i,g,_ in removed:
            live.pop((i,g), None)
        for i,g,w,_ in changes:
            if w and types[w] in kinds:
                live[i,g] = types[w]
        clock[tick] = ms
        roster[tick] = dict(live)
    if audit.failures:
        raise ValueError("Incomplete world snapshot")
    wire = str(stock_wire(registry, ABILITY))
    same = [o for o in objects if o["samples"] and o["samples"][0]["fields"].get("AbilityType") == wire]
    cases = []
    for dash in [o for o in same if o["type"] == DASH]:
        t = dash["tick"]
        f = dash["samples"][0]["fields"]
        owner = entity(f["Owner"])
        channel = next((o for o in same if o["type"] == CHANNEL and o["tick"] == dash["end"] and
                        entity(o["samples"][0]["fields"]["Owner"]) == owner), None)
        impacts = []
        if channel:
            for o in same:
                cf = o["samples"][0]["fields"]
                if o["type"] in (PUSH,SNARE) and channel["tick"] <= o["tick"] <= channel["end"] and entity(cf["Owner"]) == owner:
                    impacts.append(dict(tick=o["tick"], type=o["type"], target=entity(cf["Target"]), fields=cf))
        end = (channel or dash)["end"]
        orb = None
        for obj in objects:
            if obj["type"]!=ORB or obj["tick"]>t or obj["end"] is not None and obj["end"]<=t:
                continue
            state = dict(health=60.,position=[0.,0.])
            frames = []
            for sample in obj["samples"]:
                field=sample["fields"]
                if "Health" in field:state["health"]=float(field["Health"])
                if "Position" in field:state["position"]=vector(field["Position"])
                frames.append((sample["tick"],dict(state)))
            def orb_state(tick):
                return next((value for z,value in reversed(frames) if z<=tick),dict(health=60.,position=[0.,0.]))
            orb=dict(id=obj["entity"],before=orb_state(t),impact=orb_state(dash["end"]+3))
            break
        # Capture counter state before impact, including a counter that ends on the impact tick.
        impact = dash["end"]+3
        def active(kind, target):
            return any(o["type"]==kind and o["tick"] < impact and (o["end"] is None or o["end"] >= impact)
                       and entity(o["samples"][0]["fields"]["Target"]) == target for o in objects)
        samples = [dict(tick=z, ms=clock[z]-clock[t], **at(owner,z)) for z in range(t-1,end+2)]
        enemies = [dict(id=who, kind=kind, hearts=active(HEARTS,who), counter=active(TRANCE,who), samples=[at(who,z) for z in range(t-1,end+2)])
                   for who,kind in roster[t].items() if at(who,t) and at(who,t).get("Team") != at(owner,t)["Team"] and at(who,t).get("Health",0)>0]
        cases.append(dict(release=t,dashEnd=dash["end"],channelEnd=channel["end"] if channel else None,
                          channelDirection=vector(channel["samples"][0]["fields"]["Direction"]) if channel else None,
                          endpoint=vector(f["TargetPosition"]),owner=owner,rites=rites.get(owner),weaken=active(WEAKEN,owner),orb=orb,route=samples,enemies=enemies,impacts=impacts))
    return dict(recording=path.name, map=header["map"], version=header["version"], decodedSnapshots=coverage.decoded,cases=cases)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for key in ("headers","game","reader","actors","output"):
        p.add_argument(key,type=Path)
    a = p.parse_args()
    headers = [h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines()) if h.get("version")==410 and RAIGON in h.get("championIds",[])]
    recordings=[measure(h,a.game/"Battlerite/NetworkStructure.bin",a.reader,a.actors) for h in headers]
    a.output.write_text(json.dumps(dict(recordings=recordings),indent=2)+"\n")
    print(sum(len(r["cases"]) for r in recordings),"Retribution dashes")
