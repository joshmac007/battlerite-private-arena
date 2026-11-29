"""Index Bakko's native leap releases, landing effects and recorded loadouts."""
import argparse
import json
from pathlib import Path

from replay_world import Coverage, snapshots, stock_types
from shield_dash_evidence import CARRY, STUN, HEROIC_CHARGE, EquippedRites, entity_id, state_fields, read_dash_travel_fields

BAKKO=1422481252
LEAPS={2145666059:1353508382,1300686631:1383890402,1836897693:139760641}


def point(bits):
    return [bits.get(16)/100-300,bits.get(16)/100-300]


def scan(path,registry,through=None,heroic_charge=False):
    types=stock_types(registry)
    coverage=Coverage()
    rites=EquippedRites(types)
    live,latest,casts={},{},[]
    travel={HEROIC_CHARGE:16920816} if heroic_charge else LEAPS
    effect_types=(CARRY,STUN,39) if heroic_charge else (37,39,1092904491)
    event_key="effects" if heroic_charge else "landingEffects"
    for _,tick,_,removed,changes in snapshots(path.read_bytes(),coverage,registry):
        if through is not None and tick>through:break
        for ent,gen,_ in removed:
            effect=live.pop((ent,gen),None)
            if effect is not None:effect["removedTick"]=tick
        rites.snapshot(removed,changes)
        spawns=[(types[w],(e,g),b) for e,g,w,b in changes if w and types[w] in (*travel,*effect_types)]
        for kind,key,bits in sorted(spawns,key=lambda s:s[0] not in travel):
            if key in live:continue
            if kind in travel:
                if kind==HEROIC_CHARGE:
                    f=read_dash_travel_fields(bits)
                    owner,wire,endpoint=f.get(15),f.get(16),f.get(13)
                    duration=f[7]/100 if 7 in f else None
                else:
                    f=state_fields(bits,(4,6,11),(point,16,"label",1,7,18,7,19,entity_id,entity_id,14))
                    owner,wire,endpoint=f.get(9),f.get(10),f.get(0)
                    duration=f[5]/100 if 5 in f else None
                if not owner or wire is None or types[wire]!=travel[kind]:continue
                cast={"release":tick,"owner":owner,"object":kind,"ability":travel[kind],"endpoint":endpoint,
                      "duration":duration,"removedTick":None,event_key:[],
                      "equippedBattlerites":rites.rites.get(owner)}
                latest[owner]=live[key]=cast
                casts.append(cast)
            else:
                if kind==39:
                    def float_field(b):
                        b.align()
                        return b.get(32)
                    f=state_fields(bits,(4,6,11),(float_field,point,"label",1,7,18,7,19,entity_id,entity_id,14))
                    owner,target,ability=f.get(9),f.get(8),types[f.get(10,0)]
                elif kind==37:
                    f=state_fields(bits,(3,5,10),(7,"label",1,7,18,7,19,entity_id,entity_id,14))
                    owner,target,ability=f.get(8),f.get(7),types[f.get(9,0)]
                else:
                    f=state_fields(bits,(2,4,9),("label",1,7,18,7,19,entity_id,entity_id,14))
                    owner,target,ability=f.get(7),f.get(6),types[f.get(8,0)]
                cast=latest.get(owner)
                if cast and cast["ability"]==ability and 0<=tick-cast["release"]<=60:
                    effect={"tick":tick,"object":kind,"target":target,"removedTick":None}
                    if kind==37:effect.update(factor=f.get(0,0)/100,duration=f.get(4,0)/100)
                    live[key]=effect
                    cast[event_key].append(effect)
    else:
        if through is not None:raise ValueError("Incomplete leap observation window")
    if coverage.failures:raise ValueError((path,coverage.failures))
    return {"recording":path.name,"snapshots":coverage.snapshots,"unparsedSnapshots":dict(coverage.failures),"casts":casts}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","game","output"):cli.add_argument(key,type=Path)
    cli.add_argument("--heroic-charge",action="store_true",help="Index the ultimate's travel, carry, stun and knockback events.")
    args=cli.parse_args()
    results=[]
    for line in args.headers.read_text("utf-8-sig").splitlines():
        h=json.loads(line)
        if BAKKO not in h.get("championIds",[]) or h.get("version") not in (409,410):continue
        reg=args.game/("Battlerite" if h["version"]==410 else "Old/409")/"NetworkStructure.bin"
        results.append(dict(scan(Path(h["file"]),reg,heroic_charge=args.heroic_charge),gameplayVersion=h["version"],map=h["map"]))
    args.output.write_text(json.dumps(results,indent=2)+"\n","utf-8")
    print(sum(len(r["casts"]) for r in results),"travel releases in",len(results),"original recordings.")
