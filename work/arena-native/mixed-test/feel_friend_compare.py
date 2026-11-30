"""Side-by-side FeelProbe numbers for friend-play runs (snapshot delivery, network impairment).

feel_friend_compare.py label=feel.json [label=feel.json ...]
Prints p50/p95 (and max where useful) of the cadence, clock and correction metrics of each report's "private sim" set.
"""
import json
import sys

METRICS = [
    ("cadence", "arrivalSpacingMs"),
    ("cadence", "arrivalSpacingMs(client frames <12 ms around both)"),
    ("cadence", "arrivalJitterMs(oneWay, vs best)"),
    ("clock", "ackAgeMs(frameStart - stamp of acked tick)"),
    ("clock", "loopLagMs(receiveStamp - LastCommandTime)"),
    ("clock", "dLastCommandTimePerTickMs"),
    ("movement", "clientRepredictionError_m(all non-cast walking ticks)"),
    ("movement", "clientRepredictionError_m(steady moving)"),
    ("movement", "clientRepredictionError_m(start ticks)"),
    ("movement", "clientRepredictionError_m(stop ticks)"),
    ("casts", "pressToServerStartVisibleMs(all)"),
    ("casts", "serverEchoOfClientCounterMs(LastClientCastCounter)"),
]


def main():
    reports = []
    for arg in sys.argv[1:]:
        label, path = arg.split("=", 1)
        sets = json.load(open(path))["sets"]
        reports.append((label, sets.get("private sim") or next(iter(sets.values()))))
    print("metric".ljust(62) + "".join(l.rjust(26) for l, _ in reports))
    for group, name in METRICS:
        row = (group + "." + name)[:61].ljust(62)
        for _, s in reports:
            d = s.get(group, {}).get(name)
            row += ("-" if not d else f"{d['p50']:.4g} / {d['p95']:.4g} / {d['max']:.4g}").rjust(26)
        print(row)
    row = "cadence.envelopeDeltaTick (1 / >1)".ljust(62)
    for _, s in reports:
        h = s.get("cadence", {}).get("envelopeDeltaTick", {})
        one = h.get("1", 0)
        more = sum(v for k, v in h.items() if k != "1")
        row += f"{one} / {more}".rjust(26)
    print(row)
    print("(cells: p50 / p95 / max)")


if __name__ == "__main__":
    main()
