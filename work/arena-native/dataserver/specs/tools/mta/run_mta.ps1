# Rebuild the v410 Melee / Throw / AreaObject (+PBAoE, Beam) track dataset and rule checks.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File run_mta.ps1 [-Game D:\Steam\steamapps\common\Battlerite]
param([string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$tools=$PSScriptRoot
$arena=(Resolve-Path "$tools/../../../..").Path            # work/arena-native
$repo=(Resolve-Path "$arena/../..").Path
$out="$repo/outputs"
$py="$arena/../team-arena/editor/.venv/Scripts/python.exe"
$csc="$arena/../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"
$managed="$Game\Battlerite_Data\Managed"
$bin="$arena/dataserver/bin"; New-Item -ItemType Directory -Force $bin | Out-Null
$scratch=Join-Path ([IO.Path]::GetTempPath()) 'mta-tracks'; New-Item -ItemType Directory -Force $scratch | Out-Null
# Shared entry decoder (same source as the projectile tool) and the retail geometry front end.
& $csc /nologo /r:System.Web.Extensions.dll "/r:$managed\MergedShared.dll" "/r:$managed\MergedUnity.dll" "$arena/combat/NativeArenaSchemas.cs" "$arena/bootstrap/ArenaDeathStudy.cs" /main:ProjectileTrace "/out:$bin/ProjectileTrace.exe" "$tools/../ProjectileTrace.cs"
if($LASTEXITCODE){throw 'ProjectileTrace failed to compile'}
& $csc /nologo "/r:$managed\MergedShared.dll" "/out:$bin/MtaGeom.exe" "$tools/MtaGeom.cs"
if($LASTEXITCODE){throw 'MtaGeom failed to compile'}
& "$arena/templates/DumpGameplay.exe" $Game "$scratch/gameplay.json"
if($LASTEXITCODE){throw 'DumpGameplay failed'}
$tracks="$out/Data host - v410 melee throw area tracks.jsonl"
& $py -I "$tools/mta_tracks.py" "$scratch/gameplay.json" "$arena/bootstrap/roster-parity-headers.ndjson" "$out/Battlerite - v410 attributed original releases.json" "$Game\Battlerite\NetworkStructure.bin" "$bin/ProjectileTrace.exe" $tracks --summary "$out/Data host - v410 melee throw area tracks summary.json" --clock "$scratch/clock.json"
if($LASTEXITCODE){throw 'track extraction failed'}
& $py -I "$tools/mta_melee.py" "$scratch/gameplay.json" $tracks "$scratch/clock.json" "$scratch/melee.json" | Out-Null
if($LASTEXITCODE){throw 'mta_melee failed'}
& $py -I "$tools/mta_throw.py" "$scratch/gameplay.json" $tracks "$scratch/clock.json" "$scratch/throw.json" "$out/Battlerite - v410 attributed original releases.json" "$Game\Battlerite\Maps" | Out-Null
if($LASTEXITCODE){throw 'mta_throw failed'}
& $py -I "$tools/mta_area.py" "$scratch/gameplay.json" $tracks "$scratch/clock.json" "$scratch/area.json" | Out-Null
if($LASTEXITCODE){throw 'mta_area failed'}
& $py -I -c "import json,sys; d=sys.argv[1]; json.dump({k:json.load(open(d+'/'+k+'.json')) for k in ('melee','throw','area')},open(sys.argv[2],'w'),indent=1)" $scratch "$out/Data host - v410 melee throw area rule checks.json"
