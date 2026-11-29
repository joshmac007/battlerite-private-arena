"""Index Raigon's empowered primaries, their projectiles and the source of each charge."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories
from raigon_sword_slash import RAIGON
from replay_world import stock_types

BUFFS={2019991535,839715930}
SWINGS={1270733915:37028856,1776987221:2096162807}
ACTIVATE=1483820351


def measure(header,registry,reader):
    kinds=BUFFS|set(SWINGS)|set(SWINGS.values())|{ACTIVATE}
    objects,coverage=object_histories(Path(header["file"]),registry,reader,kinds,all_fields=True,precise_vectors=True)
    wire=stock_types(registry)
    def fields(o):return o["samples"][0]["fields"]
    def owner(o):return entity(fields(o)["Owner"])
    results=[];matched=set()
    for hit in (o for o in objects if o["type"] in SWINGS):
        tick=hit["tick"];caster=owner(hit)
        flights=[o for o in objects if o["type"]==SWINGS[hit["type"]] and owner(o)==caster and tick<=o["tick"]<tick+6]
        charges=[o for o in objects if o["type"] in BUFFS and entity(fields(o)["Target"])==caster and o["tick"]<=tick and (o["end"] is None or o["end"]>=tick)]
        for o in flights:
            key=tuple(o["entity"]),o["tick"]
            if key in matched:raise ValueError("A projectile matched multiple melee swings")
            matched.add(key)
        results.append(dict(release=tick,owner=caster,ability=wire[int(fields(hit)["AbilityType"])],meleeType=hit["type"],
                            meleeTargets=fields(hit).get("TargetsHit"),meleeEnd=hit["end"],
                            charges=[dict(kind=o["type"],start=o["tick"],end=o["end"],sourceAbility=wire[int(fields(o)["AbilityType"])]) for o in charges],
                            projectiles=flights))
    total=sum(o["type"] in SWINGS.values() for o in objects)
    return dict(recording=Path(header["file"]).name,map=header["map"],version=header["version"],decodedSnapshots=coverage.decoded,
                explicitActivations=sum(o["type"]==ACTIVATE for o in objects),cases=results,projectiles=total,unmatchedProjectiles=total-len(matched))


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","game","reader","output"):p.add_argument(key,type=Path)
    args=p.parse_args()
    hs=[h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines()) if h.get("version")==410 and RAIGON in h.get("championIds",[])]
    records=[measure(h,args.game/"Battlerite/NetworkStructure.bin",args.reader) for h in hs]
    if not any(r["cases"] for r in records):raise ValueError("No empowered primary releases")
    args.output.write_text(json.dumps(dict(recordings=records),indent=2)+"\n")
    for r in records:print(r["recording"],len(r["cases"]),"melee releases,",r["projectiles"],"projectiles,",r["unmatchedProjectiles"],"unmatched")
