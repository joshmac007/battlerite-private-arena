"""Live drill schedule: turns the offline drill plan (outputs/Data host - live drill plan.json) into a line-based
schedule that the scripted observer (-mixedDrillPlan) and the sim-mode host (DATAHOST_DRILLS) both read.

Drill k of the session starts at age  start_k = sum_{j<k}(observeTicks_j + GAP)  after the fight start + SETTLE.
Lines (space separated; names have no spaces):
  drill  <k> <id> <start> <window>
  seat   <k> <seat> <role> <x> <y> <faceX> <faceY> <champion-or-> <rites,comma,sep-or->
  pre    <k> <precondition>
  input  <k> <seat> <age> <hold> <flag> <ex 0|1> <aimX> <aimY> <aimLength>
Usage: drill_schedule.py <champion> <out.txt> [--plan <json>] [--ids a,b] [--limit N]
"""
import argparse
import json
from pathlib import Path

GAP = 25          # ticks between drills (reset + settle)
PLAN = Path(__file__).resolve().parents[3] / "outputs" / "Data host - live drill plan.json"


def loadout(d):
    return ",".join(next((s.get("battlerites") or [] for s in d["seats"] if s["role"].startswith("caster")), []))


def build(champion, out, plan=PLAN, ids=None, limit=None, rites=None):
    data = json.loads(Path(plan).read_text(encoding="utf-8"))
    drills = [d for d in data["drills"] if d["champion"] == champion and (not ids or d["id"] in ids)]
    if ids:                 # keep the caller's order
        order = {x: i for i, x in enumerate(ids)}
        drills.sort(key=lambda d: order[d["id"]])
    if rites is not None:   # one session per caster loadout ("" = no battlerites)
        drills = [d for d in drills if loadout(d) == rites]
    if limit:
        drills = drills[:limit]
    lines, start = [], 0
    for k, d in enumerate(drills):
        window = int(d["observeTicks"]) + GAP
        lines.append(f"drill {k} {d['id']} {start} {window}")
        for s in d["seats"]:
            role = s["role"].split(" ")[0]
            face = s.get("face", [1, 0])
            rites = ",".join(s.get("battlerites") or []) or "-"
            lines.append(f"seat {k} {s['seat']} {role} {s['goal'][0]} {s['goal'][1]} {face[0]} {face[1]} {s.get('championType','-')} {rites}")
        for p in d["preconditions"]:
            lines.append(f"pre {k} {p}")
        for i in d["inputs"]:
            a = i.get("aimDirection") or [1, 0]
            lines.append(f"input {k} {i['seat']} {i['ageTicks']} {max(1, int(i.get('holdTicks', 1)))} {i['inputFlag']} {1 if i.get('ex') else 0} {a[0]} {a[1]} {i.get('aimLength', 5)}")
        start += window
    Path(out).write_text("\n".join(lines) + "\n", encoding="ascii")
    return len(drills), start


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("champion")
    ap.add_argument("out", type=Path)
    ap.add_argument("--plan", type=Path, default=PLAN)
    ap.add_argument("--ids")
    ap.add_argument("--limit", type=int)
    ap.add_argument("--loadout", help="only drills whose caster battlerites equal this comma list ('none' = no battlerites)")
    a = ap.parse_args()
    n, ticks = build(a.champion, a.out, a.plan, a.ids.split(",") if a.ids else None, a.limit, None if a.loadout is None else ("" if a.loadout == "none" else a.loadout))
    print(f"{n} drills, {ticks} ticks ({ticks / 30:.0f} s)")
