import json
import math
import sqlite3


def resolve_ability(output, filename="TrainingStrike.json", fields=("Damage", "Range", "Speed")):
    config = json.loads((output / filename).read_text(encoding="utf-8-sig"))
    name, ability_id, overrides = (config[k] for k in ("name", "abilityObjectId", "overrides"))
    if not isinstance(name, str) or not name.strip() or len(name) > 45 or not name.isprintable():
        raise ValueError("Specify a printable ability name of 1 to 45 characters")
    if type(ability_id) is not int or not isinstance(overrides, dict) or set(overrides).difference(fields):
        raise ValueError(f"Use an integer abilityObjectId and overrides from {', '.join(fields)}")
    db = sqlite3.connect((output / "Battlerite-gameplay.sqlite").resolve().as_uri()+"?mode=ro",uri=True)
    try:
        cast = db.execute("SELECT value FROM constants WHERE object_id=? AND name='CastObject' AND type='GameObjectTypeId'", (ability_id,)).fetchone()
        if not cast:
            raise ValueError(f"Ability {ability_id} has no direct CastObject reference")
        projectile = int(cast[0])
        values = dict(db.execute("SELECT name,value FROM constants WHERE object_id=? AND type='Float'",(projectile,)))
    finally:
        db.close()
    result = {"Name":name, "AbilityId":ability_id, "ProjectileId":projectile}
    for key in fields:
        if key not in values:
            raise ValueError(f"Projectile {projectile} lacks a direct {key} constant")
        v = overrides.get(key, float(values[key]))
        if type(v) not in (int,float) or not math.isfinite(v) or not 0 < v <= 100000:
            raise ValueError(f"{key} must be a finite positive number up to 100000")
        result[key] = v
    return result
