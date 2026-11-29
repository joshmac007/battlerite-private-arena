"""Decode owner-only slot and group updates in a native replay window."""
import argparse
import json
from pathlib import Path
import struct
import subprocess
import tempfile

from replay_world import Coverage,resolved_snapshots,stock_types


def changes(recording,registry,reader,child,start,end):
    coverage=Coverage()
    times=[]
    with tempfile.TemporaryDirectory() as tmp:
        path=Path(tmp)/"deltas.bin"
        with path.open("wb") as out:
            for _,tick,ms,removed,entries in resolved_snapshots(recording.read_bytes(),coverage,registry):
                if tick>end:break
                if tick<start:continue
                for e,g,w,b in entries:
                    if (e,g)!=child or w:continue
                    times.append((tick,ms))
                    out.write(struct.pack("<ii",b.n,b.b))
                    out.write(b.p)
        subprocess.run([str(reader),"--decode-owner-deltas",str(registry),str(path)],check=True)
        with Path(str(path)+".jsonl").open() as f:
            events=[{"tick":t,"millis":ms,**json.loads(line)} for (t,ms),line in zip(times,f,strict=True)]
    return {"recording":recording.name,"child":child,"start":start,"end":end,"snapshots":coverage.snapshots,
            "unparsedSnapshots":dict(coverage.failures),"events":events}


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("recording","registry","reader","output"):p.add_argument(key,type=Path)
    p.add_argument("--child",required=True,nargs=2,type=int)
    p.add_argument("--ticks",required=True,nargs=2,type=int)
    a=p.parse_args()
    data=changes(a.recording,a.registry,a.reader,tuple(a.child),*a.ticks)
    a.output.write_text(json.dumps(data,indent=2)+"\n",encoding="utf8")
    print(len(data["events"]),"changes;",sum("error" in r for r in data["events"]),"unparsed entries")
