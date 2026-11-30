# Builds the Ashka kit (Kits/Ashka scripts against the shared bin/DataHost.KitApi.dll) as bin/DataHost.Kits.dll, and the Ashka kit gate.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kits.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite]
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Ashka kit gate.json.
# KitApi (Kits/KitApi.cs) is no longer compiled in here: it lives in DataHost.KitApi.dll (build_kitapi.ps1), shared by every kit DLL and the Sim.
# Outputs are compiled to temp names and moved into place (a locked target is renamed aside); see build_common.ps1.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Ashka' 'DataHost.Kits.dll'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
