# Builds the Raigon kit (Kits/Raigon scripts against the shared bin/DataHost.KitApi.dll) and its replay gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_raigon.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=0'] [-Dev]
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll; builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Raigon kit gate.json.
# KitApi is never compiled into the kit (MatchSim only installs kits that reference DataHost.KitApi). Outputs are compiled to temp names
# and moved into place; a locked target is renamed to *.old-<stamp> and cleaned on the next build (build_common.ps1).
# -Dev compiles the kit sources into bin/RaigonGateDev.exe only (quick iteration; still against DataHost.KitApi.dll).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='', [switch]$Dev)
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
if($Dev){
  $csc=Get-Csc $here
  $managed=Join-Path $Game 'Battlerite_Data\Managed'
  $bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
  $libs=@('Data','Net','Components','Strikes','Movement') | ForEach-Object { "$bin\DataHost.$_.dll" }
  foreach($d in $libs){ if(-not (Test-Path $d)){ throw "missing $d (build its stream first)" } }
  $kitApi=Get-KitApiRef $here $bin $Game
  $refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$kitApi") + ($libs | ForEach-Object { "-r:$_" })
  $common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
  $src=@(Get-ChildItem (Join-Path $here 'Kits/Raigon') -Filter *.cs | ForEach-Object { $_.FullName })   # kit + RaigonGate.cs
  Invoke-AtomicCsc $csc "$bin\RaigonGateDev.exe" (@($common) + '-target:exe' + $refs + '-r:System.Web.Extensions.dll' + $src)
  Write-Host "built $bin\RaigonGateDev.exe"
  if($Run){ & "$bin\RaigonGateDev.exe" $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
  exit 0
}
$exe=Build-Kit $here $Game 'Raigon'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
