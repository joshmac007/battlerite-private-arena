"""Verify Wake, Vessel and recast timing as observed by two retail clients."""
from pathlib import Path
import math
import re
from verify_illaoi_kit import plateau, point, rows


def verify(run):
    clients = [Path(run) / seat for seat in ("client-1", "client-2")]
    events, other = [rows(client / "illaoi-events.csv") for client in clients]
    assert events == other, "The viewer and caster decoded different cues"

    def casts(name, marks=None):
        return [row for row in events if row["action"] == name and row["actor"] == "200"
                and (marks is None or int(row["marks"]) == marks)]

    def tick(row):
        return int(row["tick"])

    anchor, = casts("SpiritAnchor")
    spirit, = casts("SpiritSpent", 1)
    inner, = casts("WakeInner")
    power, = casts("WallAnchor", 2)
    assert tick(anchor) < tick(spirit) == tick(inner)
    assert int(spirit["flags"]) == 8 and int(spirit["duration"]) == 90
    assert tick(power) == tick(inner) and int(power["duration"]) == 120
    assert math.dist(point(anchor), point(inner)) < 2
    warning, = casts("LessonCall", 1)
    impact, = casts("LessonSlam", 1)
    assert int(warning["duration"]) == 18 and tick(impact) - tick(warning) == 18
    assert point(warning) == point(impact) and warning["heading"] == impact["heading"]
    steps = casts("BreakerStep")
    assert len(steps) == 2 and 45 <= tick(steps[1]) - tick(steps[0]) < 120
    fast_calls, fast_slams = casts("LessonCall", 2), casts("LessonSlam", 2)
    assert len(fast_calls) == len(fast_slams) == 2
    for call, slam in zip(fast_calls, fast_slams):
        assert any(tick(step) == tick(call) and int(step["flags"]) > 0 for step in steps)
        assert tick(slam) == tick(call) + int(call["duration"]) == tick(call) + 12
    owners, final_hp = set(), []
    for client in clients:
        positions = rows(client / "champion-positions.csv")
        owners.update(int(row["controlled"]) for row in positions)
        victim = plateau(positions, 202, tick(inner) - 4, tick(inner) + 4)
        assert math.dist(point(inner), victim) > 2.1, "The body must escape the inner disk"
        vitals = rows(client / "support-vitals.csv")
        final_hp.append([int(r["hp"]) for r in vitals if r["actor"] == "202"][-1])
        art = (client / "art-runtime.txt").read_text()
        assert "presentation error=" not in art
        assert re.search(r"spirit likeness vertices=[1-9]\d* tick="+anchor["tick"]+r"\b", art), "Missing captured opponent mesh"
    assert owners == {200, 202} and final_hp[0] == final_hp[1] < 190
    return [
        "Both clients saw the inner disk strike the exposed spirit while Vesper stood outside it.",
        f"The Vessel lane was fixed for {tick(impact)-tick(warning)} ticks. Both seats saw {len(fast_calls)} empowered Step command(s) with a 12-tick warning.",
        f"The two Steps fired {tick(steps[1])-tick(steps[0])} ticks apart. Both seats recorded Vesper at {final_hp[0]} HP."
    ]
