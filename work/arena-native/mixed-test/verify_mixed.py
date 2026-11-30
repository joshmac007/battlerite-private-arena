import argparse
import csv
from collections import defaultdict
from pathlib import Path
import re

IDS = (200, 210, 212, 214, 216, 218)
FIGHT = 1597037275


def require(ok, message):
    if not ok:
        raise ValueError(message)


def verify(run):
    clients = sorted(run.glob("client-*"))
    ids = IDS[:len(clients)]
    expected = set(ids)
    roster_file = run / "roster.txt"
    roster = roster_file.read_text().strip().split(",") if roster_file.is_file() else ["Illaoi", *(["Bakko"]*(len(ids)-1))]
    roster=[name.split("+")[0] for name in roster]
    champion_types={"Ashka":1,"Illaoi":1937802518,"Bakko":1422481252,"Thorn":1463164578,
                    "Sirius":259914044,"Ulric":1455985392,"Zander":1496688063,
                    "Alysia":613085868,"Lucie":467463015,"Freya":1606711539}
    maximum_health={"Ashka":210,"Illaoi":190,"Bakko":260,"Thorn":260,"Sirius":210,"Ulric":240,"Zander":200,
                    "Alysia":210,"Lucie":190,"Freya":240}
    schedule = run / "expected-winners.txt"
    winners = [int(v) for v in schedule.read_text().strip().split(",")] if schedule.exists() else [1,1,1]
    rounds = list(range(1, len(winners) + 1))
    score_path = [(0, 0)]
    for winner in winners:
        blue, red = score_path[-1]
        require(winner in (1,2) and max(blue,red)<3, "Invalid expected round sequence")
        score_path.append((blue+(winner==1),red+(winner==2)))
    require(max(score_path[-1])==3, "Expected sequence must finish a match")
    final_blue,final_red=score_path[-1]
    text = (run / "host.txt").read_text()
    phases = [(int(t), ph, int(r), int(a), int(b)) for t, ph, r, a, b in
              re.findall(r"Arena tick=(\d+) phase=(\w+) round=(\d+) score=(\d+)-(\d+)", text)]
    require([(r, a, b) for _, ph, r, a, b in phases if ph == "Finished"] == [(len(rounds), final_blue, final_red)], "Unexpected authoritative finish")
    require([(r,a,b) for _,ph,r,a,b in phases if ph=="RoundEnding"] == [(r,*score_path[r]) for r in rounds], "Round winner or scoring order mismatch")
    require([r for _, ph, r, _, _ in phases if ph == "SuddenDeath"] == [1], "Expected only round one to reach sudden death")
    require([r for _, ph, r, _, _ in phases if ph == "Fighting"] == rounds, "Round opening missing")
    moves = [(int(t), int(s)) for t, s in re.findall(r"Input tick=(\d+) seat=(\d+) pressed=[^\n]*Ability", text)]
    # Custom Illaoi uses the private edge synchronizer. Its accepted inputs are
    # logged with the native acknowledged tick and the connection's peer id.
    moves.extend((int(t),int(s)) for s,t in re.findall(r"Input peer=(\d+) ack=(\d+) [^\n]*pressed=[^\n]*Ability",text))
    allowners = set()
    summary = []
    for dest in clients:
        ranges = defaultdict(list)
        hp = defaultdict(list)
        gates = set()
        scores = []
        owners = set()
        hud = []
        for row in csv.DictReader((dest/"mixed-state.csv").open()):
            r, actor = int(row["round"]), int(row["actor"])
            if r < 1:
                continue
            owner = int(row["owner"])
            owners.add(owner)
            require(int(row["type"]) == champion_types[roster[ids.index(actor)]], f"{dest.name} actor {actor} unexpected champion type")
            require(int(row["team"]) == 1 + ids.index(actor) % 2, "Team ownership changed")
            score = (int(row["score1"]), int(row["score2"]))
            if not scores or scores[-1] != score:
                scores.append(score)
            gates.add((r, int(row["gate"])))
            hp[r, actor].append(int(row["hp"]))
            if int(row["phase"]) == FIGHT:
                ranges[r, actor].append((float(row["x"]), float(row["y"])))
            if float(row["hudTimer"]) != -999:
                hud.append(float(row["hudTimer"]))
        require(len(owners) == 1, f"{dest.name} has multiple controlled seats")
        owner = owners.pop()
        require(owner not in allowners, "Duplicate client control")
        allowners.add(owner)
        expected_scores = set(score_path)
        require(scores == score_path, f"{dest.name} reported unexpected score transitions: {scores}")
        for r in rounds:
            require((r, 0) in gates and (r, 1) in gates, f"{dest.name} round {r} gate")
            for actor in ids:
                pts = ranges[r, actor]
                require(pts and max((x-pts[0][0])**2 + (y-pts[0][1])**2 for x, y in pts) > 1,
                        f"{dest.name} round {r} actor {actor} did not move one unit")
                require(max(hp[r, actor]) == maximum_health[roster[ids.index(actor)]], "Lost native reset")
                if 1+ids.index(actor)%2 != winners[r-1]:
                    require(min(hp[r, actor]) <= 0, f"{dest.name} r{r} losing actor {actor} stayed alive")
        children = dest / "mixed-children.csv"
        child_count = 0
        if children.is_file():
            checked = set()
            for row in csv.DictReader(children.open()):
                if not row.get("parent"):
                    continue
                actor = int(row["actor"])
                option = ("AbilityStateSystem", "ItemSystem", "BattleriteStateSystem").index(row["field"])
                # Check post-initialization samples; snapshots of spawning entities may precede child creation.
                if int(row["tick"]) <= phases[0][0] + 30:
                    continue
                expected_id = 300 + 3 * ids.index(actor) + option
                require((int(row["child"]), int(row["generation"]), int(row["childType"]), int(row["parent"])) ==
                        (expected_id, 1, (836664685, 1278685676, 1492120810)[option], actor),
                        f"{dest.name} invalid {row['field']} of {actor}")
                checked.add((actor, option))
            child_count = len(checked)
            require(child_count == len(ids)*3, f"{dest.name} missing child readbacks")
        visual = dest / "mixed-topbar.csv"
        if visual.is_file():
            topbar = [r for r in csv.DictReader(visual.open()) if r.get("enemyWins")]
            pips = {(int(r["alliedWins"]), int(r["enemyWins"])) for r in topbar}
            expected_pips = expected_scores if ids.index(owner) % 2 == 0 else {(red, blue) for blue, red in expected_scores}
            require(pips == expected_pips, f"{dest.name} native score indicator disagreed with its team's view: {pips}")
            clock = [float(r["timer"]) for r in topbar if r["phase"] == str(FIGHT)]
            clock_text = f" Native score indicator read {len(score_path)} score states. HUD clock {min(clock):.1f}..{max(clock):.1f}s."
        else:
            clock_text = f" HUD range {min(hud):.2f}..{max(hud):.2f}s." if hud else ""
        summary.append(f"{dest.name} saw owner {owner}, full roster, {final_blue}-{final_red} score, health resets and all losing-team deaths over {len(rounds)} rounds."
                       + (f" All {child_count} system children verified." if child_count else "") + clock_text)
    require(allowners == expected, "Missing independent control")
    for r in rounds[1:]:
        start = next(t for t, ph, rr, _, _ in phases if rr == r and ph == "Fighting")
        end = next(t for t, ph, rr, _, _ in phases if rr == r and ph == "RoundEnding")
        require({s for t, s in moves if start <= t <= end} == set(range(len(ids))), f"Round {r} omitted per-client attack input")
        # Champion-specific host evidence applies only when that champion is in the roster.
        if "Bakko" in roster:
            require(any(start <= int(t) <= end for t in re.findall(r"Hit tick=(\d+)", text)), "Missing Bakko attack damage")
        if "Illaoi" in roster:
            require(any(start <= int(t) <= end for t in re.findall(r"Illaoi tick=(\d+) event=", text)), "Missing Illaoi attack")
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("run", type=Path)
    args = parser.parse_args()
    print("\n".join(verify(args.run)))
