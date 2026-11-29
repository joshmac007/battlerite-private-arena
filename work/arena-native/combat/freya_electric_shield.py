"""Extract Electric Shield reactions from the original match, including each attributed recipient."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from replay_world import stock_types
from trick_shot_impacts import actor_states

FREYA, ABILITY, CHANNEL = 1606711539, 98085269, 1010504468
SECONDARY, STATIC, SLOW, PUSH = 879400155, 1714635524, 2046833332, 39
ROOK, ROOK_BALL = 1318732017, 2121286570


def measure(header, registry, reader, actors):
    file = Path(header["file"])
    types = stock_types(registry)
    candidates = {CHANNEL, SECONDARY, STATIC, SLOW, PUSH}
    if ROOK in header["championIds"]:
        candidates.add(ROOK_BALL)
    objects, coverage = object_histories(file, registry, reader, candidates, all_fields=True, precise_vectors=True)
    rushes = [o for o in objects if o["type"] == ROOK_BALL]
    by_owner = {}
    for obj in objects:
        fields = obj["samples"][0]["fields"]
        if "AbilityType" in fields and types[int(fields["AbilityType"])] == ABILITY:
            by_owner.setdefault(entity(fields["Owner"]), []).append(obj)
    trace_data = trace(file, registry, actors, [], header["championIds"], full_history_types=header["championIds"])
    states = actor_states(trace_data, ("Health","Shield","Energy","Team","x","y"))
    cases = []
    for owner, instances in by_owner.items():
        channels = [o for o in instances if o["type"] == CHANNEL]
        for index, channel in enumerate(channels):
            start, end = channel["tick"], channel["end"]
            next_cast = channels[index+1]["tick"] if index+1 < len(channels) else float("inf")
            activations = {o["samples"][0]["fields"]["ServerCreateTime"]:o["tick"] for o in instances
                           if o["type"]==SECONDARY and start<=o["tick"]<next_cast}
            effects = []
            for obj in instances:
                if obj["type"] == CHANNEL or not start <= obj["tick"] < next_cast:
                    continue
                fields = obj["samples"][0]["fields"]
                tick = obj["tick"]
                reaction = activations.get(fields["ServerCreateTime"])
                if end is not None and tick>end and (reaction is None or reaction>end):
                    raise ValueError(f"Unattributed Electric Shield effect at {tick} in {file.name}")
                target = entity(fields["Target"])
                effect=dict(type=obj["type"], start=tick, millis=obj["millis"], reactionTick=reaction, end=obj["end"], target=target, duration=float(fields["Duration"]),
                                    beforeTarget=states(target,tick-1), afterTarget=states(target,tick), beforeOwner=states(owner,tick-1),
                                    afterOwner=states(owner,tick), fields=fields)
                if obj["type"] == STATIC:
                    effect["incomingRush"] = next((dict(type=r["type"], ability=types[int(f["AbilityType"])],
                        start=r["tick"], end=r["end"], owner=target) for r in rushes
                        if r["tick"] <= tick and (r["end"] is None or tick <= r["end"])
                        for f in [r["samples"][0]["fields"]] if entity(f["Owner"]) == target), None)
                if obj["type"]==PUSH and obj["end"] is not None:
                    effect["travel"]=[dict(tick=t,owner=states(owner,t),target=states(target,t)) for t in range(tick-1,obj["end"]+1)]
                effects.append(effect)
            cases.append(dict(start=start, end=end, startMillis=channel["millis"], endMillis=channel.get("endMillis"),
                              owner=owner, serverStart=float(channel["samples"][0]["fields"]["ServerCreateTime"]),
                              declaredDuration=float(channel["samples"][0]["fields"]["Duration"]),
                              effects=effects, rites=next((s["equippedBattlerites"] for s in reversed(trace_data["samples"])
                                            if (s["actor"],s["generation"])==owner and s["tick"]<=start and s["equippedBattlerites"] is not None),None)))
    return dict(recording=file.name,version=header["version"],map=header["map"],decodedSnapshots=coverage.decoded,cases=cases)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","game","reader","actors","output"):p.add_argument(name,type=Path)
    p.add_argument("--version",type=int,required=True,choices=(409,410))
    a=p.parse_args()
    registry=a.game/("Battlerite" if a.version==410 else "Old/409")/"NetworkStructure.bin"
    records=[measure(h,registry,a.reader,a.actors) for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())
             if h.get("version")==a.version and FREYA in h.get("championIds",())]
    a.output.write_text(json.dumps(dict(recordings=records,scope="Public cast objects, effects attributed to Electric Shield, and actor snapshots surrounding each pull. Missing fields are unknown."),indent=2)+"\n")
    print([(r["recording"],len(r["cases"])) for r in records])
