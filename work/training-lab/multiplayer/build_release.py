"""Stage the redistributable zip. Only our client assembly and mod sources/tools are included."""
import argparse
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

def build(destination, assembly):
    source=Path(__file__).resolve().parent
    lab=source.parent
    destination.parent.mkdir(parents=True,exist_ok=True)
    with ZipFile(destination,"w",compression=ZIP_DEFLATED,compresslevel=8) as z:
        for f in sorted((source/"package").iterdir()):
            if f.is_file():
                z.write(f,f.name)
        for name in ("join.py","host.py","match.py","roster.py","bots.py"):
            z.write(source/name,"multiplayer/"+name)
        for name in ("offline_trial.py","prepare_scene.py","map_assets.py"):
            z.write(lab/name,name)
        for name in ("OfflineTraining.cs","PrivateArena.cs","ArenaSelection.cs","RetailRig.cs","NacreModel.cs","VesperModel.cs","VesperController.cs"):
            z.write(lab/name,"source/"+name)
        z.write(lab.parents[1]/"outputs/Vesper.json","Vesper.json")
        z.write(assembly,"mod/OfflineTraining.dll")
    with ZipFile(destination) as z:
        assert z.testzip() is None

if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("zip",type=Path)
    p.add_argument("--assembly",type=Path,required=True)
    args=p.parse_args()
    build(args.zip,args.assembly)
