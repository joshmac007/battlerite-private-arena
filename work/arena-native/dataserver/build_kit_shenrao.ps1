# Builds the ShenRao kit (Kits/ShenRao scripts against the shared bin/DataHost.KitApi.dll) and the ShenRao kit gate into dataserver/bin.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_shenrao.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-GateArgs '--max 6 --variant X=1']
# Needs bin/DataHost.{Data,Net,Components,Strikes,Movement}.dll (their stream builds); builds bin/DataHost.KitApi.dll when missing or stale.
# -Run writes outputs/Data host - ShenRao kit gate.json (v409 recordings decoded with dataserver/data/v409; Shen Rao has no v410 replays).
# Shen Rao's retail folder is Characters\DragonLord (champion type DragonLord 2139904082 = roster ledger Shen Rao id).
# KitApi is never compiled into the kit. Outputs are compiled to temp names and moved into place (build_common.ps1).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$GateArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$exe=Build-Kit $PSScriptRoot $Game 'ShenRao'
if($Run){ & $exe $Game $GateArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
