"""Compare original missile removal times to the elapsed world clock since launch or reflection."""
import argparse
import json
from pathlib import Path
from statistics import median


def measure(path):
    rows=[]
    for rec in json.loads(path.read_bytes())["recordings"]:
        for cast in rec["casts"]:
            for shot in cast.get("bolts",[cast]):
                encoded=(shot.get("removal") or {}).get("-845891075")
                if not encoded:continue
                if encoded[0]!=4:raise ValueError("Expected a floating-point terminal flight time")
                redirects=[s for s in shot.get("stateChanges",[]) if "Owner" in s["fields"] and "ReflectTime" in s["fields"]]
                launch=shot.get("worldMillis",shot.get("millis"))
                start=redirects[-1]["millis"] if redirects else launch
                elapsed=(shot["endMillis"]-start)/1000
                rows.append({"recording":rec["recording"],"entity":shot["entity"],"ability":shot["ability"],
                             "launchTick":shot["tick"],"terminalTick":shot["end"],
                             "redirectTicks":[s["tick"] for s in redirects],"encodedSeconds":encoded[1],
                             "secondsFromLaunch":(shot["endMillis"]-launch)/1000,
                             "secondsFromLastLaunchOrRedirect":elapsed,"errorMillis":1000*(encoded[1]-elapsed)})
    groups={}
    for reflected in (False,True):
        group=[r for r in rows if bool(r["redirectTicks"])==reflected]
        if group:
            errors=[abs(r["errorMillis"]) for r in group]
            groups["redirected" if reflected else "direct"]={"removals":len(group),"maxAbsoluteErrorMillis":max(errors),
                                                            "medianAbsoluteErrorMillis":median(errors)}
    return {"source":path.name,"summaries":groups,"observations":rows}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("directory",type=Path)
    a=cli.parse_args()
    sources=["Ashka Fireball - original v410 projectile encounters.json","Ashka Fire Storm - original v410 channel encounters.json",
             "Poloma Soul Bolt - original v410 target encounters.json","Ashka Fireball - v409 encounters with Bulwark.json"]
    data=[measure(a.directory/name) for name in sources]
    report={"scope":"Only original removals carrying the typed flight-time field are comparable. Reflections use the most recent observed change of owner with a ReflectTime field. Recorder clock values are quantized to milliseconds.","sources":data}
    (a.directory/"Battlerite - original projectile flight clocks.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    for source in data:print(source["source"],source["summaries"])
