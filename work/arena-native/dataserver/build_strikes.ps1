# Builds the Strikes stream (data-driven Melee / Throw / AreaObject / PBAoE / Beam timing) and its replay gate into dataserver/bin/.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build_strikes.ps1 [-Run] [-Game D:\Steam\steamapps\common\Battlerite]
# Requires bin/DataHost.Data.dll and bin/DataHost.Components.dll. -Run writes outputs/Data host - strikes gate.json.
param([switch]$Run, [string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
$csc=(Resolve-Path "$here/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed=Join-Path $Game 'Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$here/bin").FullName
$data="$bin\DataHost.Data.dll"; $comp="$bin\DataHost.Components.dll"
foreach($d in @($data,$comp)){ if(-not (Test-Path $d)){ throw "missing $d (build_data.ps1 / build_components.ps1)" } }
$lib="$bin\DataHost.Strikes.dll"
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll","-r:$data","-r:$comp")
$common=@('-nologo','-langversion:7.3','-optimize+','-debug:pdbonly','-nowarn:1701,1702')
$src=@('StrikeCore','Melee','Throw','Area') | ForEach-Object { Join-Path $here "Strikes/$_.cs" }
& $csc @common -target:library "-out:$lib" @refs @src
if($LASTEXITCODE){throw 'DataHost.Strikes.dll build failed'}
& $csc @common -target:exe "-out:$bin\StrikesGate.exe" @refs "-r:$lib" '-r:System.Web.Extensions.dll' (Join-Path $here 'Strikes/Harness/StrikesGate.cs')
if($LASTEXITCODE){throw 'StrikesGate.exe build failed'}
Write-Host "built $lib and $bin\StrikesGate.exe"
if($Run){ & "$bin\StrikesGate.exe" $Game; exit $LASTEXITCODE }
