"""Verify that a complete packaged match booted from a clean Steam installation."""
import argparse
import hashlib
import json
import re
import zipfile
from pathlib import Path

from verify_mixed import IDS, require, verify


def zander_volleys(clients, roster, run, reader, registry):
    from collections import defaultdict
    from verify_trick_shot import MAIN, EXTRA, MIRRORED, SINGLE
    from cast_trace import object_histories
    from attributed_casts import entity
    from replay_world import stock_wire
    seats = {IDS[i] for i, champion in enumerate(roster) if champion.split("+")[0] == "Zander"}
    require(seats, "No Zander seat in the match")
    kinds = MAIN | MIRRORED | {EXTRA, SINGLE}
    wire = stock_wire(registry, 1987108759)
    reference = None
    for client in clients:
        replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
        objects, _ = object_histories(replay, registry, reader, kinds)
        events = []
        for obj in objects:
            fields = obj["samples"][0]["fields"]
            owner = entity(fields["OriginalOwner"])
            require(owner and owner[0] in seats and int(fields["AbilityType"]) == wire, "Wrong Trick Shot attribution")
            removal = obj.get("removal") or {}
            target = removal.get(-2094430326, (None, None))[1]
            events.append((obj["tick"], owner[0], obj["type"], obj["end"], target))
        events.sort()
        if reference is None:
            reference = events
        require(events == reference, f"{client.name} disagreed on Trick Shot casts or contacts")
    volleys = defaultdict(list)
    for tick, owner, kind, end, target in reference:
        volleys[tick, owner].append(kind)
    require(volleys and all(MAIN.issubset(kinds) for kinds in volleys.values()), "Missing native Trick Shot volley")
    require(any(target and target[0] for _, _, _, _, target in reference), "No observed card impacts")
    phases = re.findall(r"Arena tick=(\d+) phase=Fighting round=(\d+)", (run / "host.txt").read_text())
    rounds = defaultdict(int)
    for tick, owner in volleys:
        rnd = max(int(r) for t,r in phases if int(t) <= tick)
        rounds[rnd] += 1
    return {"matchingClients": len(clients), "casters": sorted(seats), "volleysByRound": dict(rounds),
            "projectiles": len(reference), "contacts": sum(bool(target and target[0]) for _,_,_,_,target in reference)}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def check(run, archive, card_reader=None):
    private = Path((run / "guest-source.txt").read_text()).parent
    stock = Path((run / "stock-source.txt").read_text()).resolve()
    configured = (private / "steam-source.txt").read_text(encoding="utf-8-sig").strip()
    require(stock == Path(configured).resolve(), "Host used a different Steam installation")
    require(not any(stock.rglob("*.clientreplay")), "Steam source contains replays")
    require((run / "opening-source.txt").read_text() == "--local-opening", "Host used a replay opening")
    host_hash = digest(private / "server/MixedArenaHost.exe")
    require(host_hash == (run / "host-sha256.txt").read_text().strip(), "Installed host changed after launch")
    with zipfile.ZipFile(archive) as z:
        require(z.testzip() is None, "Damaged archive")
        require(not any(name.lower().endswith(".clientreplay") for name in z.namelist()), "ZIP contains a replay")
        require(hashlib.sha256(z.read("kit/MixedArenaHost.exe")).hexdigest() == host_hash, "Packaged host differs")
        for name in ("Install Team Arena.cmd", "Install.ps1", "InstallTeamArena.ps1", "PrivateEndpoints.ps1",
                     "TeamArena.ps1", "Host 2v2.cmd", "Host 3v3.cmd", "Join Team Arena.cmd", "Start here.txt"):
            require(z.read(name) == (private.parent / name).read_bytes(), "Installed launcher differs: " + name)
    clients = sorted(run.glob("client-*"))
    require(len(clients) in (4, 6), "Unexpected number of clients")
    expected_users = {(str(i), str(i + 1)) for i in range(len(clients))}
    match_ids = set()
    recordings = []
    for client in clients:
        log = (client / "client.log").read_text(encoding="utf8", errors="replace")
        users = re.findall(r"Got user data for userId \{ Id: (\d+) Gen: 1\} with name Player (\d+)\s*$", log, re.M)
        require(set(users) == expected_users, "Incorrect generated seat names in " + client.name)
        ids = set(re.findall(r"MatchId: ([0-9a-fA-F]{32})\b", log))
        require(len(ids) == 1 and "ArenaClient spawned" in log, "Missing native Arena setup in " + client.name)
        match_ids.update(ids)
        replays = list((client / "Battlerite/ClientReplays").glob("*.clientreplay"))
        require(len(replays) == 1 and replays[0].stat().st_size > 0, "Missing completed recording in " + client.name)
        recordings.append({"client": client.name, "recording": replays[0].name})
    require(len(match_ids) == 1, "Clients disagree on their match ID")
    manifest = stock.parents[1] / "appmanifest_504370.acf"
    build = re.search(r'"buildid"\s+"(\d+)"', manifest.read_text())
    require(build is not None and build[1] == "25058153", "Unexpected Steam build")
    roster = (run / "roster.txt").read_text().strip().split(",")
    cards = zander_volleys(clients, roster, run, card_reader, private / "client/Battlerite/NetworkStructure.bin") if card_reader else None
    return {"run": run.name, "steamBuild": build[1], "gameplayVersion": 410, "seats": len(clients),
            "archive":archive.name, "zipSha256": digest(archive), "installedHostSha256": host_hash, "matchId": match_ids.pop(),
            "steamSourceReplays": 0, "opening": "generated", "roster": roster,
            **({"trickShot": cards} if cards else {}),
            "clients": recordings, "completeMatch": verify(run),
            "expectedRoundWinners": (run / "expected-winners.txt").read_text().strip().split(",") if (run / "expected-winners.txt").is_file() else ["1","1","1"],
            "scope": "Independent local client processes with observers. Round wins come from normal server resolution."}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "archive", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--card-reader",type=Path,help="Verify Zander's actual Trick Shot projectiles and contacts across all client replays")
    args = parser.parse_args()
    report = check(args.run, args.archive, args.card_reader)
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print(f"{report['seats']} clients completed a private match from {report['zipSha256']}")
