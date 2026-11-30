"""Checks a sim-host match run (run_mixed.py output) for friend play.

verify_friend_match.py <run dir> [--json out.json]

* the host reached a match result (phase=Finished, first to 3) and its round scores;
* every client agrees on each champion's health and death flag at every tick both recorded (mixed-state.csv);
* the deaths each client saw (round, champion) are the same, and match the sim's Death events (shadow.ndjson);
* client.log errors: counts per message, split into known benign lines (also present in earlier 4-seat runs) and others;
* the host mirror did not fail; snapshot delivery stats (acks, unreliable sends) from shadow.ndjson.
Exit code 1 when a check fails.
"""
from pathlib import Path
import argparse
import csv
import json
import re
import sys

# Known cosmetic issue (open): a sprite the client never preloaded (first seen with Jumong battlerites equipped:
# Oldur_TimeBender_64). Reported separately, does not fail the check.
KNOWN_COSMETIC = ("without calling AddAssetRef first",)
KNOWN_BENIGN = (
    "Had to resize '_Commands' data buffer",       # also in every 4-seat drill run
    "Exception when Updating MatchLoadingGlue",     # loading screen, every run
    "Collection was modified; enumeration operation may not execute",  # same MatchLoadingGlue exception
    "Duplicate type name detected for: SanctuaryAbility",
    "IsOfType failed for GameObject { Id: 0 Gen: 0}",
    "is not an active StateTable",
    "Tried to get Local User GameData but it didn't exist on the client",
    "Had to resize 'StringListSystem.Nodes' data buffer",   # every 4-seat drill run
    "Trying to get state 'Position' on a game object that does not exist '{ Id: 0 Gen: 0}'",  # Taya seat; also the Taya drill run 4-mixed-78434838
)


def client_states(path):
    rows = {}
    with path.open() as f:
        for r in csv.DictReader(f):
            rows[(int(r["tick"]), int(r["actor"]))] = (int(float(r["hp"])), r["dead"] == "1", int(r["round"]))
    return rows


def deaths(rows):
    seen, out = {}, set()
    for (tick, actor), (hp, dead, rnd) in sorted(rows.items()):
        if dead and not seen.get(actor):
            out.add((rnd, actor))
        seen[actor] = dead
    return out


def log_errors(path):
    text = path.read_text(errors="replace").splitlines()
    msgs = {}
    for i, line in enumerate(text):
        if "StunShared.Log.Error" in line or "Exception" in line:
            # the message is the nearest preceding non-stack line
            j = i
            while j > 0 and (text[j].startswith("   at ") or "StunShared.Log.Error" in text[j]):
                j -= 1
            m = text[j].strip("ŧ ").strip()
            msgs[m] = msgs.get(m, 0) + 1
    benign = {m: n for m, n in msgs.items() if any(k in m for k in KNOWN_BENIGN)}
    cosmetic = {m: n for m, n in msgs.items() if m not in benign and any(k in m for k in KNOWN_COSMETIC)}
    other = {m: n for m, n in msgs.items() if m not in benign and m not in cosmetic}
    return benign, other, cosmetic


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("run", type=Path)
    ap.add_argument("--json", type=Path)
    a = ap.parse_args()
    run = a.run
    host = (run / "host.txt").read_text(errors="replace")
    finished = re.findall(r"phase=Finished round=(\d+) score=(\d+)-(\d+)", host)
    rounds = re.findall(r"phase=RoundEnding round=(\d+) score=(\d+)-(\d+)", host)
    clients = sorted(p for p in run.glob("client-*") if (p / "mixed-state.csv").is_file())
    states = {c.name: client_states(c / "mixed-state.csv") for c in clients}
    report = {"run": str(run), "finished": bool(finished), "final": finished[-1] if finished else None,
              "rounds": rounds, "clients": [c.name for c in clients], "checks": {}}
    ok = bool(finished) and len(clients) >= 2
    # health / death agreement
    names = list(states)
    base = states[names[0]]
    agree = {}
    for other in names[1:]:
        common = set(base) & set(states[other])
        diff = [k for k in common if base[k][:2] != states[other][k][:2]]
        # Observers sample every 3rd tick from their own first tick, so the sample ticks of two clients can interleave:
        # each sample of the other client must match a sample of the first client for that champion within 3 ticks.
        # A value that lasted under 3 ticks (e.g. hit then a damage-over-time tick) can be sampled by one client only; it counts
        # as matched (transient) when it lies between the first client's samples just before and just after it.
        near_bad, transient = [], 0
        for (t, actor), v in states[other].items():
            if any(base.get((t + dt, actor), (None, None))[:2] == v[:2] for dt in range(-3, 4)):
                continue
            before = [base[(t - dt, actor)] for dt in range(0, 4) if (t - dt, actor) in base]
            after = [base[(t + dt, actor)] for dt in range(0, 4) if (t + dt, actor) in base]
            if not before and not after:
                continue
            if before and after and before[0][1] == after[0][1] == v[1] and min(before[0][0], after[0][0]) <= v[0] <= max(before[0][0], after[0][0]):
                transient += 1
                continue
            near_bad.append((t, actor, v[:2]))
        agree[other] = {"commonSamples": len(common), "mismatches": len(diff), "firstMismatches": [[k[0], k[1], base[k][:2], states[other][k][:2]] for k in sorted(diff)[:5]],
                        "samples": len(states[other]), "unmatchedWithin3Ticks": len(near_bad), "transientBetweenSamples": transient, "firstUnmatched": sorted(near_bad)[:5]}
        ok &= not diff and not near_bad and len(states[other]) > 0
    report["checks"]["healthAgreement"] = agree
    d = {n: sorted(deaths(s)) for n, s in states.items()}
    report["checks"]["deaths"] = d
    ok &= all(v == d[names[0]] for v in d.values())
    # shadow summary
    summary, sim_deaths, snaps = None, 0, None
    shadow = run / "shadow.ndjson"
    if shadow.is_file():
        for line in shadow.read_text(errors="replace").splitlines():
            if '"event":"summary"' in line:
                summary = line
            elif '"event":"sim"' in line and "Death" in line:
                sim_deaths += 1
            elif '"event":"snapshots"' in line:
                snaps = json.loads(line)
    report["checks"]["simDeathEvents"] = sim_deaths
    report["checks"]["clientDeaths"] = len(d[names[0]])
    ok &= sim_deaths == len(d[names[0]])
    if summary:
        s = json.loads(summary)
        report["checks"]["mirrorFailed"] = s.get("failed")
        ok &= not s.get("failed")
        sim = s.get("sim", {})
        allw = s.get("all", {})
        report["checks"]["snapshots"] = {"ackedClients": sim.get("ackedClients"), "simAcks": [sim.get("acksApplied"), sim.get("acksUnmatched")],
                                         "hostAcks": [allw.get("acksApplied"), allw.get("acksUnmatched")], "resentEntries": allw.get("resentEntries"),
                                         "pending": sim.get("pending"), "lastDeliveryLine": snaps}
        report["checks"]["simEvents"] = {k: v for k, v in sim.get("events", {}).items() if k in ("Hit", "Death", "CastStarted", "Released", "Heal")}
    errs = {}
    for c in clients:
        benign, other, cosmetic = log_errors(c / "client.log")
        errs[c.name] = {"benign": sum(benign.values()), "cosmetic": cosmetic, "other": other}
        ok &= not other
    report["checks"]["clientLogs"] = errs
    report["pass"] = bool(ok)
    text = json.dumps(report, indent=1, default=str)
    print(text)
    if a.json:
        a.json.write_text(text)
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
