"""Template and component coverage map for the 28 original champions.

Reads the JSON written by DumpGameplay.exe (retail Gameplay.go.bin) and the two
roster ledgers. For each champion it walks every object reachable from the
Character row (abilities, cast objects, buffs, areas, battlerites) and classifies
each object by the shared templates/components it inherits from.

An object is "template-only" when it declares no synced state of its own and no
gameplay constant that some template ancestor does not already declare. Those
objects should be fully driven by a generic template implementation plus data.
Everything else is the residue that needs per-object code or a new shared rule.

Usage:
  python coverage_map.py <gameplay.json> <outputs dir>
"""
import argparse
import collections
import json
from pathlib import Path

PRESENTATION = {"LocalizationAsset", "EffectAsset", "SpriteAsset", "ModelAsset", "AnimationAsset",
                "MapAsset", "RewardCollection", "Vector4", "VirtualData"}
CONVENTION_CHAMPIONS = 3  # a constant name used by this many champions is shared vocabulary
UPGRADE = 1289093466
PRESENTATION_STATE = ("EffectState", "InitEffectState", "AimPreview", "CameraOffset", "TargetsPlayedEffectOn")
LEDGERS = ["Battlerite roster parity ledger.json", "Battlerite - alternate ability evidence.json"]


def ids_in(value_type, value):
    if value_type == "GameObjectTypeId":
        v = int(value.split()[0]) if value.strip().lstrip("-").split()[0].isdigit() else 0
        return [v] if v else []
    if value_type == "GameValueList":
        parts = value.split("|")
        return [int(parts[i + 1]) for i in range(2, len(parts) - 1, 2)
                if parts[i] == "GameObjectTypeId" and parts[i + 1].lstrip("-").isdigit() and int(parts[i + 1])]
    return []


class Data:
    def __init__(self, path):
        self.rows = {r["Id"]: r for r in json.loads(Path(path).read_text(encoding="utf-8"))["GameObjects"]}
        self._anc = {}

    def name(self, i):
        return self.rows[i]["Name"] if i in self.rows else f"#{i}"

    def is_char(self, i):
        return i in self.rows and self.rows[i]["Path"].startswith("Characters")

    def bases(self, i):
        return [int(b) for b in self.rows[i]["BaseTypes"]] if i in self.rows else []

    def refs(self, i):
        r = self.rows[i]
        out = []
        for c in r["Constants"]:
            out += ids_in(c["ValueType"], c["Value"])
        for co in r["CreateObjects"]:
            if co.get("GameObjectType"):
                out.append(co["GameObjectType"])
        return [x for x in out if x in self.rows]

    def templates(self, i):
        """Direct template parents: climb through Characters-path parents to the first shared rows."""
        out, stack, seen = [], list(self.bases(i)), set()
        while stack:
            b = stack.pop(0)
            if b in seen:
                continue
            seen.add(b)
            if self.is_char(b):
                stack += self.bases(b)
            else:
                out.append(b)
        return out

    def components(self, i):
        """Every shared ancestor (templates and the components they are built from)."""
        if i in self._anc:
            return self._anc[i]
        out, stack = set(), list(self.bases(i))
        while stack:
            b = stack.pop()
            if b in out:
                continue
            if not self.is_char(b):
                out.add(b)
            stack += self.bases(b)
        self._anc[i] = out
        return out

    def template_constant_names(self, i):
        return {c["Name"] for a in self.components(i) if a in self.rows for c in self.rows[a]["Constants"]}

    def template_state_names(self, i):
        return {s["Name"] for a in self.components(i) if a in self.rows for s in self.rows[a]["States"]}


def folder(data, i):
    return "\\".join(data.rows[i]["Path"].split("\\")[:2])


