"""Build the native Vesper Collection preview into an independent Steam client copy."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from native_mod import ROOT, check_reference, setup


def build_data(stage):
    framework = Path(os.environ["SystemRoot"]) / "Microsoft.NET"
    compiler = next((p for p in (framework / "Framework64/v4.0.30319/csc.exe",
                                 framework / "Framework/v4.0.30319/csc.exe") if p.is_file()), None)
    if compiler is None:
        raise OSError("Windows .NET Framework 4.x C# compiler is required.")
    with tempfile.TemporaryDirectory(dir=ROOT) as scratch:
        tool = Path(scratch) / "BuildVesper.exe"
        subprocess.run([str(compiler), "/nologo", "/optimize+", "/out:" + str(tool), str(ROOT / "BuildVesper.cs"), str(ROOT / "VesperMovement.cs")],
                       check=True)
        subprocess.run([str(tool), str(stage)], check=True)
        built = tool.parent / "Vesper native data"
        for relative in ("Battlerite/Gameplay.go.bin", "Battlerite/Localization/English.ini"):
            shutil.copyfile(built / relative, stage / relative)
        private = stage / "VesperPrivate"
        shutil.copytree(stage / "Battlerite", private)
        shutil.copyfile(built / "Battlerite/NetworkStructure.bin", private / "NetworkStructure.bin")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("steam_install", type=Path)
    args = parser.parse_args()
    try:
        stock = args.steam_install.resolve(strict=True)
        if ROOT.is_relative_to(stock) or stock.is_relative_to(ROOT):
            raise ValueError("Extract the kit outside the Battlerite installation.")
        check_reference(stock)
        setup(stock, build_data)
    except (OSError, ValueError, subprocess.CalledProcessError) as exc:
        parser.exit(1, str(exc) + "\n")
