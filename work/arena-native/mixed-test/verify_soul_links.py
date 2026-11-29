"""Check Soul Bind duration and shared damage and Spirit Link successors on every private client."""
import argparse
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"combat"))
from attributed_casts import entity
from cast_trace import object_histories, trace
from replay_world import stock_wire
from soul_bolt_evidence import ABILITY, BIND, BOLT, LINK
from trick_shot_impacts import actor_states


def inspect_damage(replay, reg, reader, actors):
    hearts = 1988960424
    objects, _ = object_histories(replay, reg, reader, {BOLT, BIND, LINK, hearts}, all_fields=True)
    bolts = [o for o in objects if o["type"] == BOLT]
    assert [b["removal"][-2094430326][1] for b in bolts] == [(214,1), (210,1), (214,1), (200,1), (200,1)]
    owner = (212,1)
    assert all(entity(o["samples"][0]["fields"]["Owner"]) == owner and
               int(o["samples"][0]["fields"]["AbilityType"]) == stock_wire(reg,ABILITY) for o in objects if o["type"]!=hearts)
    first, second, refresh, ally, recast = [b["end"] for b in bolts]
    statuses = [o for o in objects if o["type"] == BIND]
    assert len(statuses) == 2
    assert [(o["tick"],o["end"]) for o in statuses] == [(first,refresh+180),(second,second+180)]
    assert [entity(o["samples"][0]["fields"]["Target"]) for o in statuses] == [(214,1),(210,1)]
    duration, = [float(s["fields"]["Duration"]) for s in statuses[0]["samples"] if s["tick"] == refresh]
    assert abs(duration - (refresh-first+180)/30) < .011
    links = [o for o in objects if o["type"] == LINK]
    assert len(links) == 4
    replacements = []
    for target in (owner,(200,1)):
        old, new = [o for o in links if entity(o["samples"][0]["fields"]["Target"]) == target]
        assert (old["tick"], old["end"], new["tick"], new["end"]) == (ally, recast, recast, recast+180)
        assert old["removal"][236468642] == (6,tuple(new["entity"])) and old["removal"][-103042966] == (1,1)
        replacements.append({"target":target,"old":old["entity"],"successor":new["entity"]})
    types = [1134478706,1455985392,1937802518,1496688063]
    state = actor_states(trace(replay,reg,actors,[refresh],types,full_history_types=types))
    def health(actor,tick):
        return state((actor,1),tick)["Health"]
    loss = health(214,refresh-1)-health(214,refresh)
    received = health(210,refresh)-health(210,refresh+1)
    assert loss == 10 and health(210,refresh) == health(210,refresh-1)
    # Ulric can still have Hearts from the scripted Zander volley. Verify the
    # actual buff at the impact before allowing the reduced health delta.
    fortified = any(o["type"]==hearts and o["tick"]<=refresh+1<o["end"] and
                    entity(o["samples"][0]["fields"]["Target"])==(210,1) for o in objects)
    assert abs(received-loss*.3*(.85 if fortified else 1))<.101
    assert health(214,refresh+2) == health(214,refresh) and health(210,refresh+2) == health(210,refresh+1)
    return dict(boltHits=[b["end"] for b in bolts], bindObject=statuses[0]["entity"], bindDuration=duration,
                damageTick=refresh, damage=loss, sharedTick=refresh+1, sharedHealthLoss=received,
                recipientHadHearts=fortified, linkReplacements=replacements)

def inspect_healing(replay, reg, reader, actors):
    cards = {100153,524050210}
    objects, _ = object_histories(replay,reg,reader,cards|{BOLT,LINK},all_fields=True)
    bolt, = [o for o in objects if o["type"]==BOLT]
    marks = [o for o in objects if o["type"]==LINK]
    shots = [o for o in objects if o["type"] in cards]
    first = bolt["end"]
    assert bolt["removal"][-2094430326][1]==(210,1) and len(marks)==2
    assert {entity(o["samples"][0]["fields"]["Target"]) for o in marks}=={(210,1),(214,1)}
    assert all(entity(o["samples"][0]["fields"]["Owner"])==(214,1) and o["tick"]==first and o["end"]==first+180 for o in marks)
    assert {o["type"] for o in shots}==cards and len(shots)==2
    tick, = {o["end"] for o in shots}
    assert first<tick<first+180 and all(o["removal"][-2094430326][1]==(212,1) and
                                        entity(o["samples"][0]["fields"]["Owner"])==(210,1) for o in shots)
    types = [1134478706,1455985392,1496688063]
    state = actor_states(trace(replay,reg,actors,[first,tick],types,full_history_types=types))
    def change(actor,t):
        return state((actor,1),t)["Health"]-state((actor,1),t-1)["Health"]
    assert (change(210,first),change(214,first))==(8,4)
    assert (change(212,tick),change(210,tick),change(214,tick))==(-12,4,2)
    assert change(210,tick+1)==change(214,tick+1)==0
    return dict(linkTick=first,cardImpactTick=tick,enemyDamage=-change(212,tick),zanderHealing=change(210,tick),
                polomaHealing=change(214,tick),transferDelay=0)


def inspect_run(run, reader, actors, inspect):
    reg = Path((run/"guest-source.txt").read_text().strip())/"Battlerite/NetworkStructure.bin"
    clients = sorted(run.glob("client-*"))
    assert len(clients) == 4
    results = [inspect(next((client/"Battlerite/ClientReplays").glob("*.clientreplay")),reg,reader,actors) for client in clients]
    assert all(result == results[0] for result in results)
    return dict(run=run.name,hostSha256=(run/"host-sha256.txt").read_text().strip(),
                clients=[c.name for c in clients], **results[0])

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for k in ("damage_run","healing_run","reader","actors","output"):
        parser.add_argument(k,type=Path)
    a = parser.parse_args()
    damage = inspect_run(a.damage_run,a.reader,a.actors,inspect_damage)
    healing = inspect_run(a.healing_run,a.reader,a.actors,inspect_healing)
    assert damage["hostSha256"]==healing["hostSha256"]
    report = dict(gameplayVersion=410,damage=damage,healing=healing)
    a.output.write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    print("All four client views agreed in both rooms, including next-tick damage and same-tick card healing.")
