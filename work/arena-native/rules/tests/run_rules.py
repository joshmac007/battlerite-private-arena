import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile


def main():
    rules = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description="Verify arena lifecycle against the local retail client.")
    parser.add_argument("--game", type=Path, default=Path("D:/Steam/steamapps/common/Battlerite"))
    parser.add_argument("--cecil", type=Path, default=rules.parents[1] / "native-retail/cecil/lib/net40/Mono.Cecil.dll")
    parser.add_argument("--csc", type=Path, default=Path("C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="arena-rules-") as temp:
        target = Path(temp) / "VerifyArenaRules.exe"
        cecil = Path(shutil.copy2(args.cecil, temp))
        subprocess.run([str(args.csc), "/nologo", "/r:" + str(cecil), "/out:" + str(target),
                        str(rules / "ArenaMatch.cs"), str(rules / "ArenaHudProjection.cs"),
                        str(rules / "tests/VerifyArenaRules.cs"), str(rules / "tests/VerifyArenaHud.cs")], check=True)
        subprocess.run([str(target), str(args.game.resolve())], check=True)


if __name__ == "__main__":
    main()
