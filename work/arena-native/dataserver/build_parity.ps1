# Builds bin/SpawnParity.exe (Parity/SpawnParity.cs): offline spawn-entry parity of DataHost.Sim against retail spawns.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_parity.ps1 [-Run] [-RunArgs '--replay <file>'] [-Game D:\Steam\steamapps\common\Battlerite]
# Requires the Sim stream libraries in bin/ (build_sim.ps1 and the libraries it needs). See specs/spawn-parity.md.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$RunArgs='')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$libs=@('Data','Net','Runtime','Components','Cast','Strikes','Effects','Rites','Movement','Vitals','Kits','Sim') | ForEach-Object { "$bin\DataHost.$_.dll" }
foreach($d in $libs){ if(-not (Test-Path $d)){ throw "missing $d (build its stream first)" } }
$kitApi=Get-KitApiRef $here $bin $Game
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$kitApi") + ($libs | ForEach-Object { "-r:$_" })
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
$exe="$bin\SpawnParity.exe"
Invoke-AtomicCsc $csc $exe (@($common) + '-target:exe' + $refs + (Join-Path $here 'Parity/SpawnParity.cs'))
Write-Host "built $exe"
if($Run){ & $exe $RunArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
