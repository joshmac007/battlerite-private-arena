# Builds bin/RiteCensus.exe (Kits/Tools/RiteCensus.cs + Kits/Tools/GateEvidence.cs): champions, equipped battlerites and spawned object counts
# per recording (v409/v410, --replays-dir extra folders).
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_kit_census.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-CensusArgs '261130 --json out.json']
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite', [string]$CensusArgs='')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build_common.ps1')
$csc = Get-Csc $PSScriptRoot
$managed = Join-Path $Game 'Battlerite_Data\Managed'
$bin = [IO.Directory]::CreateDirectory("$PSScriptRoot/bin").FullName
$libs = @('Data', 'Net', 'Components') | ForEach-Object { "$bin\DataHost.$_.dll" }
$refs = @("-r:$managed\MergedShared.dll", "-r:$managed\MergedUnity.dll", '-r:System.Web.Extensions.dll') + ($libs | ForEach-Object { "-r:$_" })
$common = @('-nologo', '-langversion:7.3', '-optimize+', '-debug:pdbonly', '-nowarn:1701,1702', '-platform:anycpu', '-target:exe')
$exe = "$bin\RiteCensus.exe"
Invoke-AtomicCsc $csc $exe (@($common) + $refs + (Join-Path $PSScriptRoot 'Kits/Tools/RiteCensus.cs') + (Join-Path $PSScriptRoot 'Kits/Tools/GateEvidence.cs'))
Write-Host "built $exe"
if($Run){ & $exe $Game $CensusArgs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries); exit $LASTEXITCODE }
