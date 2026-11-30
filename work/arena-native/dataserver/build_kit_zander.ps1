# Builds the Zander kit (Kits/Zander scripts against the shared bin/DataHost.KitApi.dll) and the Zander kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_zander.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - Zander kit gate.json.
# Zander's retail folder is Characters\MirrorMage (champion type MirrorMage 1496688063 = roster ledger Zander id).
# KitApi is never compiled into the kit (MatchSim only installs kits that reference DataHost.KitApi). Outputs are compiled to temp names
# and moved into place; a locked target is renamed to *.old-<stamp> and cleaned on the next build (build_common.ps1).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'Zander'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