def walk(data, start, stop, home=None):
    """Objects reachable from start inside the champion's own Characters folder.
    References leaving that folder are counted as dependencies, not followed."""
    home = home or folder(data, start)
    kit, shared, seen, stack = set(), collections.Counter(), set(), [start]
    while stack:
        i = stack.pop()
        if i in kit:
            continue
        if not data.is_char(i) or folder(data, i) != home:
            if i not in seen:
                seen.add(i)
                shared[folder(data, i) if data.is_char(i) else data.rows[i]["Path"].split("\\")[0]] += 1
            continue
        if i != start and i in stop:
            continue
        kit.add(i)
        stack += data.refs(i)
        stack += [b for b in data.bases(i) if data.is_char(b)]
    return kit, shared


def classify(data, i):
    r = data.rows[i]
    known = data.template_constant_names(i)
    # Upgrade<Name> constants on a cast object point at the battlerite that changes it.
    hooks = [c for c in r["Constants"] if c["Name"].startswith("Upgrade") and c["ValueType"] == "GameObjectTypeId"
             and c["Name"] not in known]
    rite_hooks = sorted({data.name(x) for c in hooks for x in ids_in(c["ValueType"], c["Value"])})
    hook_names = {c["Name"] for c in hooks}
    novel = sorted(c["Name"] for c in r["Constants"]
                   if c["ValueType"] not in PRESENTATION and c["Name"] not in known and c["Name"] not in hook_names)
    known_states = data.template_state_names(i)
    own_states = sorted(s["Name"] for s in r["States"]
                        if s["Name"] not in known_states and not s["Name"].startswith(PRESENTATION_STATE))
    temps = data.templates(i)
    return {
        "id": i, "name": r["Name"], "path": r["Path"],
        "template": data.name(temps[0]) if temps else None,
        "templates": [data.name(t) for t in temps],
        "components": sorted(data.name(c) for c in data.components(i)),
        "novelConstants": novel, "ownStates": own_states, "riteHooks": rite_hooks,
        "templateOnly": not novel and not own_states,  # refined into "tier" once vocabulary is known
    }


