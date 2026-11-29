"""Check the native F release and its two hits in each friend's recording."""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
import re
import sys
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from cast_trace import trace
from leap_evidence import BAKKO, scan
from replay_world import stock_types
from shield_dash_evidence import CARRY, STUN


ABILITY = 16920816
MAMMOTH = 1649637372
HEROES = [BAKKO, 1463164578, 1937802518]


def verify_client(client, registry, reader, begin, wire):
    recording, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
    marker=client/"charge-window-end.txt"
    until=int(marker.read_text())-15 if marker.is_file() else begin+1050
    history = scan(recording, registry, until, heroic_charge=True)
    cast, = [c for c in history["casts"] if c["owner"] == (210, 1)]
    release = cast["release"]
    actors = trace(recording, registry, reader, [release-15, release, release+25], HEROES, window_only=True)
    assert not actors["unparsedWorldSnapshots"] and not actors["unparsedActorEntries"]
    frames = {(s["actor"], s["tick"]): s["fields"] for s in actors["samples"]}
    def value(actor, tick, name):
        return float(frames[actor, tick][name])
    def health_loss(actor, tick):
        return value(actor, tick-1, "Health") - value(actor, tick, "Health")
    winds = [t for (a,t), f in frames.items() if a == 210 and t < release and
             f.get("IsCasting") == "True" and f.get("CastingAbilityType") == str(wire)]
    assert len(set(winds)) == 24 and min(winds) == release-24, (release, winds)
    assert value(210, release-1, "Energy") == 100 and value(210, release, "Energy") == 0
    carry, = [e for e in cast["effects"] if e["object"] == CARRY]
    primary = carry["target"][0]
    stuns = {e["target"][0]:e for e in cast["effects"] if e["object"] == STUN}
    push, = [e for e in cast["effects"] if e["object"] == 39]
    assert primary == 212 and set(stuns) == {200, primary} and push["target"] == (200, 1)
    impact = stuns[primary]["tick"]
    assert carry["removedTick"] == push["tick"] == stuns[200]["tick"] == impact
    duration = 30 if MAMMOTH in (cast["equippedBattlerites"] or []) else 8
    assert all(e["removedTick"] - impact == duration for e in stuns.values())
    assert push["removedTick"] - impact == 9
    assert health_loss(primary, carry["tick"]) == 35 and health_loss(primary, impact) == 28
    assert health_loss(200, carry["tick"]) == 0 and health_loss(200, impact) == 28
    for ally in (210, 214, 218):
        if (ally, impact) in frames:
            assert health_loss(ally, carry["tick"]) == health_loss(ally, impact) == 0
    with (client / "mixed-owner-slots.csv").open() as stream:
        deadlines = [float(r["end"]) for r in csv.DictReader(stream)
                     if r["viewer"] == r["hero"] == "210" and r["abilityType"] == str(ABILITY)
                     and r["slot"] == "6" and float(r["cooldown"]) == 1 and
                     release <= int(r["tick"]) < release + 90 and float(r["end"]) > 0]
    positions=[]
    with (client/"mixed-state.csv").open() as stream:
        for r in csv.DictReader(stream):
            t,actor=int(r["tick"]),int(r["actor"])
            if actor not in (210,212) or not release<=t<=impact+9:
                continue
            actual=[float(r[k]) for k in ("x","y")]
            server=[value(actor,t,k) for k in ("x","y")]
            positions.append({"tick":t,"actor":actor,"clientPosition":actual,"serverPosition":server,
                              "distance":math.dist(actual,server)})
    assert {s["actor"] for s in positions}=={210,212}
    return {"client":client.name, "recording":recording.name, "snapshotCount":history["snapshots"],
            "unparsedSnapshots":history["unparsedSnapshots"], "unparsedActorEntries":actors["unparsedActorEntries"],
            "observedOwnerCooldownDeadline":max(deadlines, default=None),
            "sampledClientMotion":positions,"maxClientServerPositionDifference":max(s["distance"] for s in positions),
            "combat":{"cast":cast, "windupTicks":len(set(winds)), "energySpentOnRelease":100,
                      "primary":primary, "grabDamage":35, "impactDamage":28, "nearbyTarget":200,
                      "nearbyDamage":28, "stunTicks":duration, "nearbyKnockbackTicks":9}}


def verify(run, reader, archive=None):
    root = Path((run / "guest-source.txt").read_text().strip())
    registry = root / "Battlerite/NetworkStructure.bin"
    wire = stock_types(registry).index(ABILITY)
    begin = int(re.search(r"Arena tick=(\d+) phase=Fighting round=1", (run / "host.txt").read_text())[1])
    clients = [verify_client(c, registry, reader, begin, wire) for c in sorted(run.glob("client-*"))]
    assert len(clients) in (4, 6) and all(c["combat"] == clients[0]["combat"] for c in clients)
    assert any(c["observedOwnerCooldownDeadline"] is not None for c in clients)
    host_hash=(run/"host-sha256.txt").read_text().strip()
    installed=hashlib.sha256((root.parent/"server/MixedArenaHost.exe").read_bytes()).hexdigest()
    if installed!=host_hash:raise ValueError("The installed host differs from the launch digest")
    archive_hash=None
    if archive is not None:
        with zipfile.ZipFile(archive) as z:
            if z.testzip() is not None or hashlib.sha256(z.read("kit/MixedArenaHost.exe")).hexdigest()!=host_hash:
                raise ValueError("The supplied release archive differs from the tested host")
        archive_hash=hashlib.sha256(archive.read_bytes()).hexdigest()
    return {"gameplayVersion":410, "privateMatch":run.name, "hostSha256":host_hash,"installedHostSha256":installed,
            "releaseZipSha256":archive_hash,
            "registrySha256":hashlib.sha256(registry.read_bytes()).hexdigest(), "clients":clients,
            "scope":"Independent native clients on one PC. Server-authoritative health and effect events during one private encounter. Input acceptance after recovery, model animation and identical retail starting conditions require separate evidence."}


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    for key in ("run","reader","output"):
        cli.add_argument(key, type=Path)
    cli.add_argument("--archive",type=Path,help="Check the tested host against this release ZIP.")
    args = cli.parse_args()
    result = verify(args.run, args.reader,args.archive)
    args.output.write_text(json.dumps(result, indent=2)+"\n", "utf-8")
    print(len(result["clients"]), "clients agreed on both Heroic Charge hits.")
