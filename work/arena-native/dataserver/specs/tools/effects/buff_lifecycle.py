"""Buff entity lifetimes vs the Duration state. Usage: python -I buff_lifecycle.py"""
import sys,collections,statistics,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
rows=collections.defaultdict(list)
for rep in REPLAYS:
    ents,ms=load(rep)
    for en in ents:
        if is_buff(en.ty):
            d=en.hist.get("Duration",[]);d0=d[0][1] if d else 0.0
            life=(en.end-en.spawn) if en.end else None
            rows[en.ty].append(dict(rep=rep,spawn=en.spawn,life=life,d0=d0,nd=len(d),ns=len(en.hist.get("Stacks",[])),stacks=[v for _,v in en.hist.get("Stacks",[])]))
print("type n ended  life/(Duration*30) median  | durchg stackchg")
for ty,rs in sorted(rows.items(),key=lambda kv:-len(kv[1]))[:80]:
    ended=[r for r in rs if r["life"] is not None and r["d0"]>0]
    ratios=[r["life"]/(r["d0"]*30) for r in ended]
    print("%-34s n=%4d ended=%4d ratio med=%s  durchg=%d stackchg=%d"%(ty,len(rs),len(ended),("%.2f"%statistics.median(ratios)) if ratios else "-",sum(1 for r in rs if r["nd"]>1),sum(1 for r in rs if r["ns"]>0)))
