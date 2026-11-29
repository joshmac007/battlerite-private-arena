"""Measure health changes near each expected Barbs pulse in an original Arena match."""
import argparse
from collections import defaultdict
import json
from pathlib import Path

from cast_trace import trace
from compare_dire_thorns import profile


def measure(header, game, reader):
    recording = Path(header["file"])
    registry = game / "Battlerite/NetworkStructure.bin"
    if header["version"] != 410:
        raise ValueError("Expected a current-build recording")
    channels = profile(recording, registry)
    statuses = [(cast, effect) for cast in channels["casts"] for effect in cast["barbs"]]
    # Examine every complete status near its authored four-second duration.
    full = [(c, e) for c, e in statuses if e["removedTick"] is not None
            and abs(e["removedWorldMillis"] - e["worldMillis"] - 4000) <= 80]
    centers = {center for _, e in full for center in range(e["tick"]-20, e["removedTick"]+20, 40)}
    actors = trace(recording, registry, reader, sorted(centers), header["championIds"])
    if actors["unparsedWorldSnapshots"] or actors["unparsedActorEntries"]:
        raise ValueError("Incomplete native actor decode")
    values = defaultdict(list)
    for row in actors["samples"]:
        if "Health" in row["fields"]:
            values[row["actor"],row["generation"]].append((row["tick"],row["worldMillis"],float(row["fields"]["Health"])))
    cases = []
    for cast, e in full:
        target = tuple(e["target"])
        samples = [s for s in values[target] if e["tick"]-20 <= s[0] <= e["removedTick"]+3]
        deltas = [(t, ms, round(hp-old[2], 1)) for old, (t, ms, hp) in zip(samples,samples[1:]) if old[2] != hp]
        pulses = []
        for n in range(1,5):
            changes = [{"tick":t,"fromApplicationMillis":ms-e["worldMillis"],"healthChange":delta}
                       for t, ms, delta in deltas if abs(ms-e["worldMillis"]-n*1000) <= 45]
            pulses.append(changes)
        cases.append({"cast":cast["tick"],"owner":cast["owner"],"equippedBattlerites":cast["equippedBattlerites"],
                      "status":e["entity"],"applied":e["tick"],"ended":e["removedTick"],"target":target,
                      "durationMillis":e["removedWorldMillis"]-e["worldMillis"],"observedHealthChangesByPulse":pulses})
    return {"recording":recording.name,"gameplayVersion":header["version"],"assetRevision":header["assetRevision"],
            "map":header["map"],"ability":503632860,"status":322727625,
            "casts":len(channels["casts"]),"statusApplications":len(statuses),"analyzedFullDurations":len(cases),
            "casesWithFourIsolatedOnePointFiveHealthChanges":sum(
                all(len(group)==1 and group[0]["healthChange"]==-1.5 for group in case["observedHealthChangesByPulse"])
                for case in cases),
            "unparsedWorldSnapshots":actors["unparsedWorldSnapshots"],"unparsedActorEntries":actors["unparsedActorEntries"],
            "scope":"Each group lists all observed target health changes within 45 ms of one authored pulse in the original base ability. Other damage or healing may overlap. Empty groups have no measured health change in that window.",
            "cases":cases}


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ("headers","recording","game","reader","output"):
        cli.add_argument(name,type=Path)
    args = cli.parse_args()
    headers = [json.loads(s) for s in args.headers.read_text("utf-8-sig").splitlines() if s]
    header, = [h for h in headers if Path(h["file"]).name == args.recording.name]
    report = measure(header,args.game,args.reader)
    args.output.write_text(json.dumps(report,indent=2)+"\n","utf-8")
    print(report["statusApplications"],"Barbs applications;",report["analyzedFullDurations"],"complete four-second windows.")
