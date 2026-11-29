"""Check Thorn's EX volley in every native guest's copy of a private match."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import re
import sys
import zipfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"combat"))
from cast_trace import trace
from compare_dire_thorns import BARRAGE, DIRE, profile
from replay_world import stock_wire
from verify_mixed import verify as verify_complete_match


def check(client,registry,reader,begin,stems,barrage=True):
    rec,=(client/"Battlerite/ClientReplays").glob("*.clientreplay")
    marker=client/"charge-window-end.txt"
    until=int(marker.read_text())-5 if marker.exists() else begin+1020
    data=profile(rec,registry,until,barrage=barrage)
    c,=[c for c in data["casts"] if c["owner"]==(212,1)]
    release=c["tick"]
    assert c["equippedBattlerites"]==([2096305174] if stems else [])
    shots=[1,9,19,29] if barrage else [1,20]
    lifetime=shots[-1]
    assert [b["fromChannel"] for b in c["bolts"]]==shots and c["removedTick"]==release+lifetime
    assert all(b["range"]==(9 if barrage else 8.5) and b["removalFields"][-2094430326][1]==(210,1) for b in c["bolts"])
    hits=[e["tick"] for e in c["barbs"]]
    removal_ticks=[b["removedTick"] for b in c["bolts"]]
    # A projectile created already touching the victim is retired in the next
    # snapshot. Use damage and the Barbs application to identify its impact.
    for bolt,hit in zip(c["bolts"],hits,strict=True):
        assert bolt["removedTick"]==hit or (hit==bolt["tick"] and bolt["removedTick"]==hit+1)
    assert all(e["target"]==(210,1) for e in c["barbs"])
    assert [e["removedTick"] for e in c["barbs"]]==[*hits[1:],hits[-1]+120]
    actors=trace(rec,registry,reader,[release-8,*range(release+24,hits[-1]+125,40),hits[-1]+105],
                 [1463164578,1422481252,1937802518],window_only=True)
    assert not actors["unparsedWorldSnapshots"] and not actors["unparsedActorEntries"]
    frames={(s["tick"],s["actor"]):s["fields"] for s in actors["samples"]}
    wire=str(stock_wire(registry,BARRAGE if barrage else DIRE))
    before=float(frames[release-1,212]["Energy"])
    after=before-(25 if barrage else 0)
    assert after>=0 and float(frames[release,212]["Energy"])==after
    assert all(frames[t,212]["CastingAbilityType"]==wire and frames[t,212]["IsCasting"]=="True"
               for t in range(release-18,release))
    assert frames[release-19,212].get("CastingAbilityType")!=wire
    def hp(t):return float(frames[t,210]["Health"])
    for i,t in enumerate(hits,1):
        assert hp(t-1)-hp(t)==12 and float(frames[t,212]["Energy"])==after+(0 if barrage else 5*i)
    pulses=range(hits[-1]+30,hits[-1]+121,30)
    drain=[round(hp(t-1)-hp(t),1) for t in pulses]
    damage_per_pulse=2.5 if stems else 1.5
    heal_per_pulse=3.25 if stems else 2.5
    assert drain==[damage_per_pulse]*4 and hp(hits[0]-1)-hp(hits[-1]+120)==12*len(hits)+4*damage_per_pulse
    initial_hp=float(frames[hits[-1],212]["Health"])
    assert initial_hp <=260-4*heal_per_pulse, "Thorn needs enough missing health to observe all four heals"
    owner_hp=[float(frames[t,212]["Health"]) for t in pulses]
    # Health is serialized to tenths, while the simulation retains quarter units.
    assert all(abs(h-(initial_hp+i*heal_per_pulse))<=.051 for i,h in enumerate(owner_hp,1)), (initial_hp,owner_hp)
    with (client/"mixed-owner-slots.csv").open() as stream:
        cooldowns={int(r["abilityType"]):float(r["end"]) for r in csv.DictReader(stream)
                   if r["hero"]==r["viewer"]=="212" and int(r["abilityType"]) in (BARRAGE,DIRE)
                   and release<=int(r["tick"])<release+180 and float(r["end"])>0 and float(r["cooldown"])==6}
    return {"client":client.name,"recording":rec.name,"snapshotsScanned":data["snapshots"],"unparsedSnapshots":data["unparsedSnapshots"],
            "unparsedActorEntries":actors["unparsedActorEntries"],"ownerCooldownDeadlines":cooldowns,
            "combat":{"release":release,"castWindupTicks":18,"energyBefore":before,"energyAfter":after,
                      "energyAfterLastHit":float(frames[hits[-1],212]["Energy"]),
                      "projectileSpawnOffsets":shots,"impactOffsets":[t-release for t in hits],
                      "projectileRemovalOffsets":[t-release for t in removal_ticks],
                      "damageOnEachHit":12,"target":210,"periodicDamage":drain,"channelLifetimeTicks":lifetime,
                      "equippedBattlerites":c["equippedBattlerites"],"casterHealthBeforePulses":initial_hp,
                      "casterHealthAfterEachPulse":owner_hp,
                      "barbsExpiresAt":hits[-1]+120}}


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    for arg in ("run","reader","archive","output"):cli.add_argument(arg,type=Path)
    cli.add_argument("--complete-match",action="store_true",help="Also verify ownership, rounds, scores, gates and victory in every client.")
    cli.add_argument("--both-volleys",action="store_true",help="Also require a base M2 cast from the same player after the shared cooldown.")
    args=cli.parse_args()
    root=Path((args.run/"guest-source.txt").read_text().strip())
    registry=root/"Battlerite/NetworkStructure.bin"
    host_log=(args.run/"host.txt").read_text()
    begin=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",host_log)[1])
    stems="ParasiticStems" in (args.run/"roster.txt").read_text().split(",")[2].split("+")[1:]
    clients=[check(c,registry,args.reader,begin,stems) for c in sorted(args.run.glob("client-*"))]
    assert len(clients) in (4,6) and all(c["combat"]==clients[0]["combat"] for c in clients)
    release=clients[0]["combat"]["release"]
    # Input is acknowledged by the host before the next simulation step.
    inputs=[(int(t),set(flags.split(", "))) for t,flags in re.findall(r"Input tick=(\d+) seat=2 pressed=([^\r\n]+)",host_log)
            if release-21<=int(t)<=release-18]
    binding={"EXAbility1"} if len(clients)==4 else {"EX","Ability2"}
    applied,= [(t,flags) for t,flags in inputs if binding<=flags]
    owner,=[c["ownerCooldownDeadlines"] for c in clients if c["ownerCooldownDeadlines"]]
    assert set(owner)=={DIRE,BARRAGE} and owner[DIRE]==owner[BARRAGE]
    if args.both_volleys:
        base=[check(c,registry,args.reader,begin,stems,barrage=False) for c in sorted(args.run.glob("client-*"))]
        assert all(c["combat"]==base[0]["combat"] for c in base)
        assert base[0]["combat"]["release"]-18>=release+180
        base_owner,=[c["ownerCooldownDeadlines"] for c in base if c["ownerCooldownDeadlines"]]
        assert set(base_owner)=={DIRE,BARRAGE} and base_owner[DIRE]==base_owner[BARRAGE]>owner[DIRE]
        for client,second in zip(clients,base,strict=True):
            client["leechingThorns"]=second["combat"]
            client["subsequentOwnerCooldownDeadlines"]=second["ownerCooldownDeadlines"]
    host=(args.run/"host-sha256.txt").read_text().strip()
    assert host==hashlib.sha256((root.parent/"server/MixedArenaHost.exe").read_bytes()).hexdigest()
    with zipfile.ZipFile(args.archive) as z:assert z.testzip() is None and hashlib.sha256(z.read("kit/MixedArenaHost.exe")).hexdigest()==host
    out={"version":410,"match":args.run.name,"launchAndInstalledHostSha256":host,
         "releaseZipSha256":hashlib.sha256(args.archive.read_bytes()).hexdigest(),
         "registrySha256":hashlib.sha256(registry.read_bytes()).hexdigest(),
         "acceptedInput":{"seat":2,"hostTick":applied[0],"pressed":sorted(applied[1])},
         "scope":"Independent Battlerite clients on one PC. Events, hit health, owner EX windup, energy and cooldown were checked. Retail reconstruction uses separate v409 casts.",
         "clients":clients}
    if args.complete_match:
        out["completeMatch"]=verify_complete_match(args.run)
    args.output.write_text(json.dumps(out,indent=2)+"\n","utf-8")
    print(len(clients),"client recordings agreed on Thorn Barrage.",clients[0]["combat"])
