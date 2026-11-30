"""Packages the Sim Arena friend kit (data-driven sim host, 1v1/2v2/3v3, all 28 champions).

package_sim_arena.py <base kit zip> <sim host build dir> <destination zip> <notes txt>

The base kit zip is the Team Arena base (Install.ps1, PrivateEndpoints.ps1, kit/, Notices/). The sim host build dir is a
build_data_host.ps1 -SimOutput folder; only MixedArenaHost.exe and the DataHost.*.dll libraries are taken from it (the other
DLLs come from the friend's own private client at install). Nothing of the Team Arena kit or the manual launcher changes.
"""
from pathlib import Path
import argparse
import hashlib
import json
import zipfile


def package(base, server, destination, notes):
    root = Path(__file__).resolve().parent
    launchers = {
        "Install Sim Arena.cmd": ("InstallSimArena.ps1", ""),
        "Host 1v1.cmd": ("SimArena.ps1", "-Mode Host -TeamSize 1"),
        "Host 2v2.cmd": ("SimArena.ps1", "-Mode Host -TeamSize 2"),
        "Host 3v3.cmd": ("SimArena.ps1", "-Mode Host -TeamSize 3"),
        "Join Sim Arena.cmd": ("SimArena.ps1", "-Mode Join"),
    }
    host_files = [server / "MixedArenaHost.exe"] + sorted(server.glob("DataHost.*.dll"))
    if len(host_files) < 40:
        raise ValueError(f"Expected the sim host and its DataHost libraries in {server}, found {len(host_files)} files")
    hashes = {}
    with zipfile.ZipFile(base) as original, zipfile.ZipFile(destination, "w", zipfile.ZIP_DEFLATED) as out:
        for name in original.namelist():
            if name == "Install.ps1":
                installer = original.read(name).decode("utf-8-sig")
                marker = "Write-Output 'To play as a guest, open Join.cmd"
                if marker not in installer:
                    raise ValueError("Unexpected base installer instructions")
                out.writestr(name, installer[:installer.index(marker)])
            elif name.startswith(("kit/", "Notices/")) or name == "PrivateEndpoints.ps1":
                out.writestr(name, original.read(name))
        for name in ("SimArena.ps1", "InstallSimArena.ps1"):
            out.write(root / name, name)
        out.write(root / "friend" / "champion-roster.json", "champion-roster.json")
        out.write(root / "FRIEND-PLAY.md", "FRIEND-PLAY.md")
        for f in host_files:
            data = f.read_bytes()
            hashes[f.name] = hashlib.sha256(data).hexdigest().upper()
            out.writestr("kit-sim/" + f.name, data)
        out.writestr("kit-sim/hashes.json", json.dumps(hashes, indent=1))
        out.writestr("Start here.txt", notes.read_text(encoding="utf-8"))
        for name, (script, args) in launchers.items():
            command = f'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0{script}" {args} %*'
            if args.startswith("-Mode Host"):
                command = (f'if not "%~1"=="" goto withArguments\r\n'
                           f'{command.replace("%*", "-ChooseRoster")}\r\ngoto result\r\n'
                           f':withArguments\r\n{command}\r\n:result')
            out.writestr(name, "@echo off\r\n" + command + "\r\nif errorlevel 1 (\r\n  pause\r\n  exit /b 1\r\n)\r\n")
    with zipfile.ZipFile(destination) as out:
        assert out.testzip() is None
    print(f"{destination}: {len(hashes)} sim host files")


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    for name in ("base", "server", "destination", "notes"):
        p.add_argument(name, type=Path)
    package(**vars(p.parse_args()))
