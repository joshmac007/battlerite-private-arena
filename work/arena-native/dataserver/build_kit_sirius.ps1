# Builds the Sirius kit (Kits/Sirius scripts against the shared bin/DataHost.KitApi.dll) and the Sirius kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_sirius.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=0']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Sirius kit gate.json.
# Outputs are compiled to temp names and moved into place (a locked target is renamed aside); see build_common.ps1.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Sirius'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
