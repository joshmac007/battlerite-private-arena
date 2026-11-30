# Builds the Jamila kit (Kits/Jamila scripts against the shared bin/DataHost.KitApi.dll) and the Jamila kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_jamila.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Jamila kit gate.json.
# Jamila's retail folder is Characters\Stalker (champion type Stalker, ledger 1661996559). Jamila has no v410 replay: the gate decodes the 7 v409 recordings with a Stalker
# (ClientReplays + Old\409\ClientReplays) with the v409 schema in dataserver/data/v409.
# Outputs are compiled to temp names and moved into place (a locked target is renamed aside); see build_common.ps1.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Jamila'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
