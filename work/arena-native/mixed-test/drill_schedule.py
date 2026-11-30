"""Live drill schedule: turns the offline drill plan (outputs/Data host - live drill plan.json) into a line-based
schedule that the scripted observer (-mixedDrillPlan) and the sim-mode host (DATAHOST_DRILLS) both read.

Drill k of the session starts at age  start_k = sum_{j<k}(observeTicks_j + GAP)  after the fight start + SETTLE.
Lines (space separated; names have no spaces):
  drill  <k> <id> <start> <window>
  seat   <k> <seat> <role> <x> <y> <faceX> <faceY> <champion-or-> <rites,comma,sep-or->
  pre    <k> <precondition>
  input  <k> <seat> <age> <hold> <flag> <ex 0|1> <aimX> <aimY> <aimLength>
Usage: drill_schedule.py <champion> <out.txt> [--plan <json>] [--ids a,b] [--limit N] [--loadout a,b|none] [--no-warmup] [--sic]
Warm-up drills ("Warmup.<champion>.<n>", not scored) precede drill 0 and press every binding of the session once.
"""
import argparse
import json
from pathlib import Path

GAP = 25          # ticks between drills (reset + settle)
PLAN = Path(__file__).resolve().parents[3] / "outputs" / "Data host - live drill plan.json"


def loadout(d):
    return ",".join(next((s.get("battlerites") or [] for s in d["seats"] if s["role"].startswith("caster")), []))


WARM_STEP = 45   # ticks between warm-up presses
CHAIN_HOLD = 10  # ticks a repeated (chain-link) press is held


def warmup_lines(drills):
    """Warm-up drills before drill 0: press every binding the session uses once (ultimate first, then the plain bindings,
    then the EX bindings with refilled energy). The native client loads an ability's effect assets on its first cast and
    stalls ~3 s doing so (no commands sent), which lost the session's first live cast. Ids start with "Warmup." and are not
    in the plan, so the scorer skips them; seats (and the caster's battlerites) are copied from the first drill so the host's
    session loadout is unchanged."""
    first = drills[0]
    plain, ex, ult = [], [], []
    for d in drills:
        for i in d["inputs"]:
            if i["seat"] != 0:
                continue
            key = (i["inputFlag"], bool(i.get("ex")))
            bucket = ult if ".ultimate." in d["id"] else ex if key[1] else plain
            if key not in plain + ex + ult:
                bucket.append(key)
    groups = [g for g in ([*ult, *plain], ex) if g]
    lines, start = [], 0
    for k, keys in enumerate(groups):
        window = WARM_STEP * len(keys) + 60
        lines.append(f"drill {k} Warmup.{first['champion'].replace(' ', '_')}.{k} {start} {window}")
        for st in first["seats"]:
            role = st["role"].split(" ")[0]
            face = st.get("face", [1, 0])
            rites = ",".join(st.get("battlerites") or []) or "-"
            lines.append(f"seat {k} {st['seat']} {role} {st['goal'][0]} {st['goal'][1]} {face[0]} {face[1]} {st.get('championType','-')} {rites}")
        lines.append(f"pre {k} energy:caster=100")
        for n, (flag, isex) in enumerate(keys):
            lines.append(f"input {k} 0 {5 + WARM_STEP * n} 2 {flag} {1 if isex else 0} 1 0 4")
        start += window
    return lines, start


