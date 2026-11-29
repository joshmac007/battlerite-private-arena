"""Measure Fireball cast progress with original world time and the native actor's cast clock."""
import argparse
from collections import Counter
import json
from pathlib import Path
import struct
import subprocess
import tempfile
from statistics import median
from replay_world import Coverage,resolved_snapshots,stock_types


def object_state_fields(path,wanted,registry,reader,kind,window_only=False):
    fields={}
    coverage=Coverage()
    with tempfile.TemporaryDirectory() as tmp:
        batch=Path(tmp)/"ashka.bin"
        keys=[]
        with batch.open("wb") as f:
            last=max(k[0] for k in wanted) if window_only else None
            for _,tick,ms,removed,changed in resolved_snapshots(path.read_bytes(),coverage,registry):
                if last is not None and tick>last:break
                for i,g,w,b in changed:
                    if (tick,i,g) not in wanted:continue
                    keys.append((tick,i,g,ms))
                    f.write(struct.pack("<iii",kind,b.n,b.b))
                    f.write(b.p)
        subprocess.run([str(reader),str(registry),str(batch),"--all-field-names",str(kind)],check=True)
        with Path(str(batch)+".jsonl").open() as f:
            for (tick,i,g,ms),line in zip(keys,f,strict=True):
                row=json.loads(line)
                if row["error"]:raise ValueError(row["error"])
                fields.setdefault((tick,i,g),(ms,{}))[1].update(row["fields"])
    if coverage.failures:raise ValueError(dict(coverage.failures))
    return fields


def ashka_actor_fields(path,wanted,registry,reader,window_only=False):
    return object_state_fields(path,wanted,registry,reader,1,window_only)


def measure(header,encounters,registry,reader):
    path=Path(header["file"])
    types=stock_types(registry)
    casts=encounters["casts"]
    wanted={(i,*event["owner"]) for event in casts for i in range(event["tick"]-29,event["tick"]+12)}
    fields=ashka_actor_fields(path,wanted,registry,reader)
    cases=[]
    for event in casts:
        t=event["tick"]
        owner=event["owner"]
        source=str(types.index(event["ability"]))
        before=[(j,fields[(j,*owner)]) for j in range(t-27,t) if (j,*owner) in fields]
        flags=[(j,ms) for j,(ms,f) in before if f.get("CastingAbilityType")==source and f.get("IsCasting")=="True"]
        if not flags:continue
        # Discard an earlier cast of the same ability if a later explicit clear occurred.
        clear=max((j for j,(_,f) in before if f.get("IsCasting")=="False"),default=t-28)
        flags=[p for p in flags if p[0]>clear]
        if not flags:continue
        first,ms=flags[0]
        clock=[(j,ts,float(f["CastingAbilityCastTime"])) for j,(ts,f) in before
               if j>=first and f.get("CastingAbilityCastTime") and float(f["CastingAbilityCastTime"])>0]
        post=[(j,*fields[(j,*owner)]) for j in range(t,t+12) if (j,*owner) in fields]
        onset=next((j for j,_,f in post if f.get("IsPostCasting")=="True"),None)
        cleared=next((j for j,_,f in post if onset is not None and j>onset and f.get("IsPostCasting")=="False"),None)
        post_clock=[(j,ts,float(f["CastingAbilityPostCastTime"])) for j,ts,f in post
                    if onset is not None and j>=onset and (cleared is None or j<cleared) and "CastingAbilityPostCastTime" in f]
        rates=[(b[2]-a[2])*1000/(b[1]-a[1]) for a,b in zip(clock,clock[1:]) if b[1]>a[1] and b[2]>a[2]]
        rates.sort()
        cases.append({"release":t,"ability":event["ability"],"owner":owner,"rites":event["equippedBattlerites"],
                      "firstObservedWindup":first,"fromFirstFlagTicks":t-first,"fromFirstFlagMillis":event["worldMillis"]-ms,
                      "castProgressSamples":clock,"medianCastClockRate":median(rates) if rates else None,
                      "firstObservedPostCast":onset,"firstObservedPostCastClear":cleared,
                      "postCastClearFromRelease":cleared-t if cleared is not None else None,"postCastProgressSamples":post_clock})
    return {"recording":path.name,"version":header["version"],"map":header["map"],"matchType":header["matchType"],
            "unparsedSnapshots":{},"castsWithObservableWindup":len(cases),"cases":cases}


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","encounters","registry","reader","output"):p.add_argument(key,type=Path)
    a=p.parse_args()
    h={Path(r["file"]).name:r for r in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    records=[measure(h[r["recording"]],r,a.registry,a.reader) for r in json.loads(a.encounters.read_bytes())["recordings"]]
    a.output.write_text(json.dumps({"scope":"First explicit casting and post-cast observations and native elapsed clocks. A flag can first appear after an input. A post-cast clear measures a state transition. The first tick accepting new player input remains unknown.","recordings":records},indent=2)+"\n",encoding="utf8")
    for r in records:print(r["recording"],Counter(c["fromFirstFlagTicks"] for c in r["cases"]),Counter(round(c["medianCastClockRate"],1) for c in r["cases"] if c["medianCastClockRate"]))
