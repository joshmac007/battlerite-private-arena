# Rebuild the v410 movement track dataset and rule checks.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File run_movement_tracks.ps1 [-Game D:\Steam\steamapps\common\Battlerite]
param([string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$tools=$PSScriptRoot
$arena=(Resolve-Path "$tools/../../../..").Path            # work/arena-native
$repo=(Resolve-Path "$arena/../..").Path
$out="$repo/outputs"
$py="$arena/../team-arena/editor/.venv/Scripts/python.exe"
$csc="$arena/../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"
$managed="$Game\Battlerite_Data\Managed"
$bin="$arena/dataserver/bin"
$scratch=Join-Path ([IO.Path]::GetTempPath()) 'movement-tracks'; New-Item -ItemType Directory -Force $scratch | Out-Null
if(-not (Test-Path "$bin/ProjectileTrace.exe")){ & "$tools/../run_projectile_tracks.ps1" -Game $Game }
& $csc /nologo "/r:$managed\MergedShared.dll" "/r:$managed\MergedUnity.dll" "/out:$bin/SlideCheck.exe" "$tools/SlideCheck.cs"
if($LASTEXITCODE){throw 'SlideCheck failed to compile'}
& "$arena/templates/DumpGameplay.exe" $Game "$scratch/gameplay.json"
if($LASTEXITCODE){throw 'DumpGameplay failed'}
& $py -I "$tools/movement_tracks.py" "$scratch/gameplay.json" "$arena/bootstrap/roster-parity-headers.ndjson" "$out/Battlerite - v410 attributed original releases.json" "$Game\Battlerite\NetworkStructure.bin" "$bin/ProjectileTrace.exe" "$out/Data host - v410 movement tracks.jsonl" --summary "$out/Data host - v410 movement tracks summary.json" --actors "$scratch/actors" --clock "$scratch/clock.json"
if($LASTEXITCODE){throw 'track extraction failed'}
& $py -I "$tools/movement_measure.py" "$scratch/gameplay.json" "$out/Data host - v410 movement tracks.jsonl" "$scratch/actors" "$scratch/measure.json" | Out-Null
if($LASTEXITCODE){throw 'movement_measure failed'}
& $py -I "$tools/movement_collision.py" "$scratch/gameplay.json" "$out/Data host - v410 movement tracks.jsonl" "$scratch/actors" (Resolve-Path "$bin/SlideCheck.exe").Path "$Game\Battlerite\Maps" "$scratch/collision.json" | Out-Null
if($LASTEXITCODE){throw 'movement_collision failed'}
& $py -I "$tools/movement_extra.py" "$scratch/gameplay.json" "$out/Data host - v410 movement tracks.jsonl" "$Game\Battlerite\NetworkStructure.bin" "$scratch/extra.json" | Out-Null
if($LASTEXITCODE){throw 'movement_extra failed'}
& $py -I -c "import json,sys; d=sys.argv[1]; m=json.load(open(d+'/measure.json')); json.dump({'locomotion':m['locomotion'],'objects':m['objects'],'characterSyncDuringMotion':m['characterSyncDuringMotion'],'mapCollision':json.load(open(d+'/collision.json')),'secondary':json.load(open(d+'/extra.json'))},open(sys.argv[2],'w'),indent=1)" $scratch "$out/Data host - v410 movement rule checks.json"
