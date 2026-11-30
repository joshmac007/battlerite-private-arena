# Builds the Net stream (generic network codec) and its test exes into dataserver/bin/.
# Every output is compiled to a temp folder and moved into place (build_common.ps1), so a
# DataHost.Net.dll held open by a running gate or host is renamed aside instead of left half-written.
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
. (Join-Path $root 'build_common.ps1')
$csc=(Resolve-Path "$root/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed='D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$root/bin").FullName
Clear-StaleBuilds $bin
$lib=@('Retail','SharedFile','NetworkSchema','EntityCodec','Components','ReplayReader') | ForEach-Object { Join-Path $root "Net/$_.cs" }
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll",'-r:System.Web.Extensions.dll')
$common=@('-nologo','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
# Library (for other streams): DataHost.Net.dll
Invoke-AtomicCsc $csc "$bin\DataHost.Net.dll" (@($common) + @('-target:library') + $refs + $lib)
# Round-trip test exe (self-contained; sources compiled in)
Invoke-AtomicCsc $csc "$bin\RoundTripTest.exe" (@($common) + @('-target:exe') + $refs + $lib + @((Join-Path $root 'Net/RoundTripTest.cs')))
Write-Host "Built $bin\DataHost.Net.dll and $bin\RoundTripTest.exe"
# v409 round trip + champion census (RoundTripTest checks on v409 replays with the v409 data; see Net/RoundTripV409.cs)
Invoke-AtomicCsc $csc "$bin\RoundTripV409.exe" (@($common) + @('-target:exe','-main:DataHost.RoundTripV409') + $refs + $lib + @((Join-Path $root 'Net/RoundTripTest.cs'),(Join-Path $root 'Net/RoundTripV409.cs'),(Join-Path $root 'Data/RetailCatalog.cs')))
Write-Host "Built $bin\RoundTripV409.exe"
