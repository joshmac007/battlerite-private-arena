"""Copy the pinned Steam build and package edits to its native data files."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tempfile
import zipfile

from retail_build import ROOT, TARGET, apply_edits, check_steam_install, collect_edits

CLIENT = ROOT / "client"
FILES = ("native_mod.py", "retail_build.py", "hashes.json", "build-target.json", "README.txt")
STOCK_DIRS = ("Battlerite", "Battlerite_Data", "bundles")
STOCK_FILES = ("Battlerite.exe", "ip.sjson", "licenses.txt")


def check_reference(source):
    check_steam_install(source)
    hashes = json.loads((ROOT / "hashes.json").read_text())
    for name, expected in hashes.items():
        with (source / name).open("rb") as src:
            if hashlib.sha256(src.read()).hexdigest() != expected:
                raise ValueError("File differs from the retail reference: " + name)
    if (source / "Battlerite_Data/Managed/OfflineTraining.dll").exists():
        raise ValueError("A previous simulator is installed in this folder.")


def setup(source, prepare=None):
    if CLIENT.exists():
        raise ValueError("A client folder already exists here. Use a fresh kit folder to set up another copy.")
    with tempfile.TemporaryDirectory(dir=ROOT) as temporary:
        stage = Path(temporary) / "client"
        stage.mkdir()
        for folder in STOCK_DIRS:
            shutil.copytree(source / folder, stage / folder,
                            ignore=shutil.ignore_patterns("ClientReplays", "cache", "*.log", "output_log.txt"))
        for name in STOCK_FILES:
            shutil.copyfile(source / name, stage / name)
        (stage / "steam_appid.txt").write_text(TARGET["app"] + "\n", encoding="ascii")
        apply_edits(stage, json.loads((ROOT / "native-edits.json").read_text()))
        if prepare is not None:
            prepare(stage)
        stage.rename(CLIENT)
    print("Run client/Battlerite.exe with Steam open.")


def package(source):
    edits = collect_edits(source, CLIENT)
    archive = ROOT / "Battlerite Native Data Kit.zip"
    with tempfile.TemporaryDirectory(dir=ROOT) as temporary:
        stage = Path(temporary) / archive.name
        with zipfile.ZipFile(stage, "w", zipfile.ZIP_DEFLATED) as out:
            for name in FILES:
                out.write(ROOT / name, name)
            out.writestr("native-edits.json", json.dumps(edits, indent=2))
        stage.replace(archive)
    print(f"Packaged {len(edits)} edited file(s) in {archive.name}.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("setup", "pack"))
    parser.add_argument("steam_install", type=Path)
    args = parser.parse_args()
    source = args.steam_install.resolve(strict=True)
    if ROOT.is_relative_to(source) or source.is_relative_to(ROOT):
        parser.error("Extract the kit outside your Steam install.")
    try:
        check_reference(source)
        if args.command == "setup":
            setup(source)
        else:
            package(source)
    except (OSError, ValueError) as exc:
        parser.exit(1, str(exc) + "\n")
