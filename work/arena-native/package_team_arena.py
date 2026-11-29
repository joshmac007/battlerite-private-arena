from pathlib import Path
import argparse
import zipfile


def package(base, server, destination, notes):
    root = Path(__file__).resolve().parent
    source_files = ["TeamArena.ps1", "InstallTeamArena.ps1"]
    launchers = {
        "Install Team Arena.cmd": ("InstallTeamArena.ps1", ""),
        "Host 2v2.cmd": ("TeamArena.ps1", "-Mode Host -TeamSize 2"),
        "Host 3v3.cmd": ("TeamArena.ps1", "-Mode Host -TeamSize 3"),
        "Join Team Arena.cmd": ("TeamArena.ps1", "-Mode Join"),
    }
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
        for name in source_files:
            out.write(root / name, name)
        out.write(server, "kit/MixedArenaHost.exe")
        out.writestr("Start here.txt", notes.read_text(encoding="utf-8"))
        for name, (script, args) in launchers.items():
            command = f'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0{script}" {args} %*'
            if args.startswith("-Mode Host"):
                command = (f'if not "%~1"=="" goto withArguments\r\n'
                           f'{command.replace("%*", "-ChooseRoster")}\r\ngoto result\r\n'
                           f':withArguments\r\n{command}\r\n:result')
            out.writestr(name, "@echo off\r\n" + command + "\r\nif errorlevel 1 (\r\n  pause\r\n  exit /b 1\r\n)\r\n")
        for name in ("MixedArenaHost", "PrivateArenaOpening", "GeneratedArenaOpening", "TeamArenaWorld", "ArenaFrames", "ArenaBattleFrames",
                     "TeamArenaDefense", "TeamArenaLeaps", "TeamArenaCharge", "TeamArenaRadiantWave", "TeamArenaHammer", "TeamArenaIntervene", "TeamArenaSunrise", "TeamArenaMirror", "TeamArenaTrickShot", "ArenaDefensePresentation"):
            out.write(root / (name + ".cs"), "Source/" + name + ".cs")
        for folder, names in {
            "combat": ["StockBakkoCombat", "StockBakkoRoom", "NativeArenaSchemas", "ArenaStockFrames",
                       "StockAshkaCombat", "StockThornCombat", "StockThornRules", "StockThornVolley", "ArenaThornFrames",
                       "StockWarShout", "StockBakkoDefense", "ArenaBakkoFrames", "ArenaShoutFrames"],
            "rules": ["ArenaMatch", "ArenaHudProjection"],
            "bootstrap": ["ArenaStockChildren", "ArenaStockLife", "ArenaOwnerKits"],
        }.items():
            for name in names:
                relative = folder + "/" + name + ".cs"
                out.write(root / relative, "Source/" + relative)
        for name in ("NativeTrainingFrames", "NativeTrainingInput", "PrivateInputEdges", "NativeVesperPlayers",
                     "NativeVesperCombat", "NativeVesperSupport", "NativeIllaoiCombat", "NativeIllaoiKit", "VesperCue"):
            out.write(root.parent / "native-retail" / (name + ".cs"), "Source/native-retail/" + name + ".cs")
    with zipfile.ZipFile(destination) as out:
        assert out.testzip() is None


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    for name in ("base", "server", "destination", "notes"):
        p.add_argument(name, type=Path)
    package(**vars(p.parse_args()))
