"""Check the public dash, hit removal, rebound, knockback and snare on independent clients."""
import argparse
import csv
import json
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat"))
from attributed_casts import entity
from cast_trace import object_histories
from compare_fireball import vector
from fireball_cast_timing import object_state_fields
from molten_fist_evidence import ABILITY, DASH, LAUNCH, PUSH, SLOW
from replay_world import stock_wire


def check(client, registry, reader):
    replay, = (client / "Battlerite/ClientReplays").glob("*.clientreplay")
    effects, coverage = object_histories(replay, registry, reader, {DASH, LAUNCH, PUSH, SLOW}, all_fields=True)
    wire = str(stock_wire(registry, ABILITY))
    owned = [effect for effect in effects if effect["samples"][0]["fields"].get("AbilityType") == wire]
    assert len(owned) == 4
    by_type = {effect["type"]: effect for effect in owned}
    dash, jump, push, slow = [by_type[k] for k in (DASH, LAUNCH, PUSH, SLOW)]
    start, hit, land = dash["tick"], dash["end"], jump["end"]
    assert start < hit <= start+9 and hit == jump["tick"] == push["tick"] == slow["tick"]
    assert dash["removal"] == {-462451296: (1, 1)}
    assert land == hit+9 and push["end"] == hit+17 and slow["end"] == hit+45
    owner, enemy = (212, 1), (210, 1)
    for effect, duration, target in ((dash, .3, owner), (jump, .3, owner), (push, .55, enemy), (slow, 1.5, enemy)):
        fields = effect["samples"][0]["fields"]
        assert entity(fields["Owner"]) == owner and entity(fields["Target"]) == target
        assert float(fields["Duration"]) == duration
    assert float(slow["samples"][0]["fields"]["SlowFactor"]) == .25
    phases = object_state_fields(replay, {(i, *owner) for i in range(start-4, land+1)}, registry, reader, 1, True)
    f = lambda tick: phases[tick, *owner][1]
    assert f(start-4).get("CastingAbilityType") != wire and f(start-3)["CastingAbilityType"] == wire
    assert f(start)["IsPostCasting"] == "True" and f(start+6)["IsPostCasting"] == "False"
    assert f(start)["IsTravelling"] == f(land-1)["IsUnHitable"] == "True" and f(land)["IsTravelling"] == "False"
    assert float(f(hit)["Energy"]) - float(f(hit-1)["Energy"]) == 6
    with (client / "mixed-state.csv").open() as stream:
        samples = list(csv.DictReader(stream))
    def position(actor, first, last):
        row = next(r for r in samples if int(r["actor"]) == actor and first <= int(r["tick"]) <= last)
        return [float(row["x"]), float(row["y"])]
    origin = position(212, start-6, start)
    returned = position(212, land, land+6)
    endpoint = vector(jump["samples"][0]["fields"]["TargetPosition"])
    assert math.dist(origin, endpoint) < .03 and math.dist(returned, origin) < .03
    with (client / "mixed-owner-slots.csv").open() as stream:
        deadlines = [float(r["end"]) for r in csv.DictReader(stream) if r["viewer"] == r["hero"] == "212"
                     and r["abilityType"] == str(ABILITY) and start <= int(r["tick"]) <= land+24]
    clips = []
    if deadlines:
        assert any(abs(end - float(dash["samples"][0]["fields"]["ServerCreateTime"]) - 9) < .12 for end in deadlines)
        with (client / "ashka-native-model.csv").open() as stream:
            clips = sorted({clip for row in csv.DictReader(stream) if start-3 <= int(row["tick"]) <= land+2
                            and int(row["renderers"]) > 0 and row["ability"] == str(ABILITY)
                            for clip in row["clips"].split("|") if clip in ("Igniter_LavaStream", "Igniter_Inair")})
        assert "Igniter_LavaStream" in clips, clips
    return {"client": client.name, "unparsedSnapshots": dict(coverage.failures), "ownerHud": bool(deadlines),
            "renderedCastClips": clips, "events": {"release": start, "contact": hit, "return": land,
            "pushEnd": push["end"], "snareEnd": slow["end"], "reboundEndpoint": endpoint, "energyGain": 6}}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("run", "reader", "output"):
        parser.add_argument(name, type=Path)
    a = parser.parse_args()
    registry = Path((a.run / "guest-source.txt").read_text()) / "Battlerite/NetworkStructure.bin"
    clients = [check(c, registry, a.reader) for c in sorted(a.run.glob("client-*"))]
    assert len(clients) == 4 and sum(c["ownerHud"] for c in clients) == 1
    assert all(c["events"] == clients[0]["events"] for c in clients)
    report = {"scope": "Single private E cast with no battlerites, against Bakko on Mount Araz; four local native clients.",
              "gameplayVersion": 410, "run": a.run.name, "hostSha256": (a.run/"host-sha256.txt").read_text(), "clients": clients}
    a.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print(clients[0]["events"])
