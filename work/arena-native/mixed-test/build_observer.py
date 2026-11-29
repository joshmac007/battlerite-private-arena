from pathlib import Path
import os
import shutil
import subprocess
import argparse

BASE = Path(__file__).resolve().parent
WORK = BASE.parents[1]
NATIVE = WORK / "native-retail"
PRIVATE = Path("D:/Illaoi Arena/private/client")
OUTPUT = Path("D:/Vesper Private Training/verification/arena-native/mixed-test")
COMPILER = WORK / "training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"


def link_dir(target, source):
    if not target.exists():
        subprocess.run(["cmd", "/c", "mklink", "/J", str(target), str(source)], stdout=subprocess.DEVNULL, check=True)


def install(destination, trace, ui_observer, source_root):
    destination.mkdir(parents=True, exist_ok=True)
    for source in source_root.iterdir():
        target = destination / source.name
        if source.name == "Battlerite_Data":
            managed = target / "Managed"
            managed.mkdir(parents=True, exist_ok=True)
            for item in source.iterdir():
                other = target / item.name
                if item.name == "Managed":
                    for dep in item.iterdir():
                        if dep.name not in ("TrainingTrace.dll","MergedUnity.dll") and not (managed / dep.name).exists():
                            os.link(dep, managed / dep.name)
                elif item.is_dir():
                    link_dir(other, item)
                elif not other.exists():
                    os.link(item, other)
            shutil.copy2(trace, managed / "TrainingTrace.dll")
            # Replace atomically so an older folder's hardlinked retail DLL is never written.
            temporary = managed / "MergedUnity.observer.new"
            shutil.copy2(ui_observer, temporary)
            os.replace(temporary, managed / "MergedUnity.dll")
        elif source.is_dir():
            link_dir(target, source)
        elif not target.exists():
            shutil.copy2(source, target)


def build(output, source_root):
    output.mkdir(exist_ok=True, parents=True)
    patched = (NATIVE / "TrainingWireProfile.cs").read_text()
    replacements = {
        "public static class TrainingWireProfile": "public static partial class TrainingWireProfile",
        "VesperPresentation.Track(world);": "ObserveMixed(world); VesperPresentation.Track(world);",
        "public static void SimulatedInput(ref ClientInputData input)\n    {":
            "public static void SimulatedInput(ref ClientInputData input)\n    {\n        if (Array.IndexOf(mixedArgs,\"-mixedSeats\")>=0) {MixedInput(ref input); return;}",
    }
    for old, new in replacements.items():
        if patched.count(old) != 1:
            raise ValueError("Unexpected private observer source around " + old)
        patched = patched.replace(old, new)
    profile = output / "TrainingWireProfile.Mixed.cs"
    profile.write_text(patched)
    sources = ["TrainingTrace", "RosterCheck", "VesperOffenseInput", "VesperSupportInput", "VesperRiteInput",
               "VesperCue", "PrivateInputEdges", "VesperRig", "VesperCostumeLight", "VesperCastFx",
               "VesperPresentation", "VesperArenaFx", "VesperPortrait"]
    stock = NATIVE / "client/Battlerite_Data/Managed"
    trace = output / "TrainingTrace.dll"
    subprocess.run([str(COMPILER), "/nologo", "/noconfig", "/nostdlib", "/target:library", "/out:" + str(trace),
                    *["/r:" + str(stock / (x + ".dll")) for x in ("mscorlib", "System", "System.Core", "UnityEngine", "MergedUnity", "MergedShared")],
                    str(profile), str(BASE / "MixedObserver.cs"), str(BASE / "ObserveStockSlots.cs"), str(BASE / "ObserveFireballView.cs"), str(BASE / "MixedNavigation.cs"),
                    *[str(NATIVE / (x + ".cs")) for x in sources], *[str(f) for f in sorted(NATIVE.glob("Illaoi*.cs"))
                    if "Regression" not in f.name and not f.name.startswith("IllaoiMetadata")]], check=True)
    cecil = Path(shutil.copy2(NATIVE / "cecil/lib/net40/Mono.Cecil.dll", output))
    patcher = output / "ObserveTopbar.exe"
    subprocess.run([str(COMPILER), "/nologo", "/r:" + str(cecil), "/out:" + str(patcher),
                    str(BASE / "ObserveTopbar.cs")], check=True)
    ui_observer = output / "MergedUnity.observer.dll"
    subprocess.run([str(patcher), str(source_root / "Battlerite_Data/Managed/MergedUnity.dll"),
                    str(trace), str(ui_observer)], check=True)
    for name in ("owner-client", "guest-client"):
        install(output / name, trace, ui_observer, source_root)
    (output / "source-root.txt").write_text(str(source_root.resolve()))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--observer", type=Path, default=OUTPUT / "observer-v2")
    parser.add_argument("--source", type=Path, default=PRIVATE)
    args = parser.parse_args()
    build(args.observer,args.source)
