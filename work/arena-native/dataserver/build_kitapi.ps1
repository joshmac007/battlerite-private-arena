# Builds the shared kit contract bin/DataHost.KitApi.dll from Kits/KitApi.cs alone (namespace DataHost.Kits: KitScript, KitRegistry,
# KitEffect, IKitContext, ...). Every kit DLL (build_kits.ps1 for Ashka, build_kit_*.ps1) references it instead of compiling its own
# KitApi copy, so all kits register into the one KitRegistry that MatchSim reads.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kitapi.ps1 [-Game D:\Steam\steamapps\common\Battlerite]
# Needs bin/DataHost.{Data,Net,Components}.dll. Additive changes only: kits built against an older KitApi keep loading (no strong name).
param([string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$libs=@('Data','Net','Components') | ForEach-Object { "$bin\DataHost.$_.dll" }
foreach($d in $libs){ if(-not (Test-Path $d)){ throw "missing $d (build its stream first)" } }
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll") + ($libs | ForEach-Object { "-r:$_" })
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
$lib="$bin\DataHost.KitApi.dll"
Invoke-AtomicCsc $csc $lib (@($common) + '-target:library' + $refs + (Join-Path $here 'Kits/KitApi.cs'))
Write-Host "built $lib"
