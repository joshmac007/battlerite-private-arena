import base64
import hashlib
import json
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parent
TARGET = json.loads((ROOT / "build-target.json").read_text(encoding="utf-8"))


def check_steam_install(source):
    manifest = source.parent.parent / ("appmanifest_" + TARGET["app"] + ".acf")
    if source.parent.name.lower() != "common" or not manifest.is_file():
        raise ValueError("Select the Battlerite folder inside your Steam library's steamapps/common directory.")
    acf = manifest.read_text(encoding="utf-8-sig")

    def field(key, block=acf):
        match = re.search(r'"' + key + r'"\s*"([^"]*)"', block, re.I)
        return match.group(1) if match else ""

    depot = re.search(r'"' + TARGET["depot"] + r'"\s*\{([^{}]*)\}', acf)
    actual = (field("appid"), field("buildid"), field("manifest", depot[1]) if depot else "")
    if (actual != (TARGET["app"], TARGET["build"], TARGET["manifest"])
            or field("installdir").casefold() != source.name.casefold()
            or field("BetaKey").lower() not in ("", "public")):
        raise ValueError(f"Expected public build {TARGET['build']}, depot manifest {TARGET['manifest']}. "
                         f"Steam reports build {actual[1]}, manifest {actual[2]}.")


def editable_files(root):
    for pattern in ("Battlerite/Settings/*.sjson", "Battlerite/Localization/*.ini", "Battlerite/Gameplay.go.bin"):
        for path in sorted(root.glob(pattern)):
            if path.is_file() and path.resolve().is_relative_to(root.resolve()):
                yield path.relative_to(root).as_posix()


def equal_prefix(a, b):
    i = 0
    limit = min(len(a), len(b))
    while i + 4096 <= limit and a[i:i+4096] == b[i:i+4096]:
        i += 4096
    while i < limit and a[i] == b[i]:
        i += 1
    return i


def collect_edits(stock, client):
    edits = {}
    for name in editable_files(stock):
        original = (stock / name).read_bytes()
        changed = (client / name).read_bytes()
        if original == changed:
            continue
        start = equal_prefix(original, changed)
        tail = equal_prefix(original[start:][::-1], changed[start:][::-1])
        edits[name] = dict(base=hashlib.sha256(original).hexdigest(), result=hashlib.sha256(changed).hexdigest(),
                           start=start, remove=len(original)-tail-start,
                           insert=base64.b64encode(changed[start:len(changed)-tail]).decode("ascii"))
    return edits


def apply_edits(client, edits):
    allowed = set(editable_files(client))
    for name, edit in edits.items():
        if name not in allowed:
            raise ValueError(f"Unsupported game data path: {name}")
        path = client / name
        base = path.read_bytes()
        start, remove = edit["start"], edit["remove"]
        if (hashlib.sha256(base).hexdigest() != edit["base"] or type(start) != int or type(remove) != int
                or min(start, remove) < 0 or start + remove > len(base)):
            raise ValueError(f"Game data differs from the package base: {name}")
        result = base[:start] + base64.b64decode(edit["insert"], validate=True) + base[start+remove:]
        if hashlib.sha256(result).hexdigest() != edit["result"]:
            raise ValueError(f"Game data edit failed verification: {name}")
        path.write_bytes(result)
