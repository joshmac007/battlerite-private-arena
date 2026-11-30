# Builds the Oldur kit (Kits/Oldur scripts against the shared bin/DataHost.KitApi.dll) and the Oldur kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_oldur.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Oldur kit gate.json (v409 replays decoded with data/v409).
# Oldur's retail folder is Characters\Herald (champion type Herald, ledger id 1908945514).
# Outputs are compiled to temp names and moved into place (a locked target is renamed aside); see build_common.ps1.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Oldur'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
