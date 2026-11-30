# Builds the battlerite (Upgrade) engine and its replay gate into dataserver/bin.
#   powershell -File build_rites.ps1 [-Run]
# Needs bin/DataHost.Data.dll (build_data.ps1) and bin/DataHost.Net.dll (build_net.ps1).
# Gate report: outputs/Data host - rites gate.json
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
$csc=(Resolve-Path "$here/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
$data="$bin\DataHost.Data.dll"; $net="$bin\DataHost.Net.dll"
$lib="$bin\DataHost.Rites.dll"
$common=@('-nologo','-langversion:7.3','-debug:pdbonly','-nowarn:1701,1702')
& $csc @common -target:library "-out:$lib" "$here/Rites/RiteEngine.cs" "-r:$data"
if($LASTEXITCODE -ne 0){throw 'rites library build failed'}
& $csc @common -target:exe "-out:$bin\RitesGate.exe" "$here/Rites/RitesGate.cs" "-r:$lib" "-r:$data" "-r:$net" "-r:$managed\MergedShared.dll" "-r:$managed\MergedUnity.dll" '-r:System.Web.Extensions.dll'
if($LASTEXITCODE -ne 0){throw 'rites gate build failed'}
Write-Host "built $lib and $bin\RitesGate.exe"
if($Run){ & "$bin\RitesGate.exe" "$here\..\..\..\outputs\Data host - rites gate.json"; exit $LASTEXITCODE }
