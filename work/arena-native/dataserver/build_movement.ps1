# Builds the Movement stream (Displacement: Dash/TravelBuff/Knockback, Locomotion) and the movement replay gate into dataserver/bin/.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_movement.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-Actors <dir>]
# Requires bin/DataHost.Data.dll and bin/DataHost.Components.dll (read-only references).
# Outputs are compiled to temp names and moved into place (build_common.ps1).
# -Run writes outputs/Data host - movement gate.json. Locomotion replay needs the actor histories written by
# specs/tools/movement/run_movement_tracks.ps1 (default %TEMP%\movement-tracks\actors).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$Actors='-')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$data="$bin\DataHost.Data.dll"; $comp="$bin\DataHost.Components.dll"
foreach($d in $data,$comp){ if(-not (Test-Path $d)){ throw "missing $d (build_data.ps1 / build_components.ps1)" } }
$lib="$bin\DataHost.Movement.dll"
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$data","-r:$comp")
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702')
$src=@('MovementCore','BodyPush','Displacement','Locomotion','KnockbackRules') | ForEach-Object { Join-Path $here "Movement/$_.cs" }
Invoke-AtomicCsc $csc $lib (@($common) + '-target:library' + $refs + $src)
Invoke-AtomicCsc $csc "$bin\MovementGate.exe" (@($common) + '-target:exe' + $refs + "-r:$lib" + '-r:System.Web.Extensions.dll' + (Join-Path $here 'Movement/MovementGate.cs') + (Join-Path $here 'Movement/KnockbackGate.cs'))
Write-Host "built $lib and $bin\MovementGate.exe"
if($Run){ & "$bin\MovementGate.exe" $Game - $Actors -; exit $LASTEXITCODE }
