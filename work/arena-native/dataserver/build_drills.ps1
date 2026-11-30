# Builds the isolated per-ability drill system: bin/DataHost.Drills.dll (Drills/Matrix.cs: scenario matrix + data-derived expectations)
# and bin/DrillRunner.exe (Drills/DrillRunner.cs: runs each scenario in a fresh MatchSim, compares, decodes snapshots, writes reports).
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_drills.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-RunArgs '--champions Ashka,Lucie']
# Needs bin/DataHost.{Data,Net,Runtime,Components,Cast,Strikes,Effects,Rites,Movement,Vitals,Kits,KitApi,Sim}.dll (other streams' builds).
# Kits are not referenced at build time: MatchSim installs every bin/DataHost.Kits.<Champion>.dll present when DrillRunner starts.
# -Run writes outputs/Data host - drills.json, outputs/Data host - drills.md and outputs/Data host - live drill plan.json.
# Outputs are compiled to temp names and moved into place (build_common.ps1 Invoke-AtomicCsc).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$RunArgs='')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$libs=@('Data','Net','Runtime','Components','Cast','Strikes','Effects','Rites','Movement','Vitals','Kits','KitApi','Sim') | ForEach-Object { "$bin\DataHost.$_.dll" }
foreach($d in $libs){ if(-not (Test-Path $d)){ throw "missing $d (build its stream first)" } }
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll") + ($libs | ForEach-Object { "-r:$_" })
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
$lib="$bin\DataHost.Drills.dll"
Invoke-AtomicCsc $csc $lib (@($common) + '-target:library' + $refs + (Join-Path $here 'Drills/Matrix.cs'))
Invoke-AtomicCsc $csc "$bin\DrillRunner.exe" (@($common) + '-target:exe' + $refs + "-r:$lib" + '-r:System.Web.Extensions.dll' + (Join-Path $here 'Drills/DrillRunner.cs'))
Write-Host "built $lib and $bin\DrillRunner.exe"
if($Run){ & "$bin\DrillRunner.exe" $Game $RunArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