def load_ledgers(outputs):
    champs = {}
    for name in LEDGERS:
        p = Path(outputs) / name
        if not p.exists():
            continue
        kind = "primary" if "parity" in name else "alternate"
        for c in json.loads(p.read_text(encoding="utf-8"))["champions"]:
            entry = champs.setdefault(c["champion"], {"id": c["id"], "abilities": []})
            for a in c["abilities"]:
                entry["abilities"].append({
                    "ability": a["ability"], "id": a["id"], "kind": kind,
                    "reproducedPrivately": a.get("reproducedPrivately", "unverified"),
                    "matchedAgainstRetail": bool(a.get("matchedAgainstRetail")),
                })
    return champs


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("gameplay")
    ap.add_argument("outputs")
    args = ap.parse_args()
    data = Data(args.gameplay)
    ledgers = load_ledgers(args.outputs)
    char_template = 27
    roots = {name: c["id"] for name, c in ledgers.items()}
    stop = {i for i, r in data.rows.items() if char_template in data.components(i) and data.is_char(i)} | set(roots.values())

    # Pass 1: kits and per-object classification.
    objects, kits = {}, {}
    for champ, root in sorted(roots.items()):
        kit, shared = walk(data, root, stop)
        kit.discard(root)
        upgrades = {i for i in kit if UPGRADE in data.components(i)}
        abilities = []
        for a in ledgers[champ]["abilities"]:
            if a["id"] not in data.rows:
                continue
            others = {b["id"] for b in ledgers[champ]["abilities"] if b["id"] != a["id"]}
            sub, _ = walk(data, a["id"], stop | others | upgrades, folder(data, root))
            abilities.append(dict(a, objects=sorted(sub & kit)))
        for i in kit:
            objects.setdefault(i, classify(data, i)).setdefault("champions", []).append(champ)
        kits[champ] = (root, kit, shared, abilities)

    # Pass 2: shared vocabulary = constant names no template declares but many champions use.
    novel = collections.defaultdict(set)
    for o in objects.values():
        for n in o["novelConstants"]:
            novel[n].update(o["champions"])
    vocabulary = {n for n, c in novel.items() if len(c) >= CONVENTION_CHAMPIONS}
    for o in objects.values():
        o["bespokeConstants"] = [n for n in o["novelConstants"] if n not in vocabulary]
        o["tier"] = ("template" if o["templateOnly"] else
                     "vocabulary" if not o["bespokeConstants"] and not o["ownStates"] else "bespoke")
        del o["templateOnly"]

    champions, tested_ids = [], set()
    for champ, (root, kit, shared, abilities) in kits.items():
        tested = {o for a in abilities if a["reproducedPrivately"] != "unverified" for o in a["objects"]}
        tested_ids |= tested
        rows = [dict(objects[i], privateEvidence=i in tested) for i in sorted(kit)]
        champions.append({
            "champion": champ, "id": root, "objects": len(rows),
            **{t: sum(o["tier"] == t for o in rows) for t in TIERS},
            "withPrivateEvidence": len(tested & kit),
            "riteHooks": sum(len(o["riteHooks"]) for o in rows),
            "byTemplate": dict(collections.Counter(o["template"] for o in rows).most_common()),
            "sharedDependencies": dict(shared.most_common()),
            "abilities": abilities, "kit": rows,
        })

    def rollup(key, multi):
        acc = collections.defaultdict(lambda: {"objects": 0, **{t: 0 for t in TIERS}, "withPrivateEvidence": 0, "champions": set()})
        for o in objects.values():
            for k in (o[key] if multi else [o[key]]):
                e = acc[k]
                e["objects"] += 1
                e[o["tier"]] += 1
                e["withPrivateEvidence"] += o["id"] in tested_ids
                e["champions"].update(o["champions"])
        return sorted(({"name": k, **{x: y for x, y in v.items() if x != "champions"}, "champions": len(v["champions"])}
                       for k, v in acc.items()), key=lambda e: -e["objects"])

    novel_counts = collections.Counter({n: sum(n in o["novelConstants"] for o in objects.values()) for n in novel})
    report = {
        "source": "Gameplay.go.bin via DumpGameplay.exe",
        "tiers": {
            "template": "no gameplay constant or synced state beyond what template ancestors declare",
            "vocabulary": f"adds only constant names that {CONVENTION_CHAMPIONS}+ champions use (shared effect vocabulary such as Damage, BuffType, Knockback*)",
            "bespoke": "adds constant names used by fewer champions, or synced state no template declares",
        },
        "totals": {
            "kitObjects": len(objects), **{t: sum(o["tier"] == t for o in objects.values()) for t in TIERS},
            "withPrivateEvidence": len(tested_ids),
            "primaryTemplates": len({o["template"] for o in objects.values()}),
            "components": len({c for o in objects.values() for c in o["components"]}),
            "vocabularyNames": len(vocabulary), "bespokeNames": len(novel) - len(vocabulary),
            "riteHooks": sum(len(o["riteHooks"]) for o in objects.values()),
            "objectsWithRiteHooks": sum(bool(o["riteHooks"]) for o in objects.values()),
        },
        "templates": rollup("template", False),
        "components": rollup("components", True),
        "novelConstants": [{"name": n, "objects": c, "champions": len(novel[n]), "vocabulary": n in vocabulary}
                           for n, c in novel_counts.most_common()],
        "champions": sorted(champions, key=lambda c: c["champion"]),
    }
    out = Path(args.outputs)
    (out / "Battlerite - template coverage map.json").write_text(json.dumps(report, indent=1), encoding="utf-8")
    (out / "Battlerite - template coverage map.md").write_text(markdown(report), encoding="utf-8")
    print(json.dumps(report["totals"]))


TIERS = ("template", "vocabulary", "bespoke")


def pct(a, b):
    return f"{100 * a / b:.0f}%" if b else "-"


