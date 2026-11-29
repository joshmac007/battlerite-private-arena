"""Verify Ashka's alternate M1 casts through each independent native client's replay."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import re
import sys
import zipfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import profile
from cast_trace import trace
from fireball_cast_timing import measure
from owner_changes import changes
from projectile_encounters import encounters
from replay_world import stock_wire
from verify_mixed import verify

FIREBALL={2031258179:645237674,436368160:417957450}
MAP="37bc7bd5353c26b4e93cb844b3c67c12"


def owner_rotations(client,path,registry,reader,events):
    releases=[e["release"] for e in events]
    with (client/"mixed-children.csv").open() as f:
        children={(int(r["child"]),int(r["generation"])) for r in csv.DictReader(f)
                  if r["parent"]==r["owner"]=="212" and r["field"]=="AbilityStateSystem"}
    child,=children
    data=changes(path,registry,reader,child,releases[0]-9,releases[-1])
    assert not data["unparsedSnapshots"] and all("error" not in e for e in data["events"])
    rows=[]
    for event in data["events"]:
        for slot in event.get("slots",[]):
            if slot["index"]!=0:continue
            group,=[g for g in event["groups"] if g["index"]==0]
            rows.append({"tick":event["tick"],"slot":0,"abilityIndex":int(slot["fields"]["SlotId"]),
                         "groupCooldownEnd":float(group["fields"]["CooldownEndTime"])})
    assert [(r["tick"],r["abilityIndex"]) for r in rows]==list(zip(releases,(1,0))),rows
    return rows


def check(client,registry,reader,actor_reader,through,owner_reader=None):
    path,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
    h={"file":str(path),"version":410,"map":MAP,"matchType":"PRIVATE","championIds":[1,1422481252,1463164578,1937802518]}
    manifest=profile((h,registry,reader,{1:FIREBALL}))
    assert not manifest["unparsedObjectStates"] and not manifest["unparsedSnapshots"]
    manifest["releases"]=[e for e in manifest["releases"] if e["owner"]==(212,1) and e["tick"]<through]
    rows=encounters(h,manifest,FIREBALL,registry,reader,actor_reader)["casts"]
    assert [e["ability"] for e in rows]==list(FIREBALL),[(e["tick"],e["ability"]) for e in rows]
    samples=trace(path,registry,actor_reader,[e["tick"] for e in rows],h["championIds"],window_only=True)
    assert not samples["unparsedWorldSnapshots"] and not samples["unparsedActorEntries"]
    fields={(s["tick"],s["actor"]):s["fields"] for s in samples["samples"]}
    events=[]
    for e in rows:
        release,hit=e["tick"],e["end"]
        assert tuple(e["target"])==(210,1) and e["equippedBattlerites"]==[]
        assert e["launchState"]["Range"]=="7.3"
        skill=str(stock_wire(registry,e["ability"]))
        assert all(fields[t,212]["IsCasting"]=="True" and fields[t,212]["CastingAbilityType"]==skill for t in range(release-9,release))
        assert fields[release-10,212].get("CastingAbilityType")!=skill
        damage=float(fields[hit-1,210]["Health"])-float(fields[hit,210]["Health"])
        gain=float(fields[hit,212]["Energy"])-float(fields[hit-1,212]["Energy"])
        assert (damage,gain)==(15,6)
        events.append({"release":release,"impact":hit,"ability":e["ability"],"projectile":e["object"],
                       "target":e["target"],"windupTicksFromFirstFlag":9,"damage":damage,"energyGain":gain,
                       "launchState":e["launchState"]})
    with (client/"mixed-owner-slots.csv").open() as f:
        slots=[r for r in csv.DictReader(f) if r["viewer"]==r["hero"]=="212" and int(r["slot"])>=0]
    hotbar={int(r["slot"]):int(r["abilityType"]) for r in slots if int(r["tick"])<rows[0]["tick"]-9}
    owner_casts=[]
    model=None
    if slots:
        assert all((int(r["slots"]),int(r["abilities"]),int(r["groups"]))==(17,61,6) for r in slots)
        assert hotbar[0]==2031258179 and hotbar[15]==7984539 and hotbar[16]==1149962309
        recovered=[r for r in slots if r["slot"]=="0" and rows[-1]["end"]+5<=int(r["tick"])<through]
        assert recovered and all(int(r["abilityType"])==2031258179 for r in recovered)
        with (client/"mixed-owner-casts.csv").open() as f:
            owner_casts=[{"tick":int(r["tick"]),"ability":int(r["type"]),"index":int(r["index"])} for r in csv.DictReader(f)
                         if int(r["tick"])<through and int(r["type"]) in FIREBALL]
        assert [(e["ability"],e["index"]) for e in owner_casts]==list(zip(FIREBALL,(0,1))),owner_casts
        capture=client/"ashka-native-model.csv"
        if capture.exists():
            with capture.open() as f: samples=list(csv.DictReader(f))
            visible=[r for r in samples if int(r["renderers"])>0 and r["root"].startswith("Igniter_")]
            clips=sorted({clip for r in visible for clip in r["clips"].split("|") if "FireballsHeavy" in clip})
            assert all(any(clip.endswith(hand+"_Exec") for clip in clips) for hand in ("Right","Left")),clips
            model={"prefabs":sorted({r["root"] for r in visible}), "visibleSamples":len(visible),"fireballClips":clips}
    result={"client":client.name,"recording":path.name,"ownerSlots":hotbar,"observedOwnerCasts":owner_casts,
            "ownerModel":model,"casts":events}
    if owner_reader and slots:
        result["ownerSlotChanges"]=owner_rotations(client,path,registry,owner_reader,events)
        clocks=measure(h,{"casts":rows},registry,reader)["cases"]
        assert [c["release"] for c in clocks]==[e["release"] for e in events]
        for c in clocks:
            assert c["fromFirstFlagTicks"]==9 and c["firstObservedPostCast"]==c["release"] and c["postCastClearFromRelease"]==3
        result["ownerCastClocks"]=clocks
    return result


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("run","reader","actor_reader","zip","output"):p.add_argument(key,type=Path)
    p.add_argument("--complete-match",action="store_true")
    p.add_argument("--owner-reader",type=Path,help="Decode owner-only slot switches on both release ticks.")
    a=p.parse_args()
    root=Path((a.run/"guest-source.txt").read_text())
    host=(a.run/"host-sha256.txt").read_text().strip()
    assert hashlib.sha256((root.parent/"server/MixedArenaHost.exe").read_bytes()).hexdigest()==host
    with zipfile.ZipFile(a.zip) as z:assert z.testzip() is None and hashlib.sha256(z.read("kit/MixedArenaHost.exe")).hexdigest()==host
    fight=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",(a.run/"host.txt").read_text())[1])
    clients=[check(c,root/"Battlerite/NetworkStructure.bin",a.reader,a.actor_reader,fight+970,a.owner_reader) for c in sorted(a.run.glob("client-*"))]
    assert len(clients) in (4,6) and all(c["casts"]==clients[0]["casts"] for c in clients)
    assert len([c for c in clients if c["ownerSlots"]])==1
    report={"gameplayVersion":410,"match":a.run.name,"zipSha256":hashlib.sha256(a.zip.read_bytes()).hexdigest(),
            "hostSha256":host,"scope":"Native clients on one PC, no battlerites. Two primary Fireball hits against Bakko.","clients":clients}
    if a.complete_match:report["completeMatch"]=verify(a.run)
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print(a.run.name,len(clients),"native clients agreed on two Fireball releases and impacts")
