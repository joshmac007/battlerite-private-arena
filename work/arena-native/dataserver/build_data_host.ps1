# Builds the Host integration stream.
#   powershell -File build_data_host.ps1 -Tools            -> dataserver/bin/ShadowReplay.exe (stage a1 offline; --hostall: all-mode offline)
#   powershell -File build_data_host.ps1 -Output <new dir> -> MixedArenaHost.exe with the DataHost hook (stages a2/b)
# The host build compiles exactly the source list of ../build_mixed_host.ps1 plus dataserver/Host/{DataHostHook,HostMirror,HostRules}.cs
# and the Data/Net/Runtime library sources (compiled in, so internals such as the removal decoder are reachable).
# Mode at run time: environment variable DATAHOST_MODE = shadow (default) | heroes | heroes+projectiles | off.
param([string]$Output,[string]$SimOutput,[switch]$Tools,[string]$PrivateRoot='D:/Illaoi Arena/private')
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$arena=(Resolve-Path "$root/..").Path
$csc=(Resolve-Path "$root/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed='D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed'
$lib=@('Data/RetailCatalog','Net/Retail','Net/SharedFile','Net/NetworkSchema','Net/EntityCodec','Net/Components','Net/ReplayReader',
       'Runtime/BitWriter','Runtime/RetailBridge','Runtime/ValueOps','Runtime/Entity','Runtime/World') | ForEach-Object { Join-Path $root "$_.cs" }
$common=@('-nologo','-optimize+','-debug:pdbonly','-nowarn:1701,1702','-platform:anycpu')
if($Tools){
    $bin=[IO.Directory]::CreateDirectory("$root/bin").FullName
    $refs=@("-r:$managed\MergedShared.dll","-r:$managed\MergedUnity.dll",'-r:System.Web.Extensions.dll')
    & $csc @common -target:exe "-out:$bin\ShadowReplay.exe" @refs @lib @(@('HostRules','HostEnvelope','HostFeed','HostMirror','HostAll','HostAllReplay','ShadowReplay') | ForEach-Object { Join-Path $root "Host/$_.cs" })
    if($LASTEXITCODE){throw 'ShadowReplay.exe build failed'}
    Write-Host "Built $bin\ShadowReplay.exe"
    & $csc @common -target:exe "-out:$bin\LiveDrillObserve.exe" @refs @lib (Join-Path $root 'Host/LiveDrillObserve.cs')
    if($LASTEXITCODE){throw 'LiveDrillObserve.exe build failed'}
    Write-Host "Built $bin\LiveDrillObserve.exe"
    & $csc @common -target:exe "-out:$bin\OwnerStateDump.exe" @refs @lib (Join-Path $root 'Host/OwnerStateDump.cs')
    if($LASTEXITCODE){throw 'OwnerStateDump.exe build failed'}
    & $csc @common -target:exe "-out:$bin\FriendRoster.exe" @refs @lib (Join-Path $root 'Host/FriendRoster.cs')
    if($LASTEXITCODE){throw 'FriendRoster.exe build failed'}
}
if($SimOutput){
    # Sim mode build: references the dataserver/bin DataHost.*.dll libraries (MatchSim and the kits load against them),
    # so the Net/Runtime sources are not compiled in. Host/ only uses public library API (+ reflection for RemovalDecoder).
    if((Test-Path -LiteralPath "$SimOutput/MixedArenaHost.exe")){throw "Refusing to overwrite an existing host build: $SimOutput (build to a new directory)"}
    $native=(Resolve-Path "$arena/../native-retail").Path
    $dest=[IO.Directory]::CreateDirectory($SimOutput).FullName
    Get-ChildItem -LiteralPath "$PrivateRoot/server" -Filter '*.dll' | ForEach-Object {
        $target=Join-Path $dest $_.Name
        if(-not (Test-Path -LiteralPath $target)){ Copy-Item -LiteralPath $_.FullName -Destination $target }
    }
    $bin=(Resolve-Path "$root/bin").Path
    $libs=Get-ChildItem -LiteralPath $bin -Filter 'DataHost.*.dll' | Where-Object { $_.Name -match '^DataHost\.[A-Za-z.]+\.dll$' }
    foreach($l in $libs){ Copy-Item -LiteralPath $l.FullName -Destination (Join-Path $dest $l.Name) -Force; $pdb=[IO.Path]::ChangeExtension($l.FullName,'.pdb'); if(Test-Path $pdb){Copy-Item -LiteralPath $pdb -Destination $dest -Force} }
    $text=Get-Content -Raw -LiteralPath "$arena/build_mixed_host.ps1"
    $m=[regex]::Match($text,'\$sources=@\((?<a>[^)]*)\)\s*\|\s*ForEach-Object\s*\{Join-Path \$PSScriptRoot')
    $sources=[regex]::Matches($m.Groups['a'].Value,"'([^']+)'") | ForEach-Object { Join-Path $arena ($_.Groups[1].Value+'.cs') }
    $m2=[regex]::Match($text,'\$sources\+=@\((?<a>[^)]*)\)\s*\|\s*ForEach-Object\s*\{\s*Join-Path \$native')
    $sources+=[regex]::Matches($m2.Groups['a'].Value,"'([^']+)'") | ForEach-Object { Join-Path $native ($_.Groups[1].Value+'.cs') }
    $sources+=[regex]::Matches($text,"\`$sources\+=Join-Path \`$PSScriptRoot '([^']+)'") | ForEach-Object { Join-Path $arena $_.Groups[1].Value }
    if($sources.Count -lt 60){throw "Parsed only $($sources.Count) host sources from build_mixed_host.ps1"}
    $sources+=@('DataHostHook','HostMirror','HostRules','HostEnvelope','HostFeed','HostAll','HostSim','HostDrills','HostRoster') | ForEach-Object { Join-Path $root "Host/$_.cs" }
    $references=@('MergedShared.dll','MergedUnity.dll','VesperNet.dll') | ForEach-Object {"/r:$dest/$_"}
    $references+=$libs | Where-Object { $_.Name -notmatch '^DataHost\.Kits\.[A-Z]' } | ForEach-Object {"/r:$dest/$($_.Name)"}
    & $csc /nologo /optimize+ /debug:pdbonly /define:DATAHOST_SIM /r:System.Web.Extensions.dll @references "/out:$dest/MixedArenaHost.exe" @sources
    if($LASTEXITCODE){throw 'MixedArenaHost (sim host) compile failed'}
    Write-Host "Built $dest\MixedArenaHost.exe with $($libs.Count) DataHost libraries"
}
if($Output){
    if((Test-Path -LiteralPath "$Output/MixedArenaHost.exe")){throw "Refusing to overwrite an existing host build: $Output (build to a new directory)"}
    $native=(Resolve-Path "$arena/../native-retail").Path
    $dest=[IO.Directory]::CreateDirectory($Output).FullName
    Get-ChildItem -LiteralPath "$PrivateRoot/server" -Filter '*.dll' | ForEach-Object {
        $target=Join-Path $dest $_.Name
        if(-not (Test-Path -LiteralPath $target)){ Copy-Item -LiteralPath $_.FullName -Destination $target }
    }
    # Same source list as build_mixed_host.ps1 (kept in sync by parsing it).
    $text=Get-Content -Raw -LiteralPath "$arena/build_mixed_host.ps1"
    $m=[regex]::Match($text,'\$sources=@\((?<a>[^)]*)\)\s*\|\s*ForEach-Object\s*\{Join-Path \$PSScriptRoot')
    $sources=[regex]::Matches($m.Groups['a'].Value,"'([^']+)'") | ForEach-Object { Join-Path $arena ($_.Groups[1].Value+'.cs') }
    $m2=[regex]::Match($text,'\$sources\+=@\((?<a>[^)]*)\)\s*\|\s*ForEach-Object\s*\{\s*Join-Path \$native')
    $sources+=[regex]::Matches($m2.Groups['a'].Value,"'([^']+)'") | ForEach-Object { Join-Path $native ($_.Groups[1].Value+'.cs') }
    $sources+=[regex]::Matches($text,"\`$sources\+=Join-Path \`$PSScriptRoot '([^']+)'") | ForEach-Object { Join-Path $arena $_.Groups[1].Value }
    if($sources.Count -lt 60){throw "Parsed only $($sources.Count) host sources from build_mixed_host.ps1"}
    $sources+=@('DataHostHook','HostMirror','HostRules','HostEnvelope','HostFeed','HostAll') | ForEach-Object { Join-Path $root "Host/$_.cs" }
    $references=@('MergedShared.dll','MergedUnity.dll','VesperNet.dll') | ForEach-Object {"/r:$dest/$_"}
    & $csc /nologo /optimize+ /debug:pdbonly /r:System.Web.Extensions.dll @references "/out:$dest/MixedArenaHost.exe" @sources @lib
    if($LASTEXITCODE){throw 'MixedArenaHost (data host) compile failed'}
    Write-Host "Built $dest\MixedArenaHost.exe ($($sources.Count) host sources + $($lib.Count) library sources)"
}
