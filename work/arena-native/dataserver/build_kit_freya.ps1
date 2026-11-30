# Builds the Freya kit (Kits/Freya scripts against the shared bin/DataHost.KitApi.dll) and the Freya kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_freya.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Freya kit gate.json.
# Freya's retail folder is Characters\Ravener (champion type Ravener).
# Outputs are compiled to temp names and moved into place (a locked target is renamed aside); see build_common.ps1.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Freya'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
