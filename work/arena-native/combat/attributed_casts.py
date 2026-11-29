"""Index original releases whose owner, ability and cast-object type agree with the champion's kit."""
import argparse
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
import json
from pathlib import Path
import re
from struct import pack
import subprocess
import tempfile

from replay_world import Coverage, snapshots, stock_types
from shield_dash_evidence import EquippedRites


def entity(value):
    match=re.fullmatch(r"\{\s*Id:\s*(\d+)\s+Gen:\s*(\d+)\s*\}",value or "")
    return tuple(map(int,match.groups())) if match else None


def profile(job):
    h,registry,reader,kits=job
    p=Path(h["file"])
    types=stock_types(registry)
    wanted={effect for champion in h["championIds"] for effect in kits.get(champion,{}).values() if effect}
    rites=EquippedRites(types)
    live,heroes={},{}
    coverage=Coverage()
    candidates=[]
    reasons=Counter()
    errors=Counter()
    events=[]
    with tempfile.TemporaryDirectory() as temp:
        path=Path(temp)/"states.bin"
        with path.open("wb") as out:
            for _,tick,_,removed,changes in snapshots(p.read_bytes(),coverage,registry):
                rites.snapshot(removed,changes)
                for e,g,_ in removed:
                    live.pop((e,g),None)
                    heroes.pop((e,g),None)
                for e,g,w,_ in changes:
                    if w and types[w] in kits:heroes[e,g]=types[w]
                for e,g,w,b in changes:
                    if not w or types[w] not in wanted or (e,g) in live:continue
                    kind=types[w]
                    live[e,g]=kind
                    owners={key:(champion,rites.rites.get(key)) for key,champion in heroes.items()}
                    candidates.append((tick,e,g,kind,owners))
                    out.write(pack("<3i",kind,b.n,b.b))
                    out.write(b.p)
        if candidates:
            kinds=sorted({c[3] for c in candidates})
            subprocess.run([str(reader),str(registry),str(path),*map(str,kinds)],check=True,stdout=subprocess.DEVNULL)
            rows=Path(str(path)+".jsonl").read_bytes().splitlines()
            if len(rows)!=len(candidates):
                raise ValueError(f"{p.name}: read {len(rows)} of {len(candidates)} native entries")
            for (tick,e,g,kind,owners),line in zip(candidates,rows):
                row=json.loads(line)
                if row["error"]:
                    errors[row["error"]]+=1
                    continue
                f=row["fields"]
                owner=entity(f.get("Owner"))
                champion,loadout=owners.get(owner,(None,None))
                if champion is None:
                    reasons["ownerAbsentOrNotAnObservedChampion"]+=1
                    continue
                wire=int(f.get("AbilityType",0))
                ability=types[wire] if 0<wire<len(types) else None
                if ability is None or kits[champion].get(ability)!=kind:
                    reasons["sourceAbilityAbsentOrCastObjectDiffers"]+=1
                    continue
                events.append({"tick":tick,"entity":[e,g],"object":kind,"owner":owner,"champion":champion,
                               "ability":ability,"equippedBattlerites":loadout,"target":entity(f.get("Target"))})
    return {"recording":p.name,"gameplayVersion":h["version"],"assetRevision":h.get("assetRevision"),
            "matchType":h.get("matchType"),"map":h["map"],"worldSnapshots":coverage.snapshots,
            "unparsedSnapshots":dict(coverage.failures),"firstFailedTicks":coverage.first_failed_ticks,
            "removalsWithPayload":coverage.payloads,"castObjectCandidates":len(candidates),
            "unparsedObjectStates":dict(errors),"unattributed":dict(reasons),"releases":events}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","inventory","game","reader","output"):
        cli.add_argument(name,type=Path)
    cli.add_argument("--versions",type=int,nargs="+",default=[410])
    cli.add_argument("--workers",type=int,default=3)
    args=cli.parse_args()
    roster=json.loads(args.inventory.read_bytes())["champions"]
    kits={c["id"]:{a["id"]:a["castObject"] for a in [*c["abilities"],*c["additionalAbilityDefinitions"]]} for c in roster}
    headers=[json.loads(line) for line in args.headers.read_text("utf-8-sig").splitlines() if line]
    jobs=[(h,args.game/("Battlerite" if h["version"]==410 else "Old/"+str(h["version"]))/"NetworkStructure.bin",args.reader,kits)
          for h in headers if h.get("version") in args.versions and any(k in kits for k in h.get("championIds",[]))]
    with ProcessPoolExecutor(max_workers=args.workers) as pool:
        records=list(pool.map(profile,jobs))
    result={"scope":"Original release attribution from the observed champion entity, native AbilityType and the cast object declared by that champion. Only the effect's state table is decoded. Missing equipped battlerites are unknown. These observations establish release, not hit or behavior parity.","recordings":records}
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    print(sum(len(r["releases"]) for r in records),"attributed native releases across",len(records),"recordings.")
