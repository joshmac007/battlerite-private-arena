# Builds the Varesh kit (Kits/Varesh scripts against the shared bin/DataHost.KitApi.dll) and the Varesh kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_varesh.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Varesh kit gate.json.
# Varesh's retail folder is Characters\Inhibitor (champion type Inhibitor 369797039 = roster ledger Varesh id). Varesh has no v410 recording: the gate
# decodes the three v409 recordings in Battlerite\Old\409\ClientReplays (provenance unknown) with dataserver/data/v409 (v409 gameplay = v410;
# see Data host - v409 round trip.json).
# KitApi is never compiled into the kit. Outputs are compiled to temp names and moved into place (build_common.ps1).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Varesh'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
