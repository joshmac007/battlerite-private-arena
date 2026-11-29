param([string]$Game='D:/Steam/steamapps/common/Battlerite',
      [string]$Evidence='D:/Vesper Private Training/verification/arena-native/owner-tests')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
$arena=Split-Path $here
$work=Split-Path $arena
$managed=Join-Path $Game 'Battlerite_Data/Managed'
$null=New-Item -ItemType Directory -Force -Path $Evidence
$refs=foreach($dll in 'MergedShared.dll','MergedUnity.dll','UnityEngine.dll') {
    Copy-Item -LiteralPath (Join-Path $managed $dll) -Destination (Join-Path $Evidence $dll) -Force
    "/r:$Evidence/$dll"
}
$compiler=Join-Path $work 'training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe'
& $compiler /nologo /r:System.Web.Extensions.dll @refs "/out:$Evidence/OwnerStudy.exe" "$here/ArenaOwnerStudy.cs" "$here/ArenaOwnerKits.cs" "$arena/rules/ArenaHudProjection.cs" "$arena/rules/ArenaMatch.cs" "$arena/combat/NativeArenaSchemas.cs"
if($LASTEXITCODE){throw 'Owner parser build failed.'}
& "$Evidence/OwnerStudy.exe" $Game "$Game/Battlerite/ClientReplays/261124-055058.clientreplay"
if($LASTEXITCODE){throw 'Stock ability owner verification failed.'}
$output=(Resolve-Path "$arena/../../outputs").Path
& "$work/team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_owner_hotbar.py" "$Evidence/OwnerStudy.exe" $Game "$output/Battlerite - v410 original owner hotbars.json" "$output/Ulric - v410 private owner HUD comparison.json" '261124-060238.clientreplay' 294 1455985392
if($LASTEXITCODE){throw 'Ulric private owner HUD differs from the recorded opening.'}
& "$work/team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_owner_hotbar.py" "$Evidence/OwnerStudy.exe" $Game "$output/Battlerite - v409 original owner hotbars.json" "$output/Sirius - v409 owner HUD compared with private v410.json" '240402-050538.clientreplay' 310 259914044
if($LASTEXITCODE){throw 'Sirius owner table differs from the recorded v409 baseline.'}
