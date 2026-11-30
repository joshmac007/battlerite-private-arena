# Builds the Thorn kit (Kits/Thorn scripts against the shared bin/DataHost.KitApi.dll) and the Thorn kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_thorn.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--replays 261124-055058']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Thorn kit gate.json.
# Outputs are compiled to temp names and moved into place (a locked target is renamed aside); see build_common.ps1.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Thorn'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
