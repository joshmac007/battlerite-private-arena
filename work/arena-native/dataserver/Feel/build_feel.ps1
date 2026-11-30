# Builds the feel audit tools (specs/feel.md) into dataserver/bin/. Net sources are compiled in so the tools always
# match the current codec. Usage: powershell -File Feel/build_feel.ps1 [-Game D:\Steam\steamapps\common\Battlerite]
param([string]$Game = 'D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference = 'Stop'
$here = Split-Path $PSScriptRoot -Parent
. (Join-Path $here 'build_common.ps1')
$csc = Get-Csc $here
$managed = Join-Path $Game 'Battlerite_Data\Managed'
$bin = [IO.Directory]::CreateDirectory("$here/bin").FullName
$net = @('Retail', 'SharedFile', 'NetworkSchema', 'EntityCodec', 'ReplayReader', 'Components') | ForEach-Object { Join-Path $here "Net/$_.cs" }
$refs = @("-r:$managed\MergedShared.dll", "-r:$managed\MergedUnity.dll", '-r:System.Web.Extensions.dll')
$common = @('-nologo', '-langversion:7.3', '-optimize+', '-debug:pdbonly', '-nowarn:1701,1702,0168,0219', '-platform:anycpu')
$feel = @((Join-Path $PSScriptRoot 'FeelCommon.cs'), (Join-Path $PSScriptRoot 'FeelRecords.cs'))
foreach ($tool in @('FeelExplore', 'FeelScan', 'FeelProbe', 'CastTrace')) {
    $src = Join-Path $PSScriptRoot "$tool.cs"
    if (-not (Test-Path $src)) { continue }
    $extra = if ($tool -eq 'FeelProbe') { @("-r:$bin\DataHost.Data.dll") } else { @() }
    Invoke-AtomicCsc $csc "$bin\$tool.exe" (@($common) + '-target:exe' + $refs + $extra + $net + $feel + $src)
    Write-Host "built $bin\$tool.exe"
}