def markdown(r):
    t = r["totals"]
    n = t["kitObjects"]
    L = ["# Battlerite template coverage map", "",
         "Generated by `work/arena-native/templates/coverage_map.py` from the retail `Gameplay.go.bin` and the two roster ledgers.", "",
         f"**{n}** objects are reachable from the 28 original champions: abilities, cast objects, buffs, areas and battlerites. "
         f"They inherit from **{t['primaryTemplates']}** direct templates built from **{t['components']}** shared components.", "",
         "| Tier | Meaning | Objects |", "| --- | --- | ---: |"]
    for k, v in r["tiers"].items():
        L.append(f"| {k} | {v} | {t[k]} ({pct(t[k], n)}) |")
    L += ["", f"Constant names no template declares: **{t['vocabularyNames']}** shared vocabulary names and **{t['bespokeNames']}** bespoke names. "
          f"**{t['withPrivateEvidence']}** objects sit under an ability with private evidence today.", "",
          f"**{t['riteHooks']}** rite hooks on **{t['objectsWithRiteHooks']}** objects: an `Upgrade<Name>` constant that points at the battlerite "
          "which changes that object. These are listed per object below and are not counted as bespoke.", "",
          "The tiers are a static estimate. Server code keyed on an object ID is invisible here; replay comparison has to confirm each tier.", "",
          "## Direct templates", "", "| Template | Objects | Template | Vocabulary | Bespoke | Champions | Private evidence |",
          "| --- | ---: | ---: | ---: | ---: | ---: | ---: |"]
    for e in r["templates"]:
        L.append(f"| {e['name']} | {e['objects']} | {e['template']} | {e['vocabulary']} | {e['bespoke']} | {e['champions']} | {e['withPrivateEvidence']} |")
    L += ["", "## Components (every shared ancestor)", "", "| Component | Objects | Champions |", "| --- | ---: | ---: |"]
    for e in r["components"][:60]:
        L.append(f"| {e['name']} | {e['objects']} | {e['champions']} |")
    L += ["", "## Shared effect vocabulary", "", "Constant names no template declares, used by several champions. A common effect rule should read each one.", "",
          "| Constant | Objects | Champions |", "| --- | ---: | ---: |"]
    for e in [e for e in r["novelConstants"] if e["vocabulary"]][:100]:
        L.append(f"| {e['name']} | {e['objects']} | {e['champions']} |")
    L += ["", "## Champions", "", "| Champion | Kit objects | Template | Vocabulary | Bespoke | Private evidence | Top templates |",
          "| --- | ---: | ---: | ---: | ---: | ---: | --- |"]
    for c in sorted(r["champions"], key=lambda c: c["bespoke"] / max(1, c["objects"])):
        top = ", ".join(f"{k} {v}" for k, v in list(c["byTemplate"].items())[:4])
        L.append(f"| {c['champion']} | {c['objects']} | {c['template']} | {c['vocabulary']} | {c['bespoke']} ({pct(c['bespoke'], c['objects'])}) | {c['withPrivateEvidence']} | {top} |")
    order = {"bespoke": 0, "vocabulary": 1, "template": 2}
    for c in r["champions"]:
        L += ["", f"### {c['champion']}", "", "| Object | Template | Tier | Bespoke constants | New synced state | Rite hooks | Private evidence |",
              "| --- | --- | --- | --- | --- | --- | --- |"]
        for o in sorted(c["kit"], key=lambda o: (order[o["tier"]], o["template"] or "", o["name"])):
            bc, st, rh = o["bespokeConstants"], o["ownStates"], o["riteHooks"]
            L.append(f"| {o['name']} | {o['template']} | {o['tier']} | {', '.join(bc[:6])}{' …' if len(bc) > 6 else ''} | "
                     f"{', '.join(st[:4])}{' …' if len(st) > 4 else ''} | {', '.join(rh)} | {'yes' if o['privateEvidence'] else ''} |")
    return "\n".join(L) + "\n"


if __name__ == "__main__":
    main()

