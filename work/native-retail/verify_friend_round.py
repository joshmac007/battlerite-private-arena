"""Check network agreement through a knockout independent of either player's hit rate."""
import re
import sys
from pathlib import Path
from verify_illaoi_kit import rows


def verify(run):
    host = (run/"host.txt").read_text()
    result = re.search(r"Duel won actor=(\d+) peer=\d+ defeated=(\d+) hp=(\d+) tick=(\d+)", host)
    assert result, "The host did not finish the round"
    winner, loser, hp, tick = map(int, result.groups())
    assert "errors=0" in host
    seats, logs, vitals = set(), [], []
    for name in ("client-1", "client-2"):
        client = run/name
        types = rows(client/"champion-types.csv")
        owners = {int(r["controlled"]) for r in types}
        assert len(owners)==1
        seats.update(owners)
        assert {int(r["actor"]):int(r["type"]) for r in types} == {200:1937802518,202:1937802501}
        events = rows(client/"illaoi-events.csv")
        victory = [r for r in events if r["action"]=="DuelWon"]
        assert len(victory)==1 and (int(victory[0]["actor"]),int(victory[0]["flags"]),int(victory[0]["tick"]))==(winner,loser,tick)
        logs.append(events)
        final = {int(r["actor"]):(int(r["hp"]),int(r["energy"])) for r in rows(client/"support-vitals.csv")}
        assert final[winner][0]==hp>0 and final[loser][0]==0
        vitals.append(final)
    assert seats=={200,202} and logs[0]==logs[1] and vitals[0]==vitals[1]
    receipts = {int(peer):int(n) for peer,n in re.findall(r"Private cue receipts peer=(\d+) confirmed=(\d+)", host)}
    assert receipts=={0:len(logs[0]),1:len(logs[0])}, receipts
    return f"Both seats acknowledged the same {len(logs[0])} events in order and agreed on actor {winner} winning at tick {tick} with {hp} HP."


if __name__=="__main__":
    print(verify(Path(sys.argv[1])))
