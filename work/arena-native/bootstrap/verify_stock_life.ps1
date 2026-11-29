param([string]$Install='D:/Steam/steamapps/common/Battlerite',[string]$Evidence='D:/Vesper Private Training/verification/arena-native/death-study')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
$arena=Split-Path $here
$work=Split-Path $arena
$native=Join-Path $work 'native-retail'
$compiler=Join-Path $work 'training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe'
New-Item -Type Directory -Force -Path $Evidence|Out-Null
foreach($name in @('MergedShared.dll','MergedUnity.dll','UnityEngine.dll')){Copy-Item (Join-Path "$Install/Battlerite_Data/Managed" $name) (Join-Path $Evidence $name) -Force}
$refs=@("/r:$Evidence/MergedShared.dll","/r:$Evidence/MergedUnity.dll","/r:System.Web.Extensions.dll")
$registry="$Install/Battlerite/NetworkStructure.bin"
$source="$Install/Battlerite/ClientReplays/261124-055058.clientreplay"
& $compiler /nologo @refs "/out:$Evidence/DeathStudy.exe" "$here/ArenaDeathStudy.cs" "$arena/combat/NativeArenaSchemas.cs"
if($LASTEXITCODE){throw 'Death study compile failed'}
& "$Evidence/DeathStudy.exe" $registry $source 1>"$Evidence/events.tsv" 2>"$Evidence/diagnostic.txt"
if($LASTEXITCODE){throw 'Stock recording scan failed'}
$files=@('NativeTrainingFrames','NativeTrainingInput','PrivateInputEdges','NativeVesperPlayers','NativeVesperCombat','NativeVesperSupport','VesperCue')|ForEach-Object {Join-Path $native "$_.cs"}
$net=Join-Path $native '../training-lab/skynet/Battlerite Server Emulator/bin/Debug/[SKYNET] Battlerite Server Emulator.exe'
& $compiler /nologo @refs "/r:$net" /main:ArenaStockLifeRegression "/out:$Evidence/LifeRegression.exe" @files "$arena/ArenaFrames.cs" "$arena/combat/NativeArenaSchemas.cs" "$here/ArenaDeathStudy.cs" "$here/ArenaStockLife.cs" "$here/ArenaStockLifeRegression.cs"
if($LASTEXITCODE){throw 'Life wire test compile failed'}
& "$Evidence/LifeRegression.exe" $registry "$Evidence/events.tsv"
if($LASTEXITCODE){throw 'Life wire verification failed'}
