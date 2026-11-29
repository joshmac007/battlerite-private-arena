from pathlib import Path
import subprocess,sys,time,uuid,shutil,collections,json
base=Path(__file__).resolve().parent
native=base.parents[1]/'native-retail'
private=Path('D:/Illaoi Arena/private')
d=Path('D:/Vesper Private Training/verification/arena-native')
n=6 if '--six' in sys.argv else 4
map_guid='0f4882342aed82c4aa7da471c1990591' if '--spirit' in sys.argv else '37bc7bd5353c26b4e93cb844b3c67c12'
spawns={(o['team'],o['member']):o['position'] for o in json.loads(subprocess.check_output([str(base/'ArenaMap.exe'),'D:/Steam/steamapps/common/Battlerite',map_guid])) if o['group']=='SpawnPoint'}
client=d/'observer-client';run=d/(str(n)+'-stock-'+uuid.uuid4().hex[:8]);run.mkdir()
compiler=base.parents[1]/'training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe'
server=run/'server';server.mkdir()
for f in (private/'server').glob('*.dll'):shutil.copy2(f,server/f.name)
host=server/'ArenaProbeHost.exe'
files=[base/'ArenaProbeHost.cs',base/'ArenaBenchSeats.cs',base/'ArenaMergeWorld.cs',base/'ArenaMapSelection.cs',base/'ArenaProbeOwner.cs',base/'ArenaStockChildren.cs',base/'ArenaProbeRound.cs',base.parent/'rules/ArenaHudProjection.cs',base.parent/'rules/ArenaMatch.cs',base.parent/'ArenaFrames.cs',base.parent/'PrivateArenaOpening.cs',*[native/(f+'.cs') for f in ('NativeTrainingFrames','NativeTrainingInput','PrivateInputEdges','NativeVesperPlayers','NativeVesperCombat','NativeVesperSupport','VesperCue')]]
subprocess.run([str(compiler),'/nologo','/optimize+','/r:System.Web.Extensions.dll',*['/r:'+str(server/f) for f in ('MergedShared.dll','MergedUnity.dll','VesperNet.dll')],'/out:'+str(host),*map(str,files)],check=True)
print(run,flush=True)
ref=Path('D:/Steam/steamapps/common/Battlerite/Battlerite/ClientReplays/261124-055058.clientreplay')
games=[]
with (run/'host.txt').open('w') as out, (run/'host.err').open('w') as err:
 h=subprocess.Popen([str(host),str(ref),str(run),str(client/'Battlerite'),str(n),map_guid],cwd=server,stdout=out,stderr=err,creationflags=subprocess.CREATE_NO_WINDOW)
 try:
  for i in range(n):
   dest=run/f'client-{i+1}';dest.mkdir()
   prof=dest/'Battlerite'
   shutil.copytree(client/'Battlerite',prof,ignore=shutil.ignore_patterns('cache','ClientReplays'))
   seatclient=d/'observer-guest-client' if i>=4 else client
   games.append(subprocess.Popen([str(seatclient/'Battlerite.exe'),'-autoConn','-gameIp','127.0.0.1','-gamePort','54371','-wireResultDir',str(dest),'-gamedatapath',str(prof),'-screen-fullscreen','0','-screen-width','640','-screen-height','360','-logFile',str(dest/'client.log'),'-profileTrainingWire','-vesperTrainingProfile','-arenaProof']+(['-arenaCapture'] if i==0 else []),cwd=seatclient,creationflags=subprocess.CREATE_NO_WINDOW))
  while h.poll() is None:
   time.sleep(.15)
   if not (run/'seats.csv').exists():
    if '--wait-for-view' in sys.argv and not all((run/f'client-{j}/client.log').is_file() and 'To: FullscreenGameplay' in (run/f'client-{j}/client.log').read_text(errors='ignore') for j in range(1,n+1)):
     continue
    for i in range(1,n+1):
     p=run/f'client-{i}/native.csv'
     if not p.is_file():continue
     rows={}
     for line in p.read_text().splitlines():
      col=line.split(',')
      if len(col)==8 and col[0].isdigit() and int(col[0])>=300:rows[int(col[2])]=[col[j] for j in (2,4,5,6)]
     if set(rows)=={20,26,32,38}:
      teams={20:(1,0),26:(2,0),32:(2,1),38:(1,1)}
      assert all(int(rows[a][1])==team for a,(team,member) in teams.items())
      if n==6:teams.update({200:(1,2),202:(2,2)})
      lines=[','.join(map(str,(a,t,*spawns[(t,m)]))) for a,(t,m) in teams.items()]
      tmp=run/'seats.tmp';tmp.write_text('\n'.join(lines));tmp.replace(run/'seats.csv');break
  print('host status',h.returncode,flush=True)
 finally:
  for p in [*games,h]:
   if p.poll() is None:p.terminate()
  for p in [*games,h]:p.wait(12)
