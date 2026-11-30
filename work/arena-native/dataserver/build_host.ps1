# Builds the Host stream (integration with the live MixedArenaHost) into dataserver/bin/.
# PrivateRoundTrip.exe: stage (a) offline proof - codec round trip on private-host client recordings.
# The Net sources are compiled in (not referenced) so the tool always matches the current codec.
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$csc=(Resolve-Path "$root/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed='D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed'
$bin=[IO.Directory]::CreateDirectory("$root/bin").FullName
$net=@('Retail','SharedFile','NetworkSchema','EntityCodec','ReplayReader','Components') | ForEach-Object { Join-Path $root "Net/$_.cs" } | Where-Object { Test-Path $_ }
$refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll",'-r:System.Web.Extensions.dll')
$common=@('-nologo','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
& $csc @common -target:exe "-out:$bin\PrivateRoundTrip.exe" @refs @net (Join-Path $root 'Host/PrivateRoundTrip.cs')
if($LASTEXITCODE){throw "PrivateRoundTrip.exe build failed"}
Write-Host "Built $bin\PrivateRoundTrip.exe"
