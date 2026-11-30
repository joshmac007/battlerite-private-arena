# Builds the Exact stream (wire quantization intervals + ensemble evaluator) and the exact replay gates into dataserver/bin/.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_exact.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite] [-Only Projectile,Cast,Strikes,Movement]
# Library: bin/DataHost.Exact.dll (Exact/*.cs). Gates (copies of the stream gates with an exact pass; read-only references to the
# stream libraries): bin/ExactProjectileGate.exe, ExactCastGate.exe, ExactStrikesGate.exe, ExactMovementGate.exe.
# -Run runs them in sequence; each merges its family section into outputs/Data host - exact gates.json.
param([switch]$Run, [string]$Game = 'D:\Steam\steamapps\common\Battlerite', [string[]]$Only = @('Projectile', 'Cast', 'Strikes', 'Movement'))
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc = Get-Csc $here
$managed = Join-Path $Game 'Battlerite_Data\Managed'
$bin = [IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$need = @('Data', 'Net', 'Components', 'Cast', 'Strikes', 'Movement') | ForEach-Object { "$bin\DataHost.$_.dll" }
foreach ($d in $need) { if (-not (Test-Path $d)) { throw "missing $d (build its stream first)" } }
$common = @('-nologo', '-langversion:7.3', '-optimize+', '-debug:pdbonly', '-nowarn:1701,1702', '-platform:anycpu')
$base = @("-r:$managed\MergedShared.dll", "-r:$managed\MergedUnity.dll", '-r:System.Web.Extensions.dll')

$lib = "$bin\DataHost.Exact.dll"
$src = @('WireQuant', 'SchemaQuant', 'Ensemble', 'ExactReport') | ForEach-Object { Join-Path $here "Exact/$_.cs" }
Invoke-AtomicCsc $csc $lib (@($common) + '-target:library' + $base + "-r:$bin\DataHost.Net.dll" + $src)

$gates = [ordered]@{
    Projectile = @{ libs = @('Data', 'Net', 'Components'); src = @('Exact/Gates/ExactProjectileGate.cs') }
    Cast       = @{ libs = @('Data', 'Net', 'Cast'); src = @('Exact/Gates/ExactCastGate.cs') }
    Strikes    = @{ libs = @('Data', 'Net', 'Components', 'Strikes'); src = @('Exact/Gates/ExactStrikesGate.cs') }
    Movement   = @{ libs = @('Data', 'Net', 'Components', 'Movement'); src = @('Exact/Gates/ExactMovementGate.cs') }
}
$built = @()
foreach ($k in $gates.Keys) {
    if ($Only -notcontains $k) { continue }
    $g = $gates[$k]
    $refs = @($base) + "-r:$lib" + ($g.libs | ForEach-Object { "-r:$bin\DataHost.$_.dll" })
    $exe = "$bin\Exact${k}Gate.exe"
    Invoke-AtomicCsc $csc $exe (@($common) + '-target:exe' + $refs + ($g.src | ForEach-Object { Join-Path $here $_ }))
    $built += $exe
}
Write-Host "built $lib and $($built -join ', ')"
if ($Run) {
    foreach ($exe in $built) {
        Write-Host "== $exe"
        & $exe $Game
        if ($LASTEXITCODE) { throw "$exe failed ($LASTEXITCODE)" }
    }
}
