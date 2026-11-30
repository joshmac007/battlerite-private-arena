"""Shared helpers for the MTA measurement scripts."""
import json
import math
import os
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parent))
from mta_family import family  # noqa: E402
from projectile_family import resolved_states  # noqa: E402

GEOM = HERE.parents[2] / "bin" / "MtaGeom.exe"


def tracks(path, templates=None):
    for line in open(path, encoding="utf-8"):
        d = json.loads(line)
        if templates is None or d["template"] in templates:
            yield d


def pose_index(d):
    """entity key -> {tick: pose list} for characterTrack."""
    out = {}
    for c in d["characterTrack"]:
        out[tuple(c["entity"])] = {"type": c["type"], "Team": c["Team"], "poses": {p[0]: p for p in c["poses"]}}
    return out


def char_radius(objs, cache={}):
    def get(t):
        if t not in cache:
            st = resolved_states(objs, t) if t in objs else {}
            cache[t] = float(st["SpellCollisionRadius"]["default"]) if "SpellCollisionRadius" in st else 0.5
        return cache[t]
    return get


def unit(v):
    n = math.hypot(v[0], v[1])
    return (v[0] / n, v[1] / n) if n > 1e-9 else (1.0, 0.0)


def fmt(x):
    return repr(float(x))


class Geom:
    """Batch the retail geometry queries through MtaGeom.exe."""

    def __init__(self):
        self.q = []

    def cone(self, pos, R, d, ang, c, cr):
        self.q.append(" ".join(["cone", *map(fmt, (pos[0], pos[1], R, d[0], d[1], ang, c[0], c[1], cr))]))
        return len(self.q) - 1

    def thick(self, c, cr, a, b, th, flat):
        self.q.append(" ".join(["thick", *map(fmt, (c[0], c[1], cr, a[0], a[1], b[0], b[1], th)), "1" if flat else "0"]))
        return len(self.q) - 1

    def circle(self, a, ar, b, br):
        self.q.append(" ".join(["circle", *map(fmt, (a[0], a[1], ar, b[0], b[1], br))]))
        return len(self.q) - 1

    def run(self):
        if not self.q:
            return []
        out = subprocess.run([str(GEOM)], input="\n".join(self.q) + "\n", capture_output=True, text=True, check=True).stdout.split()
        assert len(out) == len(self.q), (len(out), len(self.q))
        res = [o == "1" for o in out]
        self.q = []
        return res


def clamp_batch(clg, rows):
    """rows: (sx, sy, tx, ty, radius, maxRange, err, maxErr) -> [(x, y)] via AimAssistance.GetValidPositionAlongLine."""
    if not rows:
        return []
    text = "".join("clamp " + " ".join(map(fmt, r)) + "\n" for r in rows)
    out = subprocess.run([str(GEOM), str(clg)], input=text, capture_output=True, text=True, check=True).stdout.splitlines()
    assert len(out) == len(rows)
    return [tuple(map(float, o.split())) for o in out]


def wall_batch(clg, rows):
    """rows: (sx, sy, ex, ey, r) -> None or (px, py, nx, ny) via SpatialMapCollision.MovingCircleInCollision."""
    if not rows:
        return []
    text = "".join("wall " + " ".join(map(fmt, r)) + "\n" for r in rows)
    out = subprocess.run([str(GEOM), str(clg)], input=text, capture_output=True, text=True, check=True).stdout.splitlines()
    assert len(out) == len(rows)
    return [None if o.strip() == "0" else tuple(map(float, o.split()[1:5])) + (o.split()[5],) for o in out]


def bool_batch(clg, lines):
    """Raw MtaGeom boolean queries (incolm / inside / ...) against a map."""
    if not lines:
        return []
    out = subprocess.run([str(GEOM), str(clg)], input="".join(l + "\n" for l in lines), capture_output=True, text=True, check=True).stdout.split()
    assert len(out) == len(lines)
    return [o == "1" for o in out]
