import argparse
import json
from pathlib import Path
from tempfile import NamedTemporaryFile
from zipfile import ZipFile, ZIP_DEFLATED

from install import ROOT, verify_stock
from retail_build import TARGET, check_steam_install, collect_edits


def pack(destination):
    client = ROOT / "client"
    marker = json.loads((client / "arena-installed.json").read_text(encoding="utf-8"))
    if marker.get("target") != TARGET or marker.get("protocol") != 3:
        raise ValueError("Run Setup in a fresh copy of this kit before packaging.")
    stock = Path(marker["source"]).resolve()
    check_steam_install(stock)
    verify_stock(stock)
    destination = destination.resolve()
    if destination.suffix.lower() != ".zip" or destination.is_relative_to(stock) or destination.is_relative_to(client):
        raise ValueError("Choose a ZIP destination outside the Steam installation and copied client.")
    assembly = "mod/OfflineTraining.dll"
    if (ROOT / assembly).read_bytes() != (client / "Battlerite_Data/Managed/OfflineTraining.dll").read_bytes():
        raise ValueError("Rebuild Client.ps1 must install the same assembly that will ship.")
    files = ["Setup.cmd", "Host Room.cmd", "Join Room.cmd", "Pack Mod.cmd", "setup_env.cmd",
             "START HERE.md", "Rebuild Client.ps1", "install.py", "room.py", "pack_mod.py", "retail_build.py",
             "requirements.txt", "build-target.json", "offline_trial.py", "map_assets.py", "prepare_scene.py",
             "Vesper.json","retail-roster.json","Practice with Bots.cmd","practice.py", assembly]
    files.extend("multiplayer/" + name for name in ("host.py", "join.py", "match.py", "roster.py","bots.py"))
    files.extend(p.relative_to(ROOT).as_posix() for p in sorted((ROOT / "source").glob("*.cs")))
    edits = collect_edits(stock, client)
    destination.parent.mkdir(parents=True, exist_ok=True)
    with NamedTemporaryFile(dir=destination.parent, delete=False) as handle:
        temporary = Path(handle.name)
    try:
        with ZipFile(temporary, "w", compression=ZIP_DEFLATED) as archive:
            for name in files:
                archive.write(ROOT / name, name)
            archive.writestr("native-edits.json", json.dumps(edits, separators=(",", ":")))
        with ZipFile(temporary) as archive:
            if archive.testzip():
                raise ValueError("ZIP verification failed.")
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)
    print(f"Packaged Steam build {TARGET['build']} with {len(edits)} native game data edits: {destination}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("destination", nargs="?", type=Path,
                        default=ROOT / f"Private Arena - {TARGET['build']}.zip")
    pack(parser.parse_args().destination)
