"""Follow Searing Fire through landing, Pure Fire, knockback and modified Fireballs."""
import argparse
import json
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories
from replay_world import stock_types

EX,TRAVEL,PURE,PUSH,BOLT=7984539,1054338869,1468608445,39,1196096488
FIREBALLS={1927513947,1652116917}


def observe(header,record,registry,reader):
    releases=[r for r in record["releases"] if r["ability"]==EX]
    if not releases:return []
    types=stock_types(registry)
    events,coverage=object_histories(Path(header["file"]),registry,reader,{TRAVEL,PURE,PUSH,BOLT})
    parsed=[]
    for e in events:
        if not e["samples"]:continue
        first=e["samples"][0]["fields"]
        parsed.append({**e,"owner":entity(first.get("Owner")),"target":entity(first.get("Target")),
                       "ability":types[int(first.get("AbilityType",0))]})
    cases=[]
    for r in releases:
        owner=tuple(r["owner"])
        travel,=[e for e in parsed if e["type"]==TRAVEL and e["entity"]==r["entity"] and e["tick"]==r["tick"] and e["owner"]==owner]
        end=travel["end"]
        buffs=[e for e in parsed if end is not None and e["owner"]==owner and e["target"]==owner and e["ability"]==EX and e["type"]==PURE and e["tick"]==end]
        pushes=[e for e in parsed if e["owner"]==owner and e["type"]==PUSH and e["ability"]==EX and e["tick"]==end]
        shots=[e for e in parsed if e["owner"]==owner and e["type"]==BOLT and e["ability"] in FIREBALLS and
               any(b["end"] is not None and b["tick"]<=e["tick"]<=b["end"] for b in buffs)]
        cases.append({"recording":record["recording"],"gameplayVersion":record["gameplayVersion"],"map":record["map"],
                      "rites":r["equippedBattlerites"],"unparsedWorldSnapshots":dict(coverage.failures),
                      "travel":travel,"sameTickBuffs":buffs,"sameTickKnockbacks":pushes,"modifiedFireballs":shots})
    return cases


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("headers","index","registry","reader","output"):p.add_argument(name,type=Path)
    a=p.parse_args()
    headers={Path(h["file"]).name:h for h in map(json.loads,a.headers.read_text("utf-8-sig").splitlines())}
    cases=[c for r in json.loads(a.index.read_bytes())["recordings"] for c in observe(headers[r["recording"]],r,a.registry,a.reader)]
    a.output.write_text(json.dumps({"scope":"Original EX casts. Buffs and knockbacks must identify this owner, source ability and landing tick. Modified Fireballs must identify the same owner and a modified firing ability during the observed buff lifetime.","cases":cases},indent=2)+"\n",encoding="utf8")
    print([(c["recording"],len(c["sameTickBuffs"]),len(c["sameTickKnockbacks"]),len(c["modifiedFireballs"])) for c in cases])
