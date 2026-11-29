"""Run the same defender inputs against the old and new host timings."""
from pathlib import Path
import subprocess
import tempfile

here = Path(__file__).resolve().parent
native = here.parents[1] / 'native-retail'
service = native.parent / 'training-lab/skynet/Battlerite Server Emulator/bin/Debug'
compiler = native.parent / 'training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe'
deps = ['NativeVesperPlayers', 'NativeVesperSupport', 'NativeTrainingInput', 'NativeTrainingFrames',
        'NativeVesperCombat', 'VesperCue', 'PrivateInputEdges']
refs = ['[SKYNET] Battlerite Server Emulator.exe','MergedUnity.dll','MergedShared.dll']
with tempfile.TemporaryDirectory(dir=here) as tmp:
    for previous in (True,False):
        src = []
        for file, new, old in [('NativeIllaoiCombat','const int windup=10;', 'const int windup=8;'),
                              ('NativeIllaoiKit','int windup=paid?11:9;', 'int windup=6;')]:
            text = (native/(file+'.cs')).read_text()
            assert text.count(new)==1
            path = Path(tmp)/(file+'.cs')
            path.write_text(text.replace(new,old) if previous else text)
            src.append(path)
        exe = service / ('DodgeWindupBefore.exe' if previous else 'DodgeWindupAfter.exe')
        subprocess.run([compiler,'/nologo','/r:System.Web.Extensions.dll',*['/r:'+str(service/p) for p in refs],
                        '/out:'+str(exe),here/'DodgeTrial.cs',*src,*[native/(f+'.cs') for f in deps]],check=True)
        output = subprocess.check_output([exe],cwd=service,text=True)
        print('Previous timings' if previous else 'Revised timings')
        print('\n'.join(s for s in output.splitlines() if s.startswith('RESULT')))
