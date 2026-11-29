"""Compare Zander's two Stacked Deck volleys as recorded by each private client."""
import argparse
from collections import defaultdict
import json
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from compare_fireball import vector
from compare_intervene import SIRIUS
from replay_world import stock_wire


MAIN = {100153, 524050210}
EXTRA = 1736058159
MIRRORED = {1344667619, 342726782}
SINGLE = 1610903509
IMAGE = 1542592337


def inspect(client, registry, reader, actor_reader, check_impacts):
    replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
    kinds = MAIN | MIRRORED | {EXTRA, SINGLE, IMAGE}
    objects, _ = object_histories(replay, registry, reader, kinds, all_fields=True)
    image, = [o for o in objects if o["type"] == IMAGE]
    clone_at = vector(image["samples"][0]["fields"]["Position"])
    volleys = defaultdict(list)
    ability = stock_wire(registry, 1987108759)
    for obj in objects:
        if obj["type"] == IMAGE:
            continue
        fields = obj["samples"][0]["fields"]
        assert entity(fields["Owner"]) == entity(fields["OriginalOwner"]) == (214, 1)
        assert int(fields["AbilityType"]) == ability and float(fields["Range"]) == 6.5
        assert image["tick"] < obj["tick"] < obj["end"] <= image["end"]
        if check_impacts:
            assert obj["removal"][-2094430326][1] == (212, 1)
        origin = vector(fields["StartPosition"])
        distance = math.dist(origin, clone_at)
        if obj["type"] in MIRRORED or obj["type"] == SINGLE:
            assert abs(distance - .8) < .03
        else:
            assert distance > 3
        volleys[obj["tick"]].append([obj["type"], origin, obj["end"]])
    first, second = sorted(volleys)
    for tick, expected in ((first, MAIN | MIRRORED | {EXTRA}), (second, MAIN | {SINGLE})):
        assert sorted(card[0] for card in volleys[tick]) == sorted(expected)
    result = [{"tick": t, "cards": sorted(volleys[t])} for t in (first, second)]
    if actor_reader:
        actors = trace(replay, registry, actor_reader, [first, second], [1496688063, SIRIUS], window_only=True)
        assert not actors["unparsedActorEntries"] and not actors["unparsedWorldSnapshots"]
        states = {s["tick"]: s["fields"] for s in actors["samples"] if s["actor"] == 214}
        for volley in result:
            tick = volley["tick"]
            elapsed = [float(states[t]["CastingAbilityCastTime"]) for t in range(tick - 10, tick)]
            assert elapsed == [round(step / 30, 2) for step in range(1, 11)], elapsed
            assert states[tick]["IsPostCasting"] == "True"
            assert states[tick - 11]["IsCasting"] == "False"
            volley["castStart"] = tick - 10
            volley["observedWindupSeconds"] = elapsed
            if check_impacts:
                sirius = {s["tick"]: s["fields"] for s in actors["samples"] if s["actor"] == 212}
                impacts = []
                for hit_tick in sorted({end for _, _, end in volley["cards"]}):
                    types = [kind for kind, _, end in volley["cards"] if end == hit_tick]
                    health_lost = float(sirius[hit_tick-1]["Health"]) - float(sirius[hit_tick]["Health"])
                    energy_gained = float(states[hit_tick]["Energy"]) - float(states[hit_tick-1]["Energy"])
                    assert health_lost == 6 * len(types) and energy_gained == 3 * sum(t != SINGLE for t in types)
                    impacts.append({"tick": hit_tick, "siriusHealthLost": health_lost, "zanderEnergyGained": energy_gained})
                volley["impacts"] = impacts
    return {"imageSpawn": image["tick"], "imagePosition": clone_at, "volleys": result}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "reader", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--actor-reader", type=Path, help="Also verify the corrected native Trick Shot windup clock")
    parser.add_argument("--impacts", action="store_true", help="Require the corrected image impact rewards")
    args = parser.parse_args()
    if args.impacts and not args.actor_reader:
        parser.error("--impacts requires --actor-reader")
    registry = Path((args.run / "guest-source.txt").read_text().strip()) / "Battlerite/NetworkStructure.bin"
    clients = sorted(args.run.glob("client-*"))
    assert len(clients) == 4
    captures = [inspect(client, registry, args.reader, args.actor_reader, args.impacts) for client in clients]
    assert all(capture == captures[0] for capture in captures)
    report = {"run": args.run.name, "hostSha256": (args.run / "host-sha256.txt").read_text().strip(),
              "gameplayVersion": 410, "clients": [p.name for p in clients], **captures[0]}
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print("Four clients recorded the same five-card and three-card volleys.")
