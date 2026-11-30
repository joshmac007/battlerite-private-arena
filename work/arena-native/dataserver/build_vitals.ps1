# Builds the Vitals stream (Health / recovery health / shield / energy / rage / death / round reset) and its replay gate into dataserver/bin/.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_vitals.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite]
# Needs bin/DataHost.Data.dll (build_data.ps1) and bin/DataHost.Net.dll (build_net.ps1, gate and probe only).
# -Run writes outputs/Data host - vitals gate.json.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
$csc=(Resolve-Path "$here/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
$data="$bin\DataHost.Data.dll"; $net="$bin\DataHost.Net.dll"
$lib="$bin\DataHost.Vitals.dll"
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$data")
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
& $csc @common -target:library "-out:$lib" @refs (Join-Path $here 'Vitals/Vitals.cs')
if($LASTEXITCODE){throw 'DataHost.Vitals.dll build failed'}
& $csc @common -target:exe "-out:$bin\VitalsGate.exe" @refs "-r:$lib" "-r:$net" '-r:System.Web.Extensions.dll' (Join-Path $here 'Vitals/VitalsGate.cs')
if($LASTEXITCODE){throw 'VitalsGate.exe build failed'}
& $csc @common -target:exe "-out:$bin\VitalsProbe.exe" @refs "-r:$net" (Join-Path $here 'Vitals/tools/VitalsProbe.cs')
if($LASTEXITCODE){throw 'VitalsProbe.exe build failed'}
Write-Host "built $lib, $bin\VitalsGate.exe, $bin\VitalsProbe.exe"
if($Run){ & "$bin\VitalsGate.exe" $Game; exit $LASTEXITCODE }
