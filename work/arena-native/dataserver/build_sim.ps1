# Builds the Sim stream (MatchSim: all data-driven components composed into one tick loop) and the end-to-end match gate.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_sim.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite]
# Requires the other streams' libraries in bin/ (Data, Net, Runtime, Components, Cast, Strikes, Effects, Rites, Movement, Vitals, Kits = Ashka)
# and the shared kit contract bin/DataHost.KitApi.dll (built here when missing or stale). At run time MatchSim also installs every
# bin/DataHost.Kits.<Champion>.dll that references DataHost.KitApi.
# Outputs are compiled to temp names and moved into place (a locked target is renamed aside); see build_common.ps1.
# -Run writes outputs/Data host - match gate.json.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$libs=@('Data','Net','Runtime','Components','Cast','Strikes','Effects','Rites','Movement','Vitals','Kits','RetailServer') | ForEach-Object { "$bin\DataHost.$_.dll" }
foreach($d in $libs){ if(-not (Test-Path $d)){ throw "missing $d (build its stream first)" } }
$kitApi=Get-KitApiRef $here $bin $Game
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$kitApi") + ($libs | ForEach-Object { "-r:$_" })
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
$lib="$bin\DataHost.Sim.dll"
Invoke-AtomicCsc $csc $lib (@($common) + '-target:library' + $refs + @((Join-Path $here 'Sim/MatchSim.cs'), (Join-Path $here 'Sim/SimKits.cs'), (Join-Path $here 'Sim/SimGameMode.cs'), (Join-Path $here 'Sim/SimHostApi.cs')))
Invoke-AtomicCsc $csc "$bin\MatchGate.exe" (@($common) + '-target:exe' + $refs + "-r:$lib" + '-r:System.Web.Extensions.dll' + (Join-Path $here 'Sim/Harness/MatchGate.cs') + (Join-Path $here 'Feel/FeelRecords.cs'))
Write-Host "built $lib and $bin\MatchGate.exe"
if($Run){ & "$bin\MatchGate.exe" $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
