"""Score the live ServerInterruptCounter drills (drill_schedule.py --sic) from the host log and the clients' cast-queue logs.

Usage: score_sic_drills.py <run dir> [--out <json>]

Retail semantics (v410 Thorn owner recordings 261124-055058 / 060238): when the server interrupts a cast (stun, knockback) or refuses
a cast the client predicted, it sets the hero's ServerInterruptCounter (LocalUser) to that cast's client counter; the client then
cancels its own prediction of that cast (ClientInterruptCastCounter follows ServerInterruptCounter, the local cast is cleared) and
keeps casting with the next counter. Checks per drill:
  server.event      the sim logged Interrupted (SIC.Interrupt) / Rejected (SIC.Refuse) for the drill's seat inside the window
  sic.value         the client received ServerInterruptCounter == the counter of the cast it predicted (WantsToCastCounter at the press)
  client.cancelled  ClientInterruptCastCounter == that counter and the client's CastingAbilityType is 0 within 3 ticks of receipt
  next.cast         the follow-up press is predicted with counter + 1 and the server starts a cast for it
Cast-queue rows (client-N/mixed-castqueue.csv, written by the scripted observer while the seat has drill inputs) are the client's own
state: client-1 is seat 0, client-2 seat 1 (run_mixed.py --ordered-seats).
"""
import argparse
import csv
import json
import re
from pathlib import Path


def kv(detail):
    return dict(m.groups() for m in re.finditer(r"(\w+)=(\S+)", detail))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("run", type=Path)
    ap.add_argument("--out", type=Path)
    a = ap.parse_args()
    log = []
    for l in (a.run / "shadow.ndjson").read_text(encoding="utf-8").splitlines():
        if l.startswith("{") and ('"drill-start"' in l or '"event":"sim"' in l):
            try:
                log.append(json.loads(l))
            except ValueError:
                pass
    starts = {e["drill"]: e for e in log if e.get("event") == "drill-start" and e["drill"].startswith("SIC.")}
    results = []
    for name, st in starts.items():
        seat = 1 if name.startswith("SIC.Interrupt") else 0
        kind = "Interrupted" if seat == 1 else "Rejected"
        t0, t1 = st["tick"], st["tick"] + st["window"]
        sim = [e for e in log if e.get("event") == "sim" and t0 <= e["tick"] < t1]
        ev = next((e for e in sim if f" {kind} " in e["e"] and f" s{seat} " in e["e"] + " "), None)
        rows = []
        with open(a.run / f"client-{seat + 1}" / "mixed-castqueue.csv", encoding="utf-8") as f:
            for r in csv.DictReader(f):
                if r["kind"] == "jy" and r["drill"] == str(st["k"]):
                    rows.append((int(r["tick"]), kv(r["detail"])))
        checks = {"server.event": ev is not None}
        predicted = None
        for t, d in rows:
            if d.get("CastingAbilityType", "0") != "0":
                predicted = int(d["WantsToCastCounter"])
                break
        got = next(((t, d) for t, d in rows if predicted is not None and int(d.get("ServerInterruptCounter", -1)) == predicted), None)
        checks["sic.value"] = got is not None
        cancelled = False
        if got:
            for t, d in rows:
                if got[0] <= t <= got[0] + 3 and int(d.get("ClientInterruptCastCounter", -1)) == predicted and d.get("CastingAbilityType") == "0":
                    cancelled = True
        checks["client.cancelled"] = cancelled
        nxt = next(((t, d) for t, d in rows if got and t > got[0] + 3 and int(d.get("WantsToCastCounter", -1)) == predicted + 1), None)
        started = nxt is not None and any(" CastStarted " in e["e"] and f" s{seat}" in e["e"] and e["tick"] >= nxt[0] - 3 for e in sim)
        checks["next.cast"] = started
        results.append({"drill": name, "seat": seat, "serverEvent": ev["e"] if ev else None, "predictedCounter": predicted,
                        "sicTick": got[0] if got else None, "checks": checks, "pass": all(checks.values())})
    out = {"run": a.run.name, "drills": len(results), "pass": sum(r["pass"] for r in results), "results": results}
    text = json.dumps(out, indent=1)
    print(text)
    if a.out:
        a.out.write_text(text, encoding="utf-8")


if __name__ == "__main__":
    main()
