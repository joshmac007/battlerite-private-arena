"""Collect Poloma's Spirit Guide and Soul Transfer launches and recast travel from retail matches."""
import argparse
import json
from bisect import bisect_right
from collections import defaultdict
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from replay_world import stock_wire

POLOMA = 1134478706
ANCHORS = {920831585:54921853, 740507874:2078121068}
SUNRISE_TRANCE = 614983830
RITE_OF_BONES = 1626604741
ZANDER_CARD = 100153
# The installed ability definitions point to separate objects for the projectile and recast.
FAMILIES = (
    ("Spirit Guide", 920831585, 618024029, 1237706436, 602658307),
    ("Soul Transfer", 740507874, 1083345687, 1186741240, 88070464),
)


def measure(header, game, reader, actor_reader):
    recording = Path(header["file"])
    registry = game/"Battlerite/NetworkStructure.bin"
    kinds = {kind for _, _, shot, _, travel in FAMILIES for kind in (shot, travel)}
    kinds.update(ANCHORS.values())
    kinds.update((SUNRISE_TRANCE, RITE_OF_BONES, ZANDER_CARD))
    objects, coverage = object_histories(recording, registry, reader, kinds, all_fields=True, precise_vectors=True)
    heroes = header["championIds"]
    casters = trace(recording, registry, actor_reader, [o["tick"] for o in objects] or [0], heroes, full_history_types=heroes)
    if casters["unparsedActorEntries"] or casters["unparsedWorldSnapshots"] or coverage.failures:
        raise ValueError("Incomplete original recording")
    history = defaultdict(list)
    ticks = defaultdict(list)
    clock = {}
    for row in casters["samples"]:
        clock[row["tick"]] = row["worldMillis"]
        peer = row["actor"], row["generation"]
        state = dict(history[peer][-1]) if history[peer] else {}
        state.update({k: float(v) for k, v in row["fields"].items() if k in ("x", "y", "Energy", "Health", "Team", "MaxRecoveryHealth")})
        state.update({k: v == "True" for k, v in row["fields"].items() if k in ("IsImmaterial", "IsUnHitable", "IsTravelling")})
        if row["equippedBattlerites"] is not None:
            state["rites"] = row["equippedBattlerites"]
        history[peer].append(state)
        ticks[peer].append(row["tick"])

    def at(peer, tick):
        i = bisect_right(ticks[peer], tick)-1
        return history[peer][i] if i >= 0 else {}

    cases = []
    for name, base, projectile, recast, travel in FAMILIES:
        launches = []
        trips = []
        anchors = [o for o in objects if o["type"]==ANCHORS[base]]
        for obj in (o for o in objects if o["type"] in (projectile, travel)):
            f = obj["samples"][0]["fields"]
            who = entity(f["Owner"])
            flying = obj["type"] == travel
            ability = recast if flying else base
            start, end = obj["tick"], obj["end"]
            if who not in history or int(f["AbilityType"]) != stock_wire(registry, ability):
                raise ValueError(f"Unattributed {name} event at {start}")
            case = dict(entity=obj["entity"], owner=who, ability=ability, start=start, end=end,
                        heading=vector(f["Direction"]), battlerites=at(who,start).get("rites"),
                        removal=obj.get("removal"))
            if flying:
                candidates = [s for s in launches if s["owner"] == who and s["start"] < start]
                previous = candidates[-1] if candidates else None
                case.update(precedingLaunch=previous["start"] if previous else None,
                            durationField=float(f["Duration"]), target=entity(f["Target"]),
                            targetPosition=vector(f["TargetPosition"]) if "TargetPosition" in f else None)
                case["travelUpdates"]=[]
                for sample in obj["samples"]:
                    if sample["tick"]>start+2:break
                    fields=sample["fields"]
                    update={"tick":sample["tick"]}
                    if "Duration" in fields:update["seconds"]=float(fields["Duration"])
                    if "TargetPosition" in fields:update["endpoint"]=vector(fields["TargetPosition"])
                    if "Direction" in fields:update["heading"]=vector(fields["Direction"])
                    case["travelUpdates"].append(update)
                if end is not None:
                    case["track"] = [dict(tick=t, millis=clock[t], **{k:v for k,v in at(who,t).items() if k!="rites"})
                                     for t in range(start-1,end+2)]
                linked = [a for a in anchors if a["tick"]<=start<=(a["end"] or start) and
                          entity(a["samples"][0]["fields"]["Owner"])==who]
                if len(linked)==1:
                    fields=linked[0]["samples"][0]["fields"]
                    target=entity(fields.get("RecastTarget"))
                    case["anchor"]=dict(start=linked[0]["tick"],end=linked[0]["end"],target=target,
                                        position=vector(fields["TargetPosition"]) if "TargetPosition" in fields else None,
                                        targetBeforeCast=at(target,start-1) if target in history else None,
                                        targetAtRelease=at(target,start) if target in history else None,
                                        targetNextSnapshot=at(target,start+1) if target in history else None)
                    world_target=next((o for o in objects if o["type"]==RITE_OF_BONES and tuple(o["entity"])==target
                                       and o["tick"]<=start<(o["end"] or start+1)),None)
                    if world_target:
                        path=[]
                        for sample in world_target["samples"]:
                            values=sample["fields"]
                            if sample["tick"]>start+1:break
                            entry={"tick":sample["tick"], "millis":sample["millis"]}
                            if "Health" in values:entry["health"]=float(values["Health"])
                            if "Position" in values:entry["position"]=vector(values["Position"])
                            if "IsTravelling" in values:entry["travelling"]=values["IsTravelling"]=="True"
                            if len(entry)>2:path.append(entry)
                        cards=[dict(tick=o["end"], type=o["type"], owner=entity(o["samples"][0]["fields"]["Owner"]))
                               for o in objects if o["type"]==ZANDER_CARD and o["end"] is not None and
                               linked[0]["tick"] < o["end"] <= start and
                               (o.get("removal") or {}).get(-2094430326)==(6,target)]
                        case["anchor"]["worldTarget"]=dict(type=RITE_OF_BONES,name="RiteOfBonesObject",entity=target,
                            spawn=world_target["tick"],end=world_target["end"],observations=path,interveningTrickShotHits=cards)
                trips.append(case)
            else:
                case.update(origin=vector(f["StartPosition"]), range=float(f["Range"]))
                anchor=next((a for a in anchors if a["tick"]==end and entity(a["samples"][0]["fields"]["Owner"])==who),None)
                if anchor:
                    fields=anchor["samples"][0]["fields"]
                    peer=entity(fields.get("RecastTarget"))
                    case["impact"]=dict(recastSlot=int(fields["RecastSlotId"]),target=peer,
                                        position=vector(fields["TargetPosition"]) if "TargetPosition" in fields else None,
                                        ownerBefore=at(who,end-1),ownerAfter=at(who,end),
                                        targetBefore=at(peer,end-1) if peer in history else None,
                                        targetAfter=at(peer,end) if peer in history else None)
                    removed=obj.get("removal") or {}
                    counter=removed.get(-1242974177)
                    if counter:
                        trance=next((o for o in objects if o["type"]==SUNRISE_TRANCE and tuple(o["entity"])==counter[1]
                                     and o["tick"]<=end==o["end"]),None)
                        if trance:
                            defender=entity(trance["samples"][0]["fields"]["Target"])
                            case["sunriseAtImpact"]=at(defender,end-1)
                launches.append(case)
        cases.append(dict(ability=name, launches=launches, recasts=trips))
    return dict(recording=recording.name, map=header["map"], gameplayVersion=header["version"],
                decodedSnapshots=coverage.decoded, cases=cases)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("headers", "game", "reader", "actors", "output"):
        parser.add_argument(field, type=Path)
    args = parser.parse_args()
    headers = map(json.loads, args.headers.read_text("utf-8-sig").splitlines())
    reports = [measure(h, args.game, args.reader, args.actors) for h in headers
               if h.get("version") == 410 and POLOMA in h.get("championIds", [])]
    if not reports:
        raise ValueError("No original v410 Poloma recordings")
    report = dict(recordings=reports, scope="Per-owner public object and actor histories. A preceding launch is a chronological association. Missing target positions and private energy remain unknown.")
    args.output.write_text(json.dumps(report, indent=2)+"\n", encoding="utf8")
    for report in reports:
        print(report["recording"], [(c["ability"],len(c["launches"]),len(c["recasts"])) for c in report["cases"]])
