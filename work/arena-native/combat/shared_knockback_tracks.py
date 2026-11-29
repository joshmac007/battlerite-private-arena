"""Index the same retail knockback object across champions, with owner, loadout and trajectory."""
import argparse
from collections import Counter
import json
from pathlib import Path
from statistics import median
import struct
import subprocess
import tempfile

from attributed_casts import entity
from fire_storm_push_tracks import motion_rows
from replay_world import Coverage,resolved_snapshots,stock_types
from shield_dash_evidence import EquippedRites


def validate_curve(records):
    def eligible(r):
        samples=r["samples"]
        return (r["startObservation"]==r["impact"] and .5<r.get("distanceToEndpoint",0)<7 and samples
                and max(s["offAxis"] for s in samples)<.07
                and any(s["durationFraction"]>=.85 and abs(s["along"]-1)<.065 for s in samples))
    sets=[(rec["recording"],[row for row in rec["tracks"] if eligible(row)]) for rec in records]
    sets=[(name,rows) for name,rows in sets if rows]
    if len(sets)<2:return None
    name,train=sets[0]
    slopes=[]
    for row in train:
        for s in row["samples"]:
            t=s["durationFraction"]
            if .1<t<.6:slopes.append((s["along"]-3*t*t+2*t**3)/(t*(1-t)**2))
    if not slopes:return None
    held=[]
    for recording,rows in sets[1:]:
        curved=[]
        linear=[]
        for row in rows:
            for s in row["samples"]:
                t=s["durationFraction"]
                if not 0<t<1:continue
                curved.append(abs(s["along"]-t*(2.5+t*(-2+.5*t))))
                linear.append(abs(s["along"]-t))
        if curved:held.append({"recording":recording,"tracks":len(rows),"samples":len(curved),
                              "medianCurvedError":median(curved),"medianLinearError":median(linear)})
    return {"selection":"Origin observed at impact, traveled 0.5–7 units to the endpoint, all observed positions within 0.07 units of that line, at least one observation late in flight within 6.5% of the endpoint. Error is measured as a fraction of endpoint distance using recorded elapsed time.",
            "fitRecording":name,"fitSamples":len(slopes),"medianStartTangent":median(slopes),"privateStartTangent":2.5,"heldOut":held}


def scan(header,kit,registry,reader,actor_reader):
    path=Path(header["file"])
    types=stock_types(registry)
    status_wire=types.index(39)
    coverage=Coverage()
    loadouts=EquippedRites(types)
    live={}
    heroes={}
    cases=[]
    with tempfile.TemporaryDirectory() as tmp:
        batch=Path(tmp)/"pushes.bin"
        with batch.open("wb") as out:
            for _,tick,ms,removed,changes in resolved_snapshots(path.read_bytes(),coverage,registry):
                loadouts.snapshot(removed,changes)
                for i,g,payload in removed:
                    heroes.pop((i,g),None)
                    ended=live.pop((i,g),None)
                    if ended is not None:ended["end"]=tick
                for i,g,w,_ in changes:
                    if w and types[w] in kit:heroes[i,g]=types[w]
                for i,g,w,b in changes:
                    if w!=status_wire or (i,g) in live:continue
                    push={"tick":tick,"millis":ms,"end":None,"owners":{key:(hero,loadouts.rites.get(key)) for key,hero in heroes.items()}}
                    live[i,g]=push
                    cases.append(push)
                    out.write(struct.pack("<iii",39,b.n,b.b));out.write(b.p)
        if coverage.failures:raise ValueError(coverage.failures)
        subprocess.run([str(reader),str(registry),str(batch),"39"],check=True)
        accepted=[]
        omissions=Counter()
        for case,line in zip(cases,Path(str(batch)+".jsonl").read_bytes().splitlines(),strict=True):
            row=json.loads(line)
            if row["error"]:raise ValueError(row["error"])
            f=row["fields"]
            owner=entity(f.get("Owner"))
            champion,rites=case.pop("owners").get(owner,(None,None))
            ability=types[int(f.get("AbilityType",0))]
            if ability not in kit.get(champion,{}):omissions["sourceOutsideObservedOwnerKit"]+=1;continue
            if not entity(f.get("Target")) or not all(k in f for k in ("TargetPosition","Duration")):
                omissions["missingTargetEndpointOrDuration"]+=1;continue
            if float(f["Duration"])<=0:omissions["noPositiveDuration"]+=1;continue
            accepted.append({**case,"ability":ability,"owner":owner,"rites":rites,"target":entity(f["Target"]),"samples":[{"fields":f}]})
    rows=motion_rows(header,path.name,accepted,registry,actor_reader)
    return {"recording":path.name,"gameplayVersion":header["version"],"map":header["map"],"snapshots":coverage.snapshots,
            "unparsedSnapshots":dict(coverage.failures),"totalStatusSpawns":len(cases),"omissions":dict(omissions),"tracks":rows}


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","index","inventory","registry","reader","actor_reader","output"):p.add_argument(key,type=Path)
    a=p.parse_args()
    kit={c["id"]:{ab["id"]:(c["name"],ab["name"]) for ab in [*c["abilities"],*c["additionalAbilityDefinitions"]]}
         for c in json.loads(a.inventory.read_bytes())["champions"]}
    names={k:v for definitions in kit.values() for k,v in definitions.items()}
    headers={Path(h["file"]).name:h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    records=[scan(headers[r["recording"]],kit,a.registry,a.reader,a.actor_reader) for r in json.loads(a.index.read_bytes())["recordings"]]
    counts=Counter(row["ability"] for r in records for row in r["tracks"])
    summary=[{"champion":names[k][0],"ability":names[k][1],"id":k,"statusSpawns":v} for k,v in counts.most_common()]
    report={"scope":"Observed spawns of Knockback (39) with an endpoint, positive duration, actor target and a source in the observed owner's kit. Track positions come from original snapshots. An empty trajectory records missing position evidence. Loadouts can be unknown. These are reference cases for future private comparisons.","byAbility":summary,"curveValidation":validate_curve(records),"recordings":records}
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(summary)
