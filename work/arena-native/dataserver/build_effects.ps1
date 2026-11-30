# Builds the Effects stream (modifications, buffs, damage) and its replay gate into dataserver/bin/.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_effects.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite]
# Needs bin/DataHost.Data.dll (build_data.ps1) and bin/DataHost.Net.dll (build_net.ps1, gate only).
# -Run writes outputs/Data host - effects gate.json. Outputs are compiled to temp names and moved into place (build_common.ps1).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$data="$bin\DataHost.Data.dll"; $net="$bin\DataHost.Net.dll"
$lib="$bin\DataHost.Effects.dll"
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$data")
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
$src=@('Modifications','Buffs','Damage','Applications') | ForEach-Object { Join-Path $here "Effects/$_.cs" }
Invoke-AtomicCsc $csc $lib (@($common) + '-target:library' + $refs + $src)
Invoke-AtomicCsc $csc "$bin\EffectsGate.exe" (@($common) + '-target:exe' + $refs + "-r:$lib" + "-r:$net" + '-r:System.Web.Extensions.dll' + (Join-Path $here 'Effects/EffectsGate.cs') + (Join-Path $here 'Effects/ApplicationsGate.cs'))
Write-Host "built $lib and $bin\EffectsGate.exe"
if($Run){ & "$bin\EffectsGate.exe" $Game; exit $LASTEXITCODE }
