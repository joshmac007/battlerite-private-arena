"""Build a modded player from an owned Steam installation. Run from the extracted kit."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from retail_build import TARGET, apply_edits, check_steam_install

ROOT=Path(__file__).resolve().parent
HASHES={
    "Battlerite/Gameplay.go.bin":"64d3150bb4f00cfcc8315d50c4870af68866ce96e9c36aaf3d8fa0ca8c0d4787",
    "bundles/metadata":"b52b1f00abc9dd4b04e6ce135a895a19bc56e71eae2bc2dc6875c288742af70e",
    "Battlerite_Data/Managed/UnityEngine.dll":"96036e8657fa103125b02e3462d4a1834ef582c31474203286d4687671e023d6",
    "Battlerite.exe":"7136e08f461b847e471fa5a20cacdca8d1a7bf0e1290acff78d08e1a6cace6b3",
    "Battlerite_Data/Managed/MergedUnity.dll":"d71653f7f51426447d1906cdf860acac1a9558b96e57a2aa76732c2b48e35a29",
    "Battlerite_Data/globalgamemanagers":"128e91b3555654fc16c4a5e951417b28bc43afad90215ea70274b0ee82f5b9d9",
    "Battlerite_Data/globalgamemanagers.assets":"d645e21147d5df3331b96ac509d946be6357018f1ead540f40346ba34633ca1f",
    "Battlerite_Data/level0":"6fe5aed5d7780c8b493221a71378c24f78ab4879ad73d4757abe19707517c8bc",
}

def verify_stock(source):
    for filename,expected in HASHES.items():
        with (source/filename).open("rb") as f:
            actual=hashlib.file_digest(f,"sha256").hexdigest()
        if actual!=expected:
            raise ValueError("Unsupported game build or modified source: "+filename)


def install(source):
    source=source.resolve()
    target=ROOT/"client"
    if source==ROOT or ROOT.is_relative_to(source) or source.is_relative_to(ROOT):
        raise ValueError("Extract the mod outside the Steam installation and select the original game folder")
    check_steam_install(source)
    print(f"Steam public build {TARGET['build']} / depot {TARGET['depot']} / manifest {TARGET['manifest']}", flush=True)
    if target.exists():
        if (target/"arena-installed.json").exists():
            marker=json.loads((target/"arena-installed.json").read_text(encoding="utf-8"))
            if marker.get("protocol")!=3 or marker.get("target")!=TARGET:
                raise ValueError("This folder contains an earlier client. Extract the new kit in a fresh folder.")
            print("The separate client is already installed in this kit.")
            return
        raise FileExistsError("The client directory already exists. Extract the kit to a fresh folder.")
    verify_stock(source)
    print("Creating the separate player copy. This can take several minutes.",flush=True)
    with tempfile.TemporaryDirectory(dir=ROOT) as tmp:
        stage=Path(tmp)
        copy=stage/"client"
        copy.mkdir()
        for folder in ("Battlerite","Battlerite_Data","bundles"):
            shutil.copytree(source/folder,copy/folder,ignore=shutil.ignore_patterns("ClientReplays","output_log.txt","*.log"))
        shutil.copy2(source/"Battlerite.exe",copy/"Battlerite.exe")
        verify_stock(copy)
        settings=(source/"ip.sjson").read_text(encoding="utf-8-sig")
        settings=re.sub(r'((?:https?|wss?|xmpp)://)[^/"\s]+',r'\g<1>127.0.0.1:25490',settings)
        (copy/"ip.sjson").write_text(settings,encoding="utf-8")
        (copy/"steam_appid.txt").write_text("504370\n",encoding="ascii")
        for script in ("prepare_scene.py","map_assets.py","retail-roster.json"):
            shutil.copy2(ROOT/script,stage/script)
        subprocess.run([sys.executable,str(stage/"prepare_scene.py")],check=True,cwd=stage)
        shutil.copy2(ROOT/"mod/OfflineTraining.dll",copy/"Battlerite_Data/Managed/OfflineTraining.dll")
        edits=json.loads((ROOT/"native-edits.json").read_text(encoding="utf-8"))
        apply_edits(copy,edits)
        check_steam_install(source)
        (copy/"arena-installed.json").write_text(json.dumps({"protocol":3,"steam_app":504370,"target":TARGET,
                                                             "source":str(source)}),encoding="utf-8")
        copy.rename(target)
    print("Ready. Use Host Room or Join Room from this folder.")

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--source",type=Path)
    args=parser.parse_args()
    source=args.source or Path(input("Path to Steam's Battlerite folder: ").strip().strip('"'))
    install(source)
