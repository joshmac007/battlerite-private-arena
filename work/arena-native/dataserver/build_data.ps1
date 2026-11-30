# Builds the retail data model library and self test into dataserver/bin.
#   powershell -File build_data.ps1 [-Run]
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
$csc=(Resolve-Path "$here/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
$lib="$bin\DataHost.Data.dll"
& $csc -nologo -target:library -langversion:7.3 -debug:pdbonly -out:$lib "$here/Data/RetailCatalog.cs" "-r:$managed\MergedShared.dll" "-r:$managed\MergedUnity.dll"
if($LASTEXITCODE -ne 0){throw 'library build failed'}
& $csc -nologo -target:exe -langversion:7.3 -debug:pdbonly -out:"$bin\DataSelfTest.exe" "$here/Data/DataSelfTest.cs" "-r:$lib"
if($LASTEXITCODE -ne 0){throw 'self test build failed'}
Write-Host "built $lib and $bin\DataSelfTest.exe"
if($Run){ & "$bin\DataSelfTest.exe" $Game; exit $LASTEXITCODE }
