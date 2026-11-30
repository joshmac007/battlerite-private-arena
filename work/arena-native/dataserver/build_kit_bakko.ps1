# Builds the Bakko kit (Kits/Bakko scripts against the shared bin/DataHost.KitApi.dll) and the Bakko kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_bakko.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Bakko kit gate.json.
# Bakko's retail folder is Characters\Vanguard (champion type Vanguard 1422481252 = roster ledger Bakko id). No v410 replay has Bakko: the gate
# decodes the v409 replays with dataserver/data/v409 (gameplay identical to v410; outputs/Data host - v409 round trip.json).
# KitApi is never compiled into the kit (MatchSim only installs kits that reference DataHost.KitApi). Outputs are compiled to temp names
# and moved into place; a locked target is renamed to *.old-<stamp> and cleaned on the next build (build_common.ps1).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Bakko'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
