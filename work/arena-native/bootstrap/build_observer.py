from pathlib import Path
import subprocess,os,shutil
base=Path(__file__).resolve().parent
native=base.parents[1]/'native-retail'
src=Path('D:/Illaoi Arena/private/client')
import sys
dest=Path('D:/Vesper Private Training/verification/arena-native')/('observer-guest-client' if '--guest' in sys.argv else 'observer-client')
dest.mkdir(parents=True,exist_ok=True)
for f in src.iterdir():
 if f.is_dir() and f.name not in ('Battlerite_Data',):
  if not (dest/f.name).exists():subprocess.run(['cmd','/c','mklink','/J',str(dest/f.name),str(f)],check=True,stdout=subprocess.DEVNULL)
 elif f.is_dir():
  (dest/f.name/'Managed').mkdir(parents=True,exist_ok=True)
  for x in f.iterdir():
   target=dest/f.name/x.name
   if x.name=='Managed':
    for dll in x.iterdir():
     targetDll=target/dll.name
     if not targetDll.exists() and dll.name!='TrainingTrace.dll':os.link(dll,targetDll)
   elif not target.exists():
    if x.is_dir():subprocess.run(['cmd','/c','mklink','/J',str(target),str(x)],check=True,stdout=subprocess.DEVNULL)
    else:os.link(x,target)
 elif not (dest/f.name).exists(): shutil.copy2(f,dest/f.name)
compiler=base.parents[1]/"training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"
code=(native/'TrainingWireProfile.cs').read_text().replace('public static class TrainingWireProfile','public static partial class TrainingWireProfile').replace('VesperPresentation.Track(world);','ObserveArena(world); VesperPresentation.Track(world);').replace('public static void SimulatedInput(ref ClientInputData input)\n    {','public static void SimulatedInput(ref ClientInputData input)\n    {\n        if (Array.IndexOf(Environment.GetCommandLineArgs(),"-arenaProof")>=0) {ArenaInput(ref input);return;}')
profile=dest.parent/'Profile.cs'; profile.write_text(code)
files=['TrainingTrace','RosterCheck','VesperOffenseInput','VesperSupportInput','VesperRiteInput','VesperCue','PrivateInputEdges','VesperRig','VesperCostumeLight','VesperCastFx','VesperPresentation','VesperArenaFx','VesperPortrait']
stock=native/'client/Battlerite_Data/Managed'
subprocess.run([str(compiler),'/nologo','/noconfig','/nostdlib','/target:library','/out:'+str(dest/'Battlerite_Data/Managed/TrainingTrace.dll'),*['/r:'+str(stock/(f+'.dll')) for f in ['mscorlib','System','System.Core','UnityEngine','MergedUnity','MergedShared']],str(profile),str(base/'ArenaObserver.cs'),*[str(native/(f+'.cs')) for f in files],*[str(f) for f in sorted(native.glob('Illaoi*.cs')) if not f.name.startswith('IllaoiMetadata') and 'Regression' not in f.name]],check=True)
