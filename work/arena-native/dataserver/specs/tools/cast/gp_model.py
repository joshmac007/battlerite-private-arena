"""Minimal retail data model for the cast-pipeline specs.

Loads the JSON written by templates/DumpGameplay.exe and resolves inherited
constants/states. Inheritance rule used here (matches coverage_map.py): a row's own
value wins, otherwise the first BaseType (in listed order) that defines it, depth first.
"""
import json
from pathlib import Path

ABILITY = 23
STR_BOOL = {"True": True, "False": False}


class Gp:
    def __init__(self, path):
        d = json.loads(Path(path).read_text(encoding="utf-8"))
        self.rows = {r["Id"]: r for r in d["GameObjects"]}
        self.byname = {}
        for r in d["GameObjects"]:
            self.byname.setdefault(r["Name"], []).append(r["Id"])
        self._const = {}
        self._state = {}
        self._anc = {}
        for i, r in self.rows.items():
            r["_c"] = {c["Name"]: c for c in r["Constants"]}
            r["_s"] = {s["Name"]: s for s in r["States"]}

    def name(self, i):
        return self.rows[i]["Name"] if i in self.rows else "#%s" % i

    def bases(self, i):
        return [int(b) for b in self.rows[i]["BaseTypes"]] if i in self.rows else []

    def is_char(self, i):
        return i in self.rows and self.rows[i]["Path"].startswith("Characters")

    def ancestors(self, i):
        """All ancestors, including Characters-path ones (depth first, no repeats)."""
        if i in self._anc:
            return self._anc[i]
        out, stack = [], list(reversed(self.bases(i)))
        seen = set()
        while stack:
            b = stack.pop()
            if b in seen or b not in self.rows:
                continue
            seen.add(b)
            out.append(b)
            stack += list(reversed(self.bases(b)))
        self._anc[i] = out
        return out

    def template_ancestors(self, i):
        return [a for a in self.ancestors(i) if not self.is_char(a)]

    def const(self, i, name):
        """(value_type, value, definer_id) of the resolved constant, or None."""
        key = (i, name)
        if key in self._const:
            return self._const[key]
        res = None
        for a in [i] + self.ancestors(i):
            c = self.rows[a]["_c"].get(name)
            if c is not None:
                res = (c["ValueType"], c["Value"], a)
                break
        self._const[key] = res
        return res

    def template_const(self, i, name):
        """Resolved constant as seen by the non-Characters ancestors only (the 'template default')."""
        for a in self.template_ancestors(i):
            c = self.rows[a]["_c"].get(name)
            if c is not None:
                return (c["ValueType"], c["Value"], a)
        return None

    def f(self, i, name, default=None):
        c = self.const(i, name)
        if c is None:
            return default
        try:
            return float(c[1])
        except ValueError:
            return STR_BOOL.get(c[1], c[1])

    def is_ability(self, i):
        return self.is_char(i) and ABILITY in self.ancestors(i)

    def state(self, i, name):
        for a in [i] + self.ancestors(i):
            s = self.rows[a]["_s"].get(name)
            if s is not None:
                return s
        return None
