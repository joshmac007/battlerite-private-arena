"""Index complete original owner HUDs, with exact slot, group and charge tables."""
import argparse
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import tempfile

from replay_world import Bits, Coverage, snapshots, stock_types
from shield_dash_evidence import EquippedRites


def scan(job):
    header,game,reader,champions=job
    version=header["version"]
    registry=game/("Battlerite" if version==410 else f"Old/{version}")/"NetworkStructure.bin"
    types=stock_types(registry)
    owner_wire=types.index(836664685)
    coverage=Coverage()
    rites=EquippedRites(types)
    live={}
    candidates=[]
    seen=set()
    counts=Counter()
    path=Path(header["file"])
    with tempfile.TemporaryDirectory() as directory:
        batch=Path(directory)/"owner-states.bin"
        with batch.open("wb") as stream:
            for _,tick,_,removed,changes in snapshots(path.read_bytes(),coverage,registry):
                for e,g,_ in removed:
                    live.pop((e,g),None)
                for e,g,w,_ in changes:
                    if w and types[w] in champions:
                        live[e,g]=types[w]
                rites.snapshot(removed,changes)
                for e,g,w,b in changes:
                    if w!=owner_wire:continue
                    counts["abilitySystemSpawns"]+=1
                    bits=Bits(b.p,b.n,b.b)
                    if not bits.get(1) or not bits.get(1) or not bits.get(1):
                        counts["withoutOwnerBaselineHeader"]+=1
                        continue
                    parent=bits.get(10),bits.get(8)
                    champion=live.get(parent)
                    if champion is None:
                        counts["noObservedPlayableParent"]+=1
                        continue
                    identity=(e,g,parent)
                    if identity in seen:continue
                    seen.add(identity)
                    candidates.append({"tick":tick,"child":[e,g],"owner":parent,"champion":champion,
                                       "equippedBattlerites":rites.rites.get(parent)})
                    stream.write(struct.pack("<ii",b.n,b.b))
                    stream.write(b.p)
        tables={}
        if candidates:
            subprocess.run([str(reader),"--decode-baselines",str(registry),str(batch)],check=True)
            with Path(str(batch)+".jsonl").open() as rows:
                for event,line in zip(candidates,rows,strict=True):
                    state=json.loads(line)
                    if "error" in state:
                        event.update(state)
                        continue
                    if (state.pop("parent"),state.pop("generation"))!=event["owner"]:
                        raise ValueError("Mismatched owner")
                    key=hashlib.sha256(json.dumps(state,sort_keys=True).encode()).hexdigest()
                    tables[key]=state
                    event["table"]=key
    return ({"recording":path.name,"gameplayVersion":version,"map":header["map"],"matchType":header.get("matchType"),
             "snapshots":coverage.snapshots,"unparsedSnapshots":dict(coverage.failures),
             "counts":dict(counts),"candidates":candidates}, tables)


def attach_binding_comparison(result,roster):
    keys=("M1","M2","Space","Q","E","R","F")
    pairs={(e["champion"],e["table"]) for r in result["recordings"] for e in r["candidates"] if "table" in e}
    layouts=[]
    for champion,digest in sorted(pairs):
        c=roster[champion]
        bound=result["tables"][digest]["boundTypes"]
        layouts.append({"champion":c["name"],"championId":champion,"table":digest,
                        "primaryDifferencesFromInstalledV410":{
                            key:{"declared":c["bindings"][key],"observed":bound[i]}
                            for i,key in enumerate(keys) if c["bindings"][key]!=bound[i]}})
    result["layouts"]=layouts
    # The native registry uses these field hashes even when a value differs
    # from the default. This label was resolved against Gameplay.go.bin.
    result["fieldNamesByHash"]={"-625296199":"Stacks"}
    return result


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","inventory","game","reader","output"):parser.add_argument(name,type=Path)
    parser.add_argument("--version",type=int,choices=(409,410),default=410)
    parser.add_argument("--workers",type=int,default=2)
    args=parser.parse_args()
    roster={c["id"]:c for c in json.loads(args.inventory.read_bytes())["champions"]}
    headers=[json.loads(s) for s in args.headers.read_text("utf-8-sig").splitlines() if s]
    jobs=[(h,args.game,args.reader,set(roster)) for h in headers if h.get("version")==args.version and h.get("championIds")]
    records=[]
    tables={}
    with ProcessPoolExecutor(max_workers=args.workers) as pool:
        for rec,found in pool.map(scan,jobs):
            records.append(rec)
            tables.update(found)
    observed={c["champion"] for r in records for c in r["candidates"] if "table" in c}
    result={"gameplayVersion":args.version,"observedChampions":sorted(roster[i]["name"] for i in observed),
            "scope":"Complete observed owner snapshots on playable champion entities, with the original grouped ability rows and all 17 bindings. Tables are indexed by their decoded contents. Missing owner snapshots leave the original hotbar unknown. These records establish controls and grouping only.",
            "recordings":records,"tables":tables}
    attach_binding_comparison(result,roster)
    args.output.write_text(json.dumps(result,indent=2)+"\n","utf-8")
    print(len(records),"recordings;",len(tables),"distinct tables;",result["observedChampions"])
