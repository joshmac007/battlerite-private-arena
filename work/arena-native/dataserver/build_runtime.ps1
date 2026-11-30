# Builds the Runtime stream (generic object runtime + snapshot generation) into dataserver/bin/:
#   DataHost.Runtime.dll, SnapshotGate.exe (replay equivalence gate), RuntimeExample.exe, RuntimeTests.exe (unit checks)
#   powershell -File build_runtime.ps1 [-Run] [-Example] [-Test]
param([switch]$Run,[switch]$Example,[switch]$Test)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$csc=(Resolve-Path "$root/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed='D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$root/bin").FullName
$lib=@('BitWriter','RetailBridge','ValueOps','Entity','World') | ForEach-Object { Join-Path $root "Runtime/$_.cs" }
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$bin\DataHost.Net.dll","-r:$bin\DataHost.Data.dll")
$common=@('-nologo','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu','-langversion:7.3')
& $csc @common -target:library "-out:$bin\DataHost.Runtime.dll" @refs @lib
if($LASTEXITCODE){throw "DataHost.Runtime.dll build failed"}
& $csc @common -target:exe "-out:$bin\SnapshotGate.exe" @refs "-r:$bin\DataHost.Runtime.dll" '-r:System.Web.Extensions.dll' (Join-Path $root 'Runtime/SnapshotGate.cs')
if($LASTEXITCODE){throw "SnapshotGate.exe build failed"}
& $csc @common -target:exe "-out:$bin\RuntimeExample.exe" @refs "-r:$bin\DataHost.Runtime.dll" (Join-Path $root 'Runtime/Example.cs')
if($LASTEXITCODE){throw "RuntimeExample.exe build failed"}
& $csc @common -target:exe "-out:$bin\RuntimeTests.exe" @refs "-r:$bin\DataHost.Runtime.dll" (Join-Path $root 'Runtime/RuntimeTests.cs')
if($LASTEXITCODE){throw "RuntimeTests.exe build failed"}
Write-Host "Built $bin\DataHost.Runtime.dll, SnapshotGate.exe, RuntimeExample.exe, RuntimeTests.exe"
if($Test){ & "$bin\RuntimeTests.exe"; if($LASTEXITCODE){exit $LASTEXITCODE} }
if($Example){ & "$bin\RuntimeExample.exe"; if($LASTEXITCODE){exit $LASTEXITCODE} }
if($Run){ & "$bin\SnapshotGate.exe"; exit $LASTEXITCODE }
