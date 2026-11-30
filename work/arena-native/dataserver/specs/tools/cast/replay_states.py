"""Forward-filled per-tick champion state from a v410 original replay, plus attributed releases.

Reuses combat/cast_trace.py (replay framing + the shipped-client field reader). The reader emits only the
fields that changed in each world snapshot, so this module carries each field forward per champion entity.
Python: work/team-arena/editor/.venv/Scripts/python.exe -I
"""
import json
import sys
from pathlib import Path

ARENA = Path(__file__).resolve().parents[4]
REPO = ARENA.parent.parent
sys.path.insert(0, str(ARENA / "combat"))
from cast_trace import trace  # noqa: E402
from replay_world import stock_types  # noqa: E402

GAME = Path(r"D:\Steam\steamapps\common\Battlerite")
REGISTRY = GAME / "Battlerite" / "NetworkStructure.bin"
READER = REPO / "work" / "training-lab" / "skynet" / "Battlerite Server Emulator" / "bin" / "Debug" / "GraspCastTrace.exe"
REPLAYS = GAME / "Battlerite" / "ClientReplays"
RELEASES = REPO / "outputs" / "Battlerite - v410 attributed original releases.json"

FIELDS = ("IsCasting", "IsPostCasting", "CastingAbilityType", "CastingAbilityIsCasting", "CastingAbilityIsPostCasting",
          "CastingAbilityCastTime", "CastingAbilityPostCastTime", "AbilityCastCount", "Energy", "x", "y",
          "MovementSpeed", "IsMovementImpaired", "IsMovementControlled", "IsTravelling", "Velocity",
          "InputDirection", "AimDirection", "Health", "Shield", "IsDead", "IsImmaterial", "IsUnHitable")


def load_releases():
    return json.loads(RELEASES.read_text(encoding="utf-8"))["recordings"]


def timelines(recording, kinds):
    """-> (types, {(entity,gen): {tick: {field: str}}} forward-filled, {tick: worldMillis})."""
    types = stock_types(REGISTRY)
    hist = trace(REPLAYS / recording, REGISTRY, READER, [], list(kinds), full_history_types=list(kinds))
    per = {}
    ms = {}
    for s in hist["samples"]:
        per.setdefault((s["actor"], s["generation"]), {})[s["tick"]] = s["fields"]
        ms[s["tick"]] = s["worldMillis"]
    out = {}
    for key, deltas in per.items():
        state, rows = {}, {}
        ticks = sorted(deltas)
        for t in range(ticks[0], ticks[-1] + 1):
            if t in deltas:
                state.update(deltas[t])
                rows[t] = (dict(state), True)
            else:
                rows[t] = (dict(state), False)
        out[key] = rows
    return types, out, ms
