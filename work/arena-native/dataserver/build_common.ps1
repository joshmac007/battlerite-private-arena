# Shared helpers for the dataserver build scripts. Dot-source it:   . (Join-Path $PSScriptRoot 'build_common.ps1')
#
# Atomic outputs: a running MatchGate / gate exe maps bin/DataHost.*.dll, so csc must never write the final name directly.
# Invoke-AtomicCsc compiles into bin/tmp-<name>-<tag>/<same file name> (csc takes the assembly name from the file name), then
# Publish-Built moves the .dll/.exe and .pdb into bin. A target that cannot be deleted (locked, but a mapped file can still be renamed)
# is renamed to <file>.old-<yyyyMMdd-HHmmss-fff>; Clear-StaleBuilds deletes those (and older leftovers: <file>.<guid>.old,
# <guid>_<file> copies, abandoned tmp folders) on the next build once nothing holds them.
#
# Kit builds: every kit references bin/DataHost.KitApi.dll (Kits/KitApi.cs, namespace DataHost.Kits) instead of compiling KitApi.cs,
# so all kits register into the one KitRegistry the Sim sees. Get-KitApiRef builds it (build_kitapi.ps1) when missing or older than KitApi.cs.

function Get-Csc([string]$here) {
    (Resolve-Path "$here/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
}

function Clear-StaleBuilds([string]$bin) {
    $guidPrefix = '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}_'
    Get-ChildItem $bin -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '\.old-\d{8}-\d{6}(-\d+)?$' -or $_.Name -match '\.[0-9a-fA-F]{32}\.old$' -or $_.Name -match $guidPrefix } |
        ForEach-Object { try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch { } }
    # temp folders of builds that died; a concurrent build's folder is younger than 30 minutes
    Get-ChildItem $bin -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like 'tmp*' -and $_.LastWriteTime -lt (Get-Date).AddMinutes(-30) } |
        ForEach-Object { try { Remove-Item $_.FullName -Recurse -Force -ErrorAction Stop } catch { } }
}

function Publish-Built([string]$tmp, [string]$final) {
    foreach ($pdb in @($false, $true)) {
        $src = if ($pdb) { [IO.Path]::ChangeExtension($tmp, '.pdb') } else { $tmp }
        $dst = if ($pdb) { [IO.Path]::ChangeExtension($final, '.pdb') } else { $final }
        if (-not (Test-Path $src)) { continue }
        if (Test-Path $dst) {
            try { Remove-Item $dst -Force -ErrorAction Stop }
            catch {
                $aside = "$dst.old-" + (Get-Date).ToString('yyyyMMdd-HHmmss-fff')
                Move-Item $dst $aside -Force
                Write-Host "target locked, moved aside: $aside"
            }
        }
        Move-Item $src $dst -Force
    }
}

# Compile to a temp folder, then move into place. $CscArgs: everything except -out (common flags, -target, refs, sources).
function Invoke-AtomicCsc([string]$csc, [string]$out, [object[]]$CscArgs) {
    $bin = Split-Path $out -Parent
    $leaf = Split-Path $out -Leaf
    $tag = [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $tmpDir = [IO.Directory]::CreateDirectory((Join-Path $bin ("tmp-" + [IO.Path]::GetFileNameWithoutExtension($leaf) + "-$tag"))).FullName
    try {
        & $csc @CscArgs "-out:$(Join-Path $tmpDir $leaf)" | Out-Host
        if ($LASTEXITCODE) { throw "$leaf build failed" }
        Publish-Built "$tmpDir\$leaf" $out
    }
    finally { Remove-Item $tmpDir -Recurse -Force -ErrorAction SilentlyContinue }
}

# Path of bin/DataHost.KitApi.dll, (re)built when missing or older than Kits/KitApi.cs.
function Get-KitApiRef([string]$here, [string]$bin, [string]$Game) {
    $dll = Join-Path $bin 'DataHost.KitApi.dll'
    $src = Join-Path $here 'Kits/KitApi.cs'
    if (-not (Test-Path $dll) -or (Get-Item $src).LastWriteTimeUtc -gt (Get-Item $dll).LastWriteTimeUtc) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'build_kitapi.ps1') -Game $Game | Out-Host
        if ($LASTEXITCODE) { throw 'DataHost.KitApi.dll build failed' }
    }
    $dll
}

# Standard kit build: bin/<LibName> from Kits/<Champion>/*.cs (minus *Gate.cs) against DataHost.KitApi.dll, then bin/<Champion>Gate.exe
# from Kits/<Champion>/<Champion>Gate.cs. Returns the gate exe path. $ExtraLibs: more bin/DataHost.<x>.dll references.
function Build-Kit([string]$here, [string]$Game, [string]$Champion, [string]$LibName = "DataHost.Kits.$Champion.dll", [string[]]$ExtraLibs = @()) {
    $csc = Get-Csc $here
    $managed = Join-Path $Game 'Battlerite_Data\Managed'
    $bin = [IO.Directory]::CreateDirectory("$here/bin").FullName
    Clear-StaleBuilds $bin
    $libs = @('Data', 'Net', 'Components', 'Strikes', 'Movement') + $ExtraLibs | ForEach-Object { "$bin\DataHost.$_.dll" }
    foreach ($d in $libs) { if (-not (Test-Path $d)) { throw "missing $d (build its stream first)" } }
    $kitApi = Get-KitApiRef $here $bin $Game
    $refs = @("-r:$managed\MergedShared.dll", "-r:$managed\MergedUnity.dll", "-r:$kitApi") + ($libs | ForEach-Object { "-r:$_" })
    $common = @('-nologo', '-langversion:7.3', '-optimize+', '-debug:pdbonly', '-nowarn:1701,1702', '-platform:anycpu')
    $dir = Join-Path $here "Kits/$Champion"
    $src = @(Get-ChildItem $dir -Filter *.cs | Where-Object { $_.Name -notlike '*Gate.cs' } | ForEach-Object { $_.FullName })
    $lib = "$bin\$LibName"
    Invoke-AtomicCsc $csc $lib (@($common) + '-target:library' + $refs + $src)
    $exe = "$bin\${Champion}Gate.exe"
    # Kits/Tools/GateEvidence.cs (replay sets v409+v410, --replays-dir, per-version tallies) is compiled into every gate exe
    Invoke-AtomicCsc $csc $exe (@($common) + '-target:exe' + $refs + "-r:$lib" + '-r:System.Web.Extensions.dll' + (Join-Path $dir "${Champion}Gate.cs") + (Join-Path $here 'Kits/Tools/GateEvidence.cs'))
    Write-Host "built $lib and $exe"
    $exe
}
