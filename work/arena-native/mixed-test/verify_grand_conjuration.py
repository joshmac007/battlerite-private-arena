"""Read the four native client replays from the short Zander M2 drill."""
import argparse
import json
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from grand_conjuration_evidence import ABILITY, MAIN, IMAGE, targets
from replay_world import stock_wire
from trick_shot_impacts import actor_states


def inspect(client, registry, reader, actor_reader):
    replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
    catalyst = 1154414637
    objects, _ = object_histories(replay, registry, reader, {MAIN, IMAGE, catalyst}, all_fields=True)
    shot, = [o for o in objects if o["type"] == MAIN]
    status, = [o for o in objects if o["type"] == catalyst]
    assert all(o["type"] != IMAGE for o in objects)
    first = shot["samples"][0]["fields"]
    assert entity(first["Owner"]) == entity(first["OriginalOwner"]) == (214, 1)
    assert int(first["AbilityType"]) == stock_wire(registry, ABILITY) and float(first["Range"]) == 11.5
    hit, = [s for s in shot["samples"] if (212, 1) in targets(s["fields"].get("Targets", ""))]
    tick = hit["tick"]
    fields = status["samples"][0]["fields"]
    assert tick == status["tick"] and status["end"] - tick == 75
    assert entity(fields["Owner"]) == (214, 1) and entity(fields["Target"]) == (212, 1)
    turn, = [s for s in shot["samples"] if "ReflectTime" in s["fields"]]
    assert entity(turn["fields"]["Owner"]) == (214, 1) and tick < turn["tick"] < shot["end"]
    launch_position = vector(first["StartPosition"])
    launch_heading = vector(first["Direction"])
    distance = min(float(first["Range"]), 28*(turn["tick"]-shot["tick"])/30)
    predicted = [x+d*distance/math.hypot(*launch_heading) for x,d in zip(launch_position,launch_heading)]
    redirect_error = math.dist(predicted,vector(turn["fields"]["StartPosition"]))
    assert redirect_error < .1, (predicted,turn["fields"])
    actors = trace(replay, registry, actor_reader, [tick], [1496688063, 259914044], window_only=True)
    state = actor_states(actors)
    health = [state((212, 1), t)["Health"] for t in (tick-1, tick)]
    energy = [state((214, 1), t)["Energy"] for t in (tick-1, tick)]
    assert health[0] - health[1] == 28 and energy[1] - energy[0] == 10
    return {"release": shot["tick"], "impact": tick, "siriusHealth": health, "zanderEnergy": energy,
            "redirect": turn, "redirectPositionError":redirect_error,
            "removed": shot["end"], "catalystExpires": status["end"]}


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "reader", "actor_reader", "output"):
        p.add_argument(name, type=Path)
    a = p.parse_args()
    registry = Path((a.run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    clients = sorted(a.run.glob("client-*"))
    assert len(clients) == 4
    captures = [inspect(client, registry, a.reader, a.actor_reader) for client in clients]
    assert all(c == captures[0] for c in captures)
    report = {"gameplayVersion": 410, "run": a.run.name, "clients": [c.name for c in clients],
              "hostSha256": (a.run / "host-sha256.txt").read_text().strip(), **captures[0]}
    a.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print("All four private client replays agree on the hit, energy, ricochet and Catalyst lifetime.")
