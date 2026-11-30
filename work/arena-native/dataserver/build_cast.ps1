# Builds the cast pipeline component and its replay gate into dataserver/bin.
#   powershell -File build_cast.ps1 [-Run]
# Gate input: Cast/data/v410_cast_timelines.tsv.gz (regenerate with Cast/tools/extract_timelines.py).
# Outputs are compiled to temp names and moved into place (build_common.ps1 Invoke-AtomicCsc).
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$data="$bin\DataHost.Data.dll"
$lib="$bin\DataHost.Cast.dll"
Invoke-AtomicCsc $csc $lib @('-nologo','-target:library','-langversion:7.3','-debug:pdbonly',"$here/Cast/AbilitySystem.cs","-r:$data")
Invoke-AtomicCsc $csc "$bin\CastGate.exe" @('-nologo','-target:exe','-langversion:7.3','-debug:pdbonly',"$here/Cast/Harness/CastGate.cs","-r:$lib","-r:$data")
Write-Host "built $lib and $bin\CastGate.exe"
if($Run){ & "$bin\CastGate.exe" "$here\Cast\data\v410_cast_timelines.tsv.gz" "$here\..\..\..\outputs\Data host - cast gate.json" $Game; exit $LASTEXITCODE }
