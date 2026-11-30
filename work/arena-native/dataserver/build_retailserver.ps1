# Builds the retail-server probe (RetailServer/) into dataserver/bin:
#   RetailServerPatch.exe : writes RetailServer/patched/MergedUnity.dll, a PRIVATE copy where GameClient.IsServer reads a static toggle
#                           (the game install is never modified)
#   RetailServerProbe.exe : runs the IsServer-gated retail gameplay code headless (see RetailServer/RetailServerProbe.cs)
#   DataHost.RetailServer.dll : RetailHost + RetailCastAuthority + RetailWalkAuthority + CastBackends (authoritative retail cast / walk backend)
#   RetailCastGate.exe    : cast gate casts + walking ticks through the authorities vs the library (outputs/Data host - retail cast gate.json)
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_retailserver.ps1 [-Run] [-Gate] [-Repatch] [-Game D:\Steam\steamapps\common\Battlerite]
# -Run runs the probe and saves RetailServer/out/RetailServerProbe.out.
param([switch]$Run, [switch]$Gate, [switch]$Repatch, [string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$cecil="$bin\Mono.Cecil.dll"
if(-not (Test-Path $cecil)){ Copy-Item (Join-Path $here '..\combat\Mono.Cecil.dll') $cecil }
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702,0168,0219','-platform:anycpu','-target:exe')
$rs=Join-Path $here 'RetailServer'
$patchExe="$bin\RetailServerPatch.exe"
Invoke-AtomicCsc $csc $patchExe (@($common) + "-r:$cecil" + (Join-Path $rs 'PatchServer.cs'))
$patched=Join-Path $rs 'patched\MergedUnity.dll'
if($Repatch -or -not (Test-Path $patched) -or (Get-Item (Join-Path $managed 'MergedUnity.dll')).LastWriteTimeUtc -gt (Get-Item $patched).LastWriteTimeUtc){
    & $patchExe $Game (Join-Path $rs 'patched'); if($LASTEXITCODE){ throw 'patch failed' }
}
# compile against the install's MergedUnity (the patch only adds a static field read by reflection); RetailWorld comes from Oracle/common
$probeExe="$bin\RetailServerProbe.exe"
$src=@(Get-ChildItem $rs -Filter 'RetailServer*.cs' | ForEach-Object { $_.FullName }) + (Join-Path $here 'Oracle\common\RetailWorld.cs')
# our libraries, for the comparisons (built by their own streams)
$libs=@('Data','Components','Movement','Cast','Effects') | ForEach-Object { "$bin\DataHost.$_.dll" }
foreach($d in $libs){ if(-not (Test-Path $d)){ throw "missing $d (build its stream first)" } }
Invoke-AtomicCsc $csc $probeExe (@($common) + "-r:$managed\MergedShared.dll" + "-r:$managed\MergedUnity.dll" + ($libs | ForEach-Object { "-r:$_" }) + $src)
Write-Host "built $patchExe and $probeExe"
if($Run){
    $od=[IO.Directory]::CreateDirectory((Join-Path $rs 'out')).FullName
    $lines = & $probeExe $Game; $code=$LASTEXITCODE
    $lines | Out-Host; [IO.File]::WriteAllLines((Join-Path $od 'RetailServerProbe.out'), [string[]]$lines)
    if($code){ throw "RetailServerProbe failed ($code)" }
}

# ---- authorities (2026-11-29): DataHost.RetailServer.dll = RetailHost + RetailCastAuthority + RetailWalkAuthority (+ RetailWorld), and
# RetailCastGate.exe = Cast/Harness/CastGate.cs (renamed to `partial class RetailCastGate`, its Main kept as LibraryMain) + RetailCastGate.cs.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_retailserver.ps1 -Gate     (writes outputs/Data host - retail cast gate.json)
# A host using the authorities must call RetailHost.InstallResolver(gameRoot) before anything loads MergedUnity (the patched copy is served).
$authLib="$bin\DataHost.RetailServer.dll"
$authSrc=@('RetailHost','RetailCastAuthority','RetailWalkAuthority','CastBackends') | ForEach-Object { Join-Path $rs "$_.cs" }
$authSrc += (Join-Path $here 'Oracle\common\RetailWorld.cs')
$authRefs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$bin\DataHost.Data.dll","-r:$bin\DataHost.Cast.dll","-r:$bin\DataHost.Movement.dll","-r:$bin\DataHost.Components.dll")
Invoke-AtomicCsc $csc $authLib (@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702,0168,0219','-platform:anycpu','-target:library') + $authRefs + $authSrc)
$gateTmp=[IO.Directory]::CreateDirectory((Join-Path $bin 'tmp-retailcastgate-src')).FullName
$castGateSrc=(Get-Content (Join-Path $here 'Cast\Harness\CastGate.cs') -Raw) -replace 'static class CastGate \{','static partial class RetailCastGate {' -replace 'static int Main\(string\[\] args\)','static int LibraryMain(string[] args)'
[IO.File]::WriteAllText((Join-Path $gateTmp 'CastGateCore.cs'), $castGateSrc, (New-Object Text.UTF8Encoding($false)))
try {
    Invoke-AtomicCsc $csc "$bin\RetailCastGate.exe" ($common + $authRefs + "-r:$authLib" + '-r:System.Web.Extensions.dll' + (Join-Path $gateTmp 'CastGateCore.cs') + (Join-Path $rs 'RetailCastGate.cs'))
} finally { Remove-Item $gateTmp -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host "built $authLib and $bin\RetailCastGate.exe"
if($Gate){ & "$bin\RetailCastGate.exe" - - $Game; if($LASTEXITCODE){ throw "RetailCastGate failed ($LASTEXITCODE)" } }
