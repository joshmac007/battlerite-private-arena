from pathlib import Path
import os
import shutil
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parent
service = root.parent / 'training-lab/skynet/Battlerite Server Emulator/bin/Debug'
compiler = root.parent / 'training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe'
kit = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else root.parents[1] / 'outputs/Vesper.json'
with tempfile.TemporaryDirectory(dir=root) as directory:
    dest = Path(directory)
    emulator = '[SKYNET] Battlerite Server Emulator.exe'
    for source in [*service.glob('*.dll'), service / emulator]:
        try:
            os.link(source, dest / source.name)
        except OSError:
            shutil.copy2(source, dest / source.name)
    out = dest / 'VesperCombatRegression.exe'
    refs = [dest / name for name in [emulator, 'MergedUnity.dll', 'MergedShared.dll']]
    sources = ['VesperCombatRegression.cs', 'VesperSupportRegression.cs', 'NativeVesperCombat.cs',
               'NativeVesperPlayers.cs', 'NativeVesperSupport.cs', 'NativeVesperDuel.cs', 'NativeIllaoiCombat.cs', 'VesperOffenseInput.cs', 'IllaoiKitInput.cs', 'IllaoiKitInputRegression.cs',
               'NativeTrainingInput.cs', 'NativeTrainingFrames.cs', 'VesperCue.cs', 'PrivateInputEdges.cs', 'PrivateInputRegression.cs', 'VesperSupportInput.cs', 'NativeSparringDummy.cs',
               'VesperRiteInput.cs', 'VesperRiteRegression.cs', 'NativeIllaoiKit.cs', 'IllaoiKitRegression.cs',
               'IllaoiStepMotion.cs', 'IllaoiStepMotionRegression.cs']
    subprocess.run([str(compiler), '/nologo', '/optimize+', '/r:System.Web.Extensions.dll',
                    *['/r:' + str(ref) for ref in refs], '/out:' + str(out),
                    *[str(root / name) for name in sources]], check=True)
    maps=Path(sys.argv[2]).resolve() if len(sys.argv)>2 else root / 'client/Battlerite/Maps'
    subprocess.run([str(out), str(kit), str(maps)], check=True, cwd=dest)
