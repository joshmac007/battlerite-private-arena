"""Read Sirius's weapon charge transitions alongside charged hits and Sunrise counters."""
import argparse
import json
import re
from pathlib import Path

from attributed_casts import entity
from cast_trace import object_histories, trace
from raigon_sword_slash import SIRIUS, FLIGHT
from trick_shot_impacts import actor_states

CHARGED=818600880
SAROS_SLASH=398341013


def measure(header,registry,objects_reader,actors_reader):
    replay=Path(header["file"])
    objects,coverage=object_histories(replay,registry,objects_reader,{CHARGED,FLIGHT},all_fields=True)
    if coverage.failures:raise ValueError("Incomplete object history")
    heroes=header["championIds"]
    observed=trace(replay,registry,actors_reader,[],heroes,full_history_types=heroes)
    if observed["unparsedActorEntries"] or observed["unparsedWorldSnapshots"]:raise ValueError("Incomplete charge history")
    shots={(tuple(entity(o["samples"][0]["fields"]["Owner"])),o["tick"]):o for o in objects if o["type"]==CHARGED}
    counters={(tuple(entity(o["samples"][0]["fields"]["Target"])),o["tick"]) for o in objects if o["type"]==FLIGHT}
    vital=actor_states(observed,("Health","Shield","MaxRecoveryHealth"))
    opened={};state={};intervals=[]
    for s in observed["samples"]:
        actor=(s["actor"],s["generation"]);t=s["tick"];ms=s["worldMillis"]
        if (actor,t) in shots:
            if actor in opened:
                raise ValueError(f"Overlapping observed charge uses at {t}")
            targets=shots[actor,t]["samples"][0]["fields"]["TargetsHit"]
            contacts=[]
            for ref in re.findall(r"\{[^}]+\}",targets):
                target=entity(ref);before=vital(target,t-1);after=vital(target,t)
                if before and after and "Health" in before and "Health" in after:
                    contacts.append(dict(target=target,before=before,after=after,healthLoss=before["Health"]-after["Health"]))
            opened[actor]=dict(owner=actor,release=t,startMs=ms,equipped=s["equippedBattlerites"],targets=targets,contacts=contacts)
        if "Rage" not in s["fields"]:continue
        old=state.get(actor);value=int(s["fields"]["Rage"]);state[actor]=value
        if old==0 and value==1 and actor in opened:
            c=opened.pop(actor)
            c.update(restored=t,elapsedMs=ms-c["startMs"],sunrise=(actor,t) in counters)
            intervals.append(c)
    if len(intervals)+len(opened)!=len(shots):raise ValueError("Missing charged use in actor snapshots")
    return dict(recording=replay.name,version=header["version"],map=header["map"],chargedReleases=len(shots),
                intervals=intervals,outstanding=list(opened.values()))


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("headers","game","object_reader","actor_reader","output"):p.add_argument(key,type=Path)
    args=p.parse_args()
    headers=[h for h in map(json.loads,args.headers.read_text("utf-8-sig").splitlines()) if h.get("version")==410 and SIRIUS in h.get("championIds",[]) or Path(h.get("file","")).name=="240402-050538.clientreplay"]
    records=[measure(h,args.game/("Old/409" if h["version"]==409 else "Battlerite")/"NetworkStructure.bin",args.object_reader,args.actor_reader) for h in headers]
    args.output.write_text(json.dumps(dict(recordings=records,scope="Observed zero-to-one Rage transitions following charged swings. A matching Sunrise travel spawn identifies a triggered counter. Other sources that accelerate charge may also be active."),indent=2)+"\n")
    for r in records:print(r["version"],r["recording"],len(r["intervals"]),r["chargedReleases"])