def build(champion, out, plan=PLAN, ids=None, limit=None, rites=None, warmup=True, sic=False):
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
    if warmup and drills:
        lines, start = warmup_lines(drills)
        if sic:   # seat 1 (Ashka) loads Fire Storm's assets once before the SIC drills
            at = next(i for i, l in enumerate(lines) if l.startswith("input 0 "))
            lines.insert(at + 1, "input 0 1 60 2 Ability2 0 -1 0 5")
    k0 = len([l for l in lines if l.startswith("drill ")])
    for k, d in enumerate(drills, start=k0):
        window = int(d["observeTicks"]) + GAP
        lines.append(f"drill {k} {d['id'].replace(' ', '_')} {start} {window}")   # space-separated format ("Shen Rao", "Ruh Kaan")
        for s in d["seats"]:
            role = s["role"].split(" ")[0]
            face = s.get("face", [1, 0])
            rites = ",".join(s.get("battlerites") or []) or "-"
            lines.append(f"seat {k} {s['seat']} {role} {s['goal'][0]} {s['goal'][1]} {face[0]} {face[1]} {s.get('championType','-')} {rites}")
        for p in d["preconditions"]:
            lines.append(f"pre {k} {p}")
        seen = set()
        for i in d["inputs"]:
            a = i.get("aimDirection") or [1, 0]
            hold = max(1, int(i.get("holdTicks", 1)))
            key = (i["seat"], i["inputFlag"], bool(i.get("ex")))
            # A chain link pressed again while the previous link still casts: the retail client does not queue a press of the
            # same ability group under 3 s (oracle-findings §2), it casts on a held key once the slot is castable. The offline
            # sim buffers the tap, so hold repeated presses long enough for the live client to cast them.
            if key in seen:
                hold = max(hold, CHAIN_HOLD)
            seen.add(key)
            lines.append(f"input {k} {i['seat']} {i['ageTicks']} {hold} {i['inputFlag']} {1 if i.get('ex') else 0} {a[0]} {a[1]} {i.get('aimLength', 5)}")
        start += window
    if sic:
        k = len([l for l in lines if l.startswith("drill ")])
        lines += sic_lines(k, start, champion)
        start += 2 * (110 + GAP)
    Path(out).write_text("\n".join(lines) + "\n", encoding="ascii")
    return len(drills), start


def sic_lines(k, start, champion):
    """ServerInterruptCounter drills (scored by score_sic_drills.py; the roster's seat 1 must be Ashka, a real client):
    SIC.Interrupt: seat 1 (Ashka) starts Fire Storm (1 s windup) and the host stuns it 11 ticks into the windup (at:16 timed
    precondition, WallHitStun 1 s); the server interrupts the cast and sets ServerInterruptCounter to that cast's client counter, and
    the client must cancel its own prediction (ClientInterruptCastCounter, local cast cleared). Seat 1 then casts Fireball.
    SIC.Refuse: the caster presses M1 and the host stuns it at age 7, after the client predicted the cast but before the press reaches
    the server (2-tick send delay): the server refuses the cast (stunned) and the client must cancel its prediction. M1 again at 60.
    Warm-up: seat 1 presses Fire Storm once in warm-up drill 0 (first-cast asset load)."""
    caster = {"Croak": "Ranid"}.get(champion, "-")
    out = [f"drill {k} SIC.Interrupt.Ashka.FireStorm {start} 110",
           f"seat {k} 0 caster -8 0 1 0 {caster} -",
           f"seat {k} 1 enemy -2 0 -1 0 Igniter -",
           f"pre {k} at:16:buff:enemy:WallHitStun=1",
           f"input {k} 1 5 2 Ability2 0 -1 0 5",
           f"input {k} 1 75 2 Ability1 0 -1 0 5"]
    start += 110 + GAP
    k += 1
    out += [f"drill {k} SIC.Refuse.{champion}.M1 {start} 110",
            f"seat {k} 0 caster -8 0 1 0 {caster} -",
            f"seat {k} 1 enemy -6 0 -1 0 Igniter -",
            f"pre {k} charged:caster",
            f"pre {k} at:7:buff:caster:WallHitStun=0.6",
            f"input {k} 0 5 2 Ability1 0 1 0 2",
            f"input {k} 0 60 2 Ability1 0 1 0 2"]
    return out


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("champion")
    ap.add_argument("out", type=Path)
    ap.add_argument("--plan", type=Path, default=PLAN)
    ap.add_argument("--ids")
    ap.add_argument("--limit", type=int)
    ap.add_argument("--no-warmup", action="store_true", help="no warm-up drills before drill 0")
    ap.add_argument("--sic", action="store_true", help="append the two ServerInterruptCounter drills (roster seat 1 = Ashka); score with score_sic_drills.py")
    ap.add_argument("--loadout", help="only drills whose caster battlerites equal this comma list ('none' = no battlerites)")
    a = ap.parse_args()
    n, ticks = build(a.champion, a.out, a.plan, a.ids.split(",") if a.ids else None, a.limit, None if a.loadout is None else ("" if a.loadout == "none" else a.loadout), warmup=not a.no_warmup, sic=a.sic)
    print(f"{n} drills, {ticks} ticks ({ticks / 30:.0f} s)")
