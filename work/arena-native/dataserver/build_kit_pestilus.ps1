# Builds the Pestilus kit (Kits/Pestilus scripts against the shared bin/DataHost.KitApi.dll) and the Pestilus kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_pestilus.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Pestilus kit gate.json.
# Pestilus's retail folder is Characters\BloodPriest (champion type BloodPriest 1649551456). Evidence: v409 replays only (decoded with
# dataserver/data/v409; gameplay identical to v410, see outputs/Data host - v409 round trip.json).
# Outputs are compiled to temp names and moved into place (a locked target is renamed aside); see build_common.ps1.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Pestilus'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
