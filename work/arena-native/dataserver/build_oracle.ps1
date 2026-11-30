# Builds the retail-client oracle tools (Oracle/) into dataserver/bin:
#   OracleIndex.exe  : index of every client method that reads a Gameplay.go.bin Constant/State name (json + specs/oracle.md)
#   Oracle probes    : Oracle/Probe*.cs, each a standalone exe that calls retail client code outside Unity (see specs/oracle-findings.md)
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_oracle.ps1 [-Index] [-Probes] [-Game D:\Steam\steamapps\common\Battlerite]
# -Index runs OracleIndex (writes outputs/Data host - oracle index.json and specs/oracle.md); -Probes runs every probe and saves Oracle/out/<probe>.out.
param([switch]$Index, [switch]$Probes, [string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
. (Join-Path $here 'build_common.ps1')
$csc=Get-Csc $here
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
Clear-StaleBuilds $bin
$data="$bin\DataHost.Data.dll"
if(-not (Test-Path $data)){ throw "missing $data (run build_data.ps1 first)" }
$cecil="$bin\Mono.Cecil.dll"
if(-not (Test-Path $cecil)){ Copy-Item (Join-Path $here '..\combat\Mono.Cecil.dll') $cecil }
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$data","-r:$cecil")
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702,0168,0219','-platform:anycpu','-target:exe')
$built=@()
foreach($f in Get-ChildItem (Join-Path $here 'Oracle') -Filter *.cs){
    $exe=Join-Path $bin ($f.BaseName + '.exe')
    $extra=@(); $common_cs=Join-Path $here 'Oracle\common'
    if(Test-Path $common_cs){ $extra=@(Get-ChildItem $common_cs -Filter *.cs | ForEach-Object { $_.FullName }) }
    Invoke-AtomicCsc $csc $exe (@($common) + $refs + $f.FullName + $extra)
    $built+=$exe
}
Write-Host ("built " + ($built -join ', '))
$outputs=Join-Path $here '..\..\..\outputs'
if($Index){
    & "$bin\OracleIndex.exe" $Game (Join-Path $outputs 'Data host - oracle index.json') (Join-Path $here 'specs\oracle.md')
    if($LASTEXITCODE){ throw 'OracleIndex failed' }
}
if($Probes){
    $od=[IO.Directory]::CreateDirectory((Join-Path $here 'Oracle\out')).FullName
    foreach($exe in $built | Where-Object { (Split-Path $_ -Leaf) -like 'Probe*' }){
        $name=[IO.Path]::GetFileNameWithoutExtension($exe)
        $lines = & $exe $Game; $lines | Out-Host; [IO.File]::WriteAllLines((Join-Path $od "$name.out"), [string[]]$lines)
        if($LASTEXITCODE){ throw "$name failed" }
    }
}
