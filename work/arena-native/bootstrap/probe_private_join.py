from pathlib import Path
import subprocess,shutil,sys,os,uuid,time
base=Path(__file__).resolve().parent
native=base.parents[1]/'native-retail'
private=Path("D:/Illaoi Arena/private")
install=Path("D:/Steam/steamapps/common/Battlerite")
compiler=base.parents[1]/"training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"
run=base/'runs'/uuid.uuid4().hex[:10]
server=run/'server'
server.mkdir(parents=True)
for f in (private/'server').glob('*.dll'): shutil.copy2(f,server/f.name)
ref=install/'Battlerite/ClientReplays/261124-055058.clientreplay'
host=(native/'TrainingReferenceHost.cs').read_text().replace('67D24BCD6C0558F84C20842FA62E84D89885EC7DFD85B9A3DFA29763DFA79B60','A13C3573A134D19583D517CFCBCFC5707368F337F019887929664B0BB85ECEFB').replace('Port = 54322','Port = 54371').replace('frames.Add(new Frame {Bits=bits, Time=time, Data=data});','frames.Add(new Frame {Bits=bits, Time=time, Data=data});\n                int tick,ms; if(NativeTrainingFrames.TryReadTick(data,out tick,out ms) && tick==300) break;').replace('recorded Training world','recorded PRIVATE four-seat initialization').replace('if (decoded==1 || input.Pressed != 0)','if (decoded<16 || decoded%300==0 || input.Pressed != 0)').replace('total.Elapsed.TotalSeconds < 150','total.Elapsed.TotalSeconds < 65')
(run/'ProbeHost.cs').write_text(host)
out=server/'ArenaProbe.exe'
src=['PrivateRoomStatus','PrivateInputEdges','NativeTrainingInput','NativeTrainingFrames','NativeVesperCombat','NativeVesperPlayers','VesperCue','NativeVesperSupport','NativeSparringDummy','NativeVesperDuel']+[x.stem for x in sorted(native.glob('NativeIllaoi*.cs'))]
subprocess.run([str(compiler),'/nologo','/optimize+','/r:System.Web.Extensions.dll',*['/r:'+str(server/f) for f in ('MergedShared.dll','MergedUnity.dll','VesperNet.dll')],'/out:'+str(out),str(run/'ProbeHost.cs'),*[str(native/(name+'.cs')) for name in src]],check=True)
sys.path.insert(0,str(native))
from check_player_motion import samples,verify
args=[str(out),str(ref),'--check-cast',str(private/'server/Vesper.json'),'--spawn-vesper','0','--maps',str(private/'client/Battlerite/Maps'),'--independent','--duel']
print(run,flush=True)
games=[]
with (run/'host.txt').open('w') as log, (run/'host.err').open('w') as err:
 h=subprocess.Popen(args,cwd=server,stdout=log,stderr=err,creationflags=subprocess.CREATE_NO_WINDOW)
 try:
  for _ in range(60):
   if h.poll() is not None: raise RuntimeError((run/'host.err').read_text())
   if 'Waiting' in (run/'host.txt').read_text(): break
   time.sleep(.2)
  for i in range(2):
   dest=run/f'client-{i+1}';dest.mkdir()
   profile=dest/'Battlerite'; shutil.copytree(private/'client/Battlerite',profile,ignore=shutil.ignore_patterns('cache','ClientReplays'))
   games.append(subprocess.Popen([str(private/'client/Battlerite.exe'),'-autoConn','-gameIp','127.0.0.1','-gamePort','54371','-wireResultDir',str(dest),'-gamedatapath',str(profile),'-screen-fullscreen','0','-screen-width','800','-screen-height','450','-logFile',str(dest/'client.log'),'-profileTrainingWire','-vesperTrainingProfile','-simulateVesperWalk'],cwd=private/'client',creationflags=subprocess.CREATE_NO_WINDOW))
  for _ in range(315):
   if h.poll() is not None: break
   tracks=[samples(run/f'client-{i}') for i in (1,2)]
   if all(tracks) and not (run/'walk-start.txt').exists():
    (run/'walk-start.txt').write_text(str(max(max(t) for t in tracks)+90))
   if (run/'walk-start.txt').exists() and all(t and max(t)>int((run/'walk-start.txt').read_text())+198 for t in tracks):
    results=verify(run); (run/'verified.txt').write_text('\n'.join(results)); print(results,flush=True); break
   time.sleep(.2)
 finally:
  for p in [*games,h]:
   if p.poll() is None: p.terminate()
  for p in [*games,h]: p.wait(12)
