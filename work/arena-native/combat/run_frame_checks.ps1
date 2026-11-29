param([string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$arena=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$native=(Resolve-Path (Join-Path $arena '../native-retail')).Path
$hostLib=(Resolve-Path (Join-Path $native '../training-lab/skynet/Battlerite Server Emulator/bin/Debug')).Path
$compiler=(Resolve-Path (Join-Path $native '../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe')).Path
$sources=@("$arena/ArenaFrames.cs","$PSScriptRoot/NativeArenaSchemas.cs","$PSScriptRoot/ArenaBakkoFrames.cs","$PSScriptRoot/ArenaThornFrames.cs","$PSScriptRoot/ArenaStockFrames.cs","$PSScriptRoot/StockFrameChecks.cs")
foreach($name in 'NativeVesperPlayers','NativeTrainingInput','NativeTrainingFrames','PrivateInputEdges','VesperCue','NativeVesperCombat','NativeVesperSupport'){$sources+=Join-Path $native "$name.cs"}
$exe=Join-Path $hostLib 'StockFrameChecks.exe'
$sources+=Join-Path $arena 'bootstrap/ArenaStockLife.cs'
& $compiler /nologo /optimize+ "/out:$exe" '/r:System.Web.Extensions.dll' "/r:$hostLib/MergedShared.dll" "/r:$hostLib/MergedUnity.dll" "/r:$hostLib/[SKYNET] Battlerite Server Emulator.exe" @sources
if($LASTEXITCODE){throw 'Stock frame checks failed to compile.'}
& $exe $Game
if($LASTEXITCODE){throw 'Stock frame checks failed.'}
