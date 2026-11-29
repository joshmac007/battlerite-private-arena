"""Extract observed champion states surrounding a cast; absent values remain absent."""
import argparse
import json
from collections import Counter
from pathlib import Path
from struct import pack
import subprocess
import tempfile

from replay_world import Coverage, resolved_snapshots, snapshots, stock_types
from shield_dash_evidence import EquippedRites


def object_histories(path,registry,reader,candidates,*,through_tick=None,all_fields=False,precise_vectors=False):
    """Decode updates and typed removals for each observed lifetime of the requested native types."""
    types=stock_types(registry)
    live={}
    objects=[]
    entries=[]
    coverage=Coverage()
    with tempfile.TemporaryDirectory() as tmp:
        batch=Path(tmp)/"objects.bin"
        with batch.open("wb") as f:
            for _,tick,ms,removed,changed in resolved_snapshots(path.read_bytes(),coverage,registry):
                if through_tick is not None and tick > through_tick:
                    break
                for i,g,payload in removed:
                    obj=live.pop((i,g),None)
                    if obj is not None:obj.update(end=tick,endMillis=ms,removal=payload)
                for i,g,w,b in changed:
                    if w and types[w] in candidates and (i,g) not in live:
                        obj={"entity":[i,g],"type":types[w],"tick":tick,"millis":ms,"samples":[],"end":None}
                        objects.append(obj)
                        live[i,g]=obj
                    obj=live.get((i,g))
                    if obj is None:continue
                    entries.append((obj,tick,ms))
                    f.write(pack("<3i",obj["type"],b.n,b.b))
                    f.write(b.p)
        if coverage.failures:raise ValueError(dict(coverage.failures))
        flags=["--all-field-names"] if all_fields else []
        if precise_vectors:flags.append("--precise-vectors")
        subprocess.run([str(reader),str(registry),str(batch),*flags,*map(str,sorted(candidates))],check=True)
        with Path(str(batch)+".jsonl").open() as f:
            for (obj,tick,ms),line in zip(entries,f,strict=True):
                parsed=json.loads(line)
                if parsed["error"]:raise ValueError(parsed["error"])
                if not parsed["fields"]:continue
                obj["samples"].append({"tick":tick,"millis":ms,"fields":parsed["fields"]})
    return objects,coverage


def trace(recording, registry, reader, releases, champions, window_only=False, full_history_types=(), full_history_actors=(), include_world_clock=False):
    types=stock_types(registry)
    loadouts=EquippedRites(types)
    windows={tick for release in releases for tick in range(release-18,release+32)}
    end_tick=max(windows) if window_only else None
    reached_end=False
    live={}
    times={}
    observed_rites={}
    coverage=Coverage()
    with tempfile.TemporaryDirectory() as tmp:
        data=Path(tmp)/"actors.bin"
        with data.open("wb") as out:
            for _,tick,millis,removed,changes in snapshots(recording.read_bytes(),coverage,registry):
                if end_tick is not None and tick>end_tick:
                    reached_end=True
                    break
                if include_world_clock and tick in windows:times[tick]=millis
                loadouts.snapshot(removed,changes)
                for ent,gen,_ in removed:
                    if live.get(ent,(None,None))[0]==gen:live.pop(ent)
                for ent,gen,wire,entry in changes:
                    if wire:
                        live[ent]=(gen,types[wire] if wire<len(types) else None)
                    generation,kind=live.get(ent,(None,None))
                    if kind in champions and (tick in windows or kind in full_history_types or (ent,generation) in full_history_actors):
                        times[tick]=millis
                        observed_rites[tick,ent,generation]=loadouts.rites.get((ent,generation))
                        out.write(pack("<6i",tick,ent,generation,kind,entry.n,entry.b))
                        out.write(entry.p)
        if window_only and not reached_end:
            raise ValueError("Replay ended before the full requested cast window was observed")
        output=subprocess.check_output([str(reader),str(registry),str(data),*map(str,champions)])
    rows=[json.loads(line) for line in output.splitlines()]
    for row in rows:
        row["worldMillis"]=times[row["tick"]]
        row["equippedBattlerites"]=observed_rites[row["tick"],row["actor"],row["generation"]]
    errors=Counter(row["error"] for row in rows if row["error"])
    return {**({"clockMillis":{t:ms for t,ms in times.items() if t in windows}} if include_world_clock else {}),"recording":recording.name,"schema":str(registry.name),"releaseTicks":releases,
            "worldSnapshots":coverage.snapshots,"unparsedWorldSnapshots":dict(coverage.failures),
            "actorEntries":len(rows),"unparsedActorEntries":dict(errors),"samples":rows}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("recording","registry","reader","output"):cli.add_argument(key,type=Path)
    cli.add_argument("--releases",nargs="+",type=int,required=True)
    cli.add_argument("--champions",nargs="+",type=int,required=True)
    args=cli.parse_args()
    report=trace(args.recording,args.registry,args.reader,args.releases,args.champions)
    args.output.write_text(json.dumps(report,separators=(",",":")),"utf-8")
    print(report["actorEntries"],"actor entries;",report["unparsedActorEntries"])
