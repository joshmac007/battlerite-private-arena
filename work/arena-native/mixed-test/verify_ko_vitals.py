"""Compare public KO health and energy in retail and a completed private Arena match."""
import argparse
import csv
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import trace
from trick_shot_impacts import actor_states


def transitions(replay, registry, reader, champions, ticks=None):
    history = trace(replay, registry, reader, ticks or [], champions,
                    full_history_types=champions if ticks is None else ())
    state = actor_states(history, ("Health", "Energy"))
    deaths = []
    for sample in history["samples"]:
        fields = sample["fields"]
        if "Health" not in fields or float(fields["Health"]) > 0:
            continue
        actor = sample["actor"], sample["generation"]
        t = sample["tick"]
        before = state(actor, t-1)
        if not before or before.get("Health", 0) <= 0:
            continue
        after = state(actor, t)
        deaths.append(dict(tick=t, victim=actor, champion=sample["type"], killer=entity(fields.get("DeathOwner")),
                           healthBefore=before["Health"], healthAfter=after["Health"],
                           energyBefore=before.get("Energy"), energyAfter=after.get("Energy")))
    return deaths


def native_cases(client):
    # Use the visible round and victim to locate the interval, then read exact transition ticks from the replay.
    first = {}
    champions = set()
    with (client/"mixed-state.csv").open() as f:
        for row in csv.DictReader(f):
            champions.add(int(row["type"]))
            if int(row["round"]) > 0 and int(row["dead"]) and float(row["hp"]) <= 0:
                first.setdefault((int(row["round"]),int(row["actor"])),int(row["tick"]))
    if not first:
        raise ValueError(f"{client.name} observed no deaths")
    return champions, first


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for entry in ("run", "retail_replay", "game", "reader", "output"):
        parser.add_argument(entry, type=Path)
    args = parser.parse_args()
    headers = Path(__file__).resolve().parents[1] / "bootstrap/roster-parity-headers.ndjson"
    header, = [r for r in map(json.loads, headers.read_text(encoding="utf-8-sig").splitlines())
               if r.get("version")==410 and r.get("file") and Path(r["file"]).resolve()==args.retail_replay.resolve()]
    retail = transitions(args.retail_replay, args.game/"Battlerite/NetworkStructure.bin", args.reader, header["championIds"])
    if not any(d["healthAfter"]<0 and d["energyBefore"]==d["energyAfter"] and (d["energyAfter"] or 0)>0 for d in retail):
        raise ValueError("Missing retail evidence for retained KO energy and signed health")
    source = Path((args.run/"guest-source.txt").read_text())
    clients, reference = [], None
    for client in sorted(args.run.glob("client-*")):
        replay, = (client/"Battlerite/ClientReplays").glob("*.clientreplay")
        champions, seen = native_cases(client)
        deaths = transitions(replay, source/"Battlerite/NetworkStructure.bin", args.reader, champions, list(seen.values()))
        if len(deaths)!=len(seen) or any(not any(d["victim"][0]==actor and abs(t-d["tick"])<=15 for d in deaths)
                                        for (_,actor),t in seen.items()):
            raise ValueError(f"{client.name} HUD and replay KO counts or times differ")
        if reference is not None and deaths!=reference:
            raise ValueError(f"{client.name} disagrees about a KO")
        reference=deaths
        clients.append(dict(client=client.name,replay=replay.name))
    if len(clients) not in (4,6) or "phase=Finished" not in (args.run/"host.txt").read_text():
        raise ValueError("Missing full match or native clients")
    if not any(d["healthAfter"]<0 and d["energyAfter"]==d["energyBefore"] and (d["energyAfter"] or 0)>0 for d in reference):
        raise ValueError("Native clients did not observe retained positive energy on an overkill")
    if any(d["energyBefore"] is None or d["energyAfter"]!=d["energyBefore"] for d in reference):
        raise ValueError("Energy changed on a sampled native KO. Check for a simultaneous cast or gain.")
    args.output.write_text(json.dumps(dict(retailRecording=args.retail_replay.name,retailGameplayVersion=410,
        originalTransitions=retail,run=args.run.name,hostSha256=(args.run/"host-sha256.txt").read_text().strip(),
        clients=clients,privateTransitions=reference,
        scope="Same KO fields across independent encounters. Victims and incoming damage differ between matches."),indent=2)+"\n",encoding="utf8")
