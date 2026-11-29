"""Measure directly cast Glacial Prisms, shield values and nearby enemies in a v410 recording."""
import argparse
import json
from pathlib import Path

from alysia_frost_bolt import ALYSIA, CHILL, actor_states, entity, object_histories, trace
from replay_world import Coverage, snapshots, stock_types

ABILITY, PRISM = 1086412191, 588792919
FIREBALLS, IGNITE = {645237674,417957450}, 26


def measure(replay, registry, readers, record):
    types = stock_types(registry)
    objects, coverage = object_histories(replay, registry, readers/"EntangleReadObjects.exe",
                                         {PRISM, CHILL, IGNITE, *FIREBALLS}, all_fields=True)
    champions = {r["champion"] for r in record["releases"]}
    hist = trace(replay, registry, readers/"GraspCastTrace.exe", [], champions, full_history_types=champions)
    state = actor_states(hist, ("Team","x","y","Health","Shield","MovementSpeed","CastingAbilityType","CastingAbilityCastTime"))
    actors = {(s["actor"],s["generation"]):s["type"] for s in hist["samples"]}
    clocks = Coverage()
    end_ticks = {o["end"]-1 for o in objects if o["type"]==PRISM and o["end"] is not None}
    times, alive_at, present = {}, {}, set()
    for _,tick,ms,removed,changes in snapshots(replay.read_bytes(),clocks,registry):
        times[tick]=ms
        for i,g,_ in removed:present.discard((i,g))
        present.update((i,g) for i,g,w,_ in changes if w and (i,g) in actors)
        if tick in end_ticks:alive_at[tick]=sorted(present)
    if coverage.failures or clocks.failures:raise ValueError("Incomplete world snapshots")
    loadouts = {tuple(r["owner"]):r["equippedBattlerites"] for r in record["releases"] if r["champion"] == ALYSIA}
    rows = []
    for obj in objects:
        if obj["type"] != PRISM:continue
        fields = obj["samples"][0]["fields"]
        if types[int(fields["AbilityType"])] != ABILITY:continue
        owner, target = entity(fields["Owner"]),entity(fields["Target"])
        start, end = obj["tick"],obj["end"]
        onset = start
        while (state(owner,onset-1) or {}).get("CastingAbilityType") == int(fields["AbilityType"]):
            onset -= 1
        samples = [state(target,t) for t in range(start-1,end+1)]
        enemy = []
        for key in alive_at[end-1]:
            at = state(key,end-1)
            if not at or at.get("Team")==state(target,start).get("Team"):continue
            enemy.append(dict(actor=key,champion=actors[key],position=[at["x"],at["y"]],health=at.get("Health")))
        chilled, fireball_hits = [], []
        for o in objects:
            f = o["samples"][0]["fields"]
            if o["type"]==CHILL and o["tick"]==end and types[int(f["AbilityType"])]==ABILITY and entity(f["Owner"])==owner:
                chilled.append(entity(f["Target"]))
            if o["type"] not in FIREBALLS or not start<=o["end"]<=end:continue
            hit=(o.get("removal") or {}).get(-2094430326)
            if hit!=(6,target):continue
            refresh=next((z for z in objects if z["type"]==IGNITE and z["tick"]==o["end"]
                          and entity(z["samples"][0]["fields"]["Target"])==target
                          and z["samples"][0]["fields"]["AbilityType"]==f["AbilityType"]
                          and z["samples"][0]["fields"]["Owner"]==f["Owner"]),None)
            replaced=bool(refresh and any(z["type"]==IGNITE and z["end"]==o["end"] and
                          (z.get("removal") or {}).get(236468642)==(6,tuple(refresh["entity"])) for z in objects))
            fireball_hits.append(dict(tick=o["end"],projectile=o["type"],refresh=replaced))
        rows.append(dict(start=start,end=end,onset=onset,owner=owner,target=target,rites=loadouts[owner],
                         targetChampion=actors[target],ownerPosition=[state(owner,start)[k] for k in ("x","y")],
                         targetPosition=[samples[1][k] for k in ("x","y")],endPosition=[samples[-2][k] for k in ("x","y")],
                         endEnemies=enemy,newChill=chilled,fireballHits=fireball_hits,removal=obj["removal"],duration=float(fields["Duration"]),
                         ms=[times[t] for t in range(start-1,end+1)],shield=[s.get("Shield") for s in samples],
                         speed=[s.get("MovementSpeed") for s in samples],health=[s.get("Health") for s in samples]))
    return dict(recording=replay.name,gameplayVersion=record["gameplayVersion"],map=record["map"],decoded=coverage.decoded,
                shieldObjects=sum(o["type"]==PRISM for o in objects),cases=rows)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("replay","registry","readers","index","output"):parser.add_argument(key,type=Path)
    args=parser.parse_args()
    record,=[r for r in json.loads(args.index.read_bytes())["recordings"] if r["recording"]==args.replay.name]
    args.output.write_text(json.dumps(measure(args.replay,args.registry,args.readers,record),separators=(",",":"))+"\n",encoding="utf8")
