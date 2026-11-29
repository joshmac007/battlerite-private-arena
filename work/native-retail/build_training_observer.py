"""Prepare the version-specific observers in the QA client copy."""
from pathlib import Path
import shutil
import subprocess
import sys

root = Path(__file__).resolve().parent
compiler = root.parent / "training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"
stock = root / "client/Battlerite_Data/Managed"
qa = root / "qa-client/Battlerite_Data/Managed"
refs = ["mscorlib","System","System.Core","UnityEngine","MergedUnity","MergedShared"]
probe = root/"TrainingTrace.dll"
subprocess.run([str(compiler), "/nologo", "/noconfig", "/nostdlib", "/target:library", "/out:"+str(probe),
                *["/r:"+str(stock/(name+".dll")) for name in refs],
                str(root/"TrainingTrace.cs"),str(root/"RosterCheck.cs"), str(root/"TrainingWireProfile.cs"),str(root/"VesperOffenseInput.cs"),
                str(root/"VesperSupportInput.cs"),str(root/"VesperRiteInput.cs"),str(root/"VesperCue.cs"),str(root/"PrivateInputEdges.cs"),
                str(root/"VesperRig.cs"),str(root/"VesperCostumeLight.cs"),str(root/"VesperCastFx.cs"),str(root/"VesperPresentation.cs"),str(root/"VesperArenaFx.cs"),str(root/"VesperPortrait.cs"),
                *[str(f) for f in sorted(root.glob("Illaoi*.cs")) if not f.name.startswith("IllaoiMetadata") and "Regression" not in f.name]], check=True)
patcher = root/"ObserveTraining.exe"
subprocess.run([str(compiler), "/nologo", "/out:"+str(patcher), "/r:"+str(root/"Mono.Cecil.dll"),
                str(root/"ObserveTraining.cs")],check=True)
patched = root/"MergedUnity.trace.dll"
subprocess.run([str(patcher), str(stock/"MergedUnity.dll"), str(probe), str(patched)],check=True)
if "--stage" not in sys.argv[1:]:
    shutil.copyfile(patched,qa/"MergedUnity.dll")
    shutil.copyfile(probe,qa/probe.name)
