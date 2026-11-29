"""Run the private channel scheduler at all observed Fire Storm removal ages."""
import argparse
from collections import Counter
import json
from pathlib import Path
import subprocess
import tempfile


def compare(source,room,game):
    cases=[(r,c) for r in source["recordings"] for c in r["cases"] if c["end"] is not None]
    scenarios=[]
    for _,case in cases:
        full=case["removal"]=={"-1711836732":[1,1]}  # Retail LastTick.
        for after in (False,True):
            scenarios.append({"ability":case["ability"],"cutoff":-1 if full else case["end"]-case["release"],
                              "interruptAfterAdvance":after})
    with tempfile.TemporaryDirectory() as tmp:
        fixture=Path(tmp)/"channels.json"
        fixture.write_text(json.dumps(scenarios),encoding="utf8")
        lines=subprocess.check_output([str(room),str(game),"--original-channel-clocks",str(fixture)]).splitlines()
    results=[json.loads(line) for line in lines]
    summary=Counter()
    rows=[]
    for (record,case),before,after in zip(cases,results[::2],results[1::2],strict=True):
        duration=case["end"]-case["release"]
        expected=case["projectileOffsets"]
        trials=(("before bolt processing",before),("after bolt processing",after))
        aligned=[label for label,trial in trials if trial["duration"]==duration and trial["shots"]==expected]
        ordering=[label for label,trial in trials if label in aligned and trial["windup"]==case["windupTicks"]]
        natural=case["removal"]=={"-1711836732":[1,1]}
        status="natural end" if natural else "supplied cutoff"
        summary[status+" observed casts"]+=1
        if aligned:summary[status+" release-aligned schedules"]+=1
        if ordering:summary[status+" exact schedules"]+=1
        rows.append({"recording":record["recording"],"version":record["version"],"map":record["map"],"ability":case["ability"],
                     "rites":case["rites"],"owner":case["owner"],"release":case["release"],"duration":duration,
                     "removal":case["removal"],"originalChangesAtEnd":case["actorChangesAtRemoval"],
                     "nextObservedCast":case["nextObservedCastWithin30Ticks"],"originalBolts":expected,
                     "originalWindupTicks":case["windupTicks"],"privateBefore":before,"privateAfter":after,
                     "matchedFromRelease":aligned,"matchedOrderings":ordering})
    return {"scope":"Both runs press M2 at the original first casting flag. Native LastTick removals run to completion. Other removals supply the observed cutoff tick and test interruption before and after scheduled launches on that tick. Agreement at a supplied cutoff verifies which projectiles survive that ordering. It does not establish the cause of cancellation or whether all launches were visible to the recorder.",
            "summary":dict(summary),"cases":rows}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for key in ("source","room","game","output"):cli.add_argument(key,type=Path)
    a=cli.parse_args()
    report=compare(json.loads(a.source.read_bytes()),a.room,a.game)
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(report["summary"])
