# Builds the Ruh Kaan kit (Kits/RuhKaan scripts against the shared bin/DataHost.KitApi.dll) and the Ruh Kaan kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_ruhkaan.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Ruh Kaan kit gate.json.
# Ruh Kaan's retail folder is Characters\Harbinger (champion type Harbinger 550061327 = roster ledger Ruh Kaan id). Ruh Kaan has no v410
# recording: the gate decodes the v409 recordings (ClientReplays + Old\409\ClientReplays) with the v409 schema in dataserver/data/v409.
# KitApi is never compiled into the kit. Outputs are compiled to temp names and moved into place (build_common.ps1).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'RuhKaan'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
