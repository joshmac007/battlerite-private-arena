# Rebuild the v410 projectile track dataset and rule checks.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File run_projectile_tracks.ps1 [-Game D:\Steam\steamapps\common\Battlerite]
param([string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$tools=$PSScriptRoot
$arena=(Resolve-Path "$tools/../../..").Path            # work/arena-native
$repo=(Resolve-Path "$arena/../..").Path
$out="$repo/outputs"
$py="$arena/../team-arena/editor/.venv/Scripts/python.exe"
$csc="$arena/../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"
$managed="$Game\Battlerite_Data\Managed"
$bin="$arena/dataserver/bin"; New-Item -ItemType Directory -Force $bin | Out-Null
$scratch=Join-Path ([IO.Path]::GetTempPath()) 'projectile-tracks'; New-Item -ItemType Directory -Force $scratch | Out-Null
& $csc /nologo /r:System.Web.Extensions.dll "/r:$managed\MergedShared.dll" "/r:$managed\MergedUnity.dll" "$arena/combat/NativeArenaSchemas.cs" "$arena/bootstrap/ArenaDeathStudy.cs" /main:ProjectileTrace "/out:$bin/ProjectileTrace.exe" "$tools/ProjectileTrace.cs"
if($LASTEXITCODE){throw 'ProjectileTrace failed to compile'}
& "$arena/templates/DumpGameplay.exe" $Game "$scratch/gameplay.json"
if($LASTEXITCODE){throw 'DumpGameplay failed'}
& $py -I "$tools/projectile_tracks.py" "$scratch/gameplay.json" "$arena/bootstrap/roster-parity-headers.ndjson" "$out/Battlerite - v410 attributed original releases.json" "$Game\Battlerite\NetworkStructure.bin" "$bin/ProjectileTrace.exe" "$out/Data host - v410 projectile tracks.jsonl" --summary "$out/Data host - v410 projectile tracks summary.json" --clock "$scratch/clock.json"
if($LASTEXITCODE){throw 'track extraction failed'}
foreach($s in 'measure','sim_check','extra'){
    & $py -I "$tools/projectile_$s.py" "$scratch/gameplay.json" "$out/Data host - v410 projectile tracks.jsonl" "$scratch/clock.json" "$scratch/$s.json" | Out-Null
    if($LASTEXITCODE){throw "projectile_$s failed"}
}
& $py -I -c "import json,sys; d=sys.argv[1]; json.dump({'measurements':json.load(open(d+'/measure.json')),'simulation':json.load(open(d+'/sim_check.json')),'secondary':json.load(open(d+'/extra.json'))},open(sys.argv[2],'w'),indent=1)" $scratch "$out/Data host - v410 projectile rule checks.json"
