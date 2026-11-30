# Builds the Components stream (data-driven projectile component) and the projectile replay gate into dataserver/bin/.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_components.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-RunArgs '--wall-occlusion 0']
# Requires bin/DataHost.Data.dll (build_data.ps1). -Run writes outputs/Data host - projectile gate.json.
# Outputs are compiled to temp names and moved into place (build_common.ps1 Invoke-AtomicCsc).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$RunArgs='')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$data="$bin\DataHost.Data.dll"
if(-not (Test-Path $data)){ & "$here/build_data.ps1" -Game $Game }
$lib="$bin\DataHost.Components.dll"
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$data")
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702')
$src=@('ComponentCore','Projectile') | ForEach-Object { Join-Path $here "Components/$_.cs" }
Invoke-AtomicCsc $csc $lib (@($common) + '-target:library' + $refs + $src)
Invoke-AtomicCsc $csc "$bin\ProjectileGate.exe" (@($common) + '-target:exe' + $refs + "-r:$lib" + '-r:System.Web.Extensions.dll' + (Join-Path $here 'Harness/ProjectileGate.cs'))
Write-Host "built $lib and $bin\ProjectileGate.exe"
if($Run){ & "$bin\ProjectileGate.exe" $Game $RunArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
