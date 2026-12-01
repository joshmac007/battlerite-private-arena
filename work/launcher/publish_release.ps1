<#
.SYNOPSIS
    Packages a complete GitHub Release for Battlerite Private Arena:
      - BattleriteArenaSetup.exe (one-click Windows installer)
      - manifest.json (version, SHA-256 hashes, release notes, payload URLs)
      - launcher.zip (BattleriteArenaLauncher.exe + WebView2 DLLs + React UI)
      - kit-sim.zip (MixedArenaHost.exe + DataHost.*.dll + hashes.json)
      - kit-client.zip (Install scripts + client mod kit + VesperArt/Illaoi)
      - champion-roster.json
    Optionally publishes the release straight to GitHub via `gh release create`.
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File work\launcher\publish_release.ps1 -Version 1.0.0 -Notes "Initial launcher, Hamachi game browser, champion select, and GitHub updater."
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File work\launcher\publish_release.ps1 -Version 1.0.0 -Publish
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [ValidateSet('stable','experimental')][string]$Channel = 'stable',
    [string]$Notes = '',
    [string]$NotesFile = '',
    [string]$BaseKitZip = 'D:\Vesper Private Training\verification\arena-native\Team Arena candidate.zip',
    [string]$SimHostDir = '',
    [string]$PrivateRoot = 'D:\Battlerite Private Sim Arena\private',
    [string]$OutputDir = '',
    [string]$GitHubRepo = 'joshmac007/battlerite-private-arena',
    [switch]$SkipBuild,
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$launcherRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $launcherRoot '..\..')).Path
$arenaRoot = Join-Path $repoRoot 'work\arena-native'
$tag = if ($Version.StartsWith('v')) { $Version } else { "v$Version" }
$cleanVersion = $Version.TrimStart('v', 'V')

if (!$OutputDir) {
    $OutputDir = Join-Path $launcherRoot ("build\release-$cleanVersion")
}
if (Test-Path $OutputDir) { Remove-Item $OutputDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

if ($NotesFile -and (Test-Path $NotesFile)) {
    $Notes = Get-Content -LiteralPath $NotesFile -Raw
}
if (!$Notes) {
    $Notes = "Battlerite Private Arena $tag`n`n- Full Windows GUI installer and GitHub delta auto-updater`n- Hamachi / VPN / LAN Game Browser with Squad Book probing`n- Pre-match Lobby with team swapping, Blind/Open pick, and visual 28-champion + 5-battlerite selector`n- Simultaneous launch via seat-IP reservation + Solo Practice vs AI Bots"
}

function Get-FileSha256([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
}

function New-ZipFromDirectory([string]$SourceDir, [string]$ZipPath) {
    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    [IO.Compression.ZipFile]::CreateFromDirectory($SourceDir, $ZipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
}

# 1. Build Launcher + Setup.exe
if (!$SkipBuild) {
    Write-Host '[1/5] Building Launcher and Setup.exe...' -ForegroundColor Cyan
    & (Join-Path $launcherRoot 'build_launcher.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'build_launcher.ps1 failed' }
}

# 2. Build Sim Host (MixedArenaHost.exe + DataHost.*.dll) if not supplied
if (!$SimHostDir) {
    Write-Host '[2/5] Building data-driven Sim Host...' -ForegroundColor Cyan
    $SimHostDir = Join-Path $launcherRoot ("build\sim-host-$cleanVersion-" + [guid]::NewGuid().ToString('N').Substring(0,6))
    & (Join-Path $arenaRoot 'dataserver\build_data_host.ps1') -SimOutput $SimHostDir -PrivateRoot $PrivateRoot
    if ($LASTEXITCODE -ne 0) { throw 'build_data_host.ps1 failed' }
}

# 3. Package payloads
Write-Host '[3/5] Packaging release payloads...' -ForegroundColor Cyan

# 3a. launcher.zip
$launcherZip = Join-Path $OutputDir 'launcher.zip'
New-ZipFromDirectory (Join-Path $launcherRoot 'build\launcher') $launcherZip

# 3b. kit-sim.zip (MixedArenaHost.exe + DataHost.*.dll + hashes.json)
$simStage = Join-Path $OutputDir '_stage-sim'
New-Item -ItemType Directory -Force -Path $simStage | Out-Null
$hostFiles = @(Get-Item -LiteralPath (Join-Path $SimHostDir 'MixedArenaHost.exe')) +
             @(Get-ChildItem -LiteralPath $SimHostDir -Filter 'DataHost.*.dll' | Sort-Object Name)
if ($hostFiles.Count -lt 40) { throw "Expected sim host + DataHost libraries in $SimHostDir, found $($hostFiles.Count)" }
$simHashes = [ordered]@{}
foreach ($f in $hostFiles) {
    Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $simStage $f.Name) -Force
    $simHashes[$f.Name] = Get-FileSha256 $f.FullName
}
$simHashesJson = '{' + (($simHashes.Keys | ForEach-Object { "`n `"$_`": `"$($simHashes[$_])`"" }) -join ',') + "`n}"
[IO.File]::WriteAllText((Join-Path $simStage 'hashes.json'), $simHashesJson, [Text.UTF8Encoding]::new($false))
$simHashShort = (Get-FileSha256 (Join-Path $simStage 'hashes.json')).Substring(0, 12)
$kitSimZip = Join-Path $OutputDir 'kit-sim.zip'
New-ZipFromDirectory $simStage $kitSimZip
Remove-Item $simStage -Recurse -Force

# 3c. kit-client.zip (base Install.ps1 + kit/ + Notices/ + SimArena scripts)
if (!(Test-Path -LiteralPath $BaseKitZip)) {
    throw "Base kit ZIP not found at $BaseKitZip. Pass -BaseKitZip <path>."
}
$kitClientZip = Join-Path $OutputDir 'kit-client.zip'
$inZip = [IO.Compression.ZipFile]::OpenRead($BaseKitZip)
$outZip = [IO.Compression.ZipFile]::Open($kitClientZip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $inZip.Entries) {
        $name = $entry.FullName
        if ($name.EndsWith('/')) { continue }
        $keep = $name -eq 'Install.ps1' -or $name -eq 'PrivateEndpoints.ps1' -or $name.StartsWith('Notices/') -or ($name.StartsWith('kit/') -and $name -ne 'kit/MixedArenaHost.exe')
        if (!$keep) { continue }
        $ms = New-Object IO.MemoryStream
        $s = $entry.Open(); try { $s.CopyTo($ms) } finally { $s.Dispose() }
        $bytes = $ms.ToArray()
        if ($name -eq 'Install.ps1') {
            $text = [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF)
            $marker = "Write-Output 'To play as a guest, open Join.cmd"
            $idx = $text.IndexOf($marker)
            if ($idx -ge 0) { $bytes = [Text.UTF8Encoding]::new($false).GetBytes($text.Substring(0, $idx)) }
        }
        $e = $outZip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
        $es = $e.Open(); try { $es.Write($bytes, 0, $bytes.Length) } finally { $es.Dispose() }
    }
    foreach ($scriptName in @('SimArena.ps1','InstallSimArena.ps1','SimArenaMenu.ps1')) {
        $src = Join-Path $arenaRoot $scriptName
        if (Test-Path $src) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($outZip, $src, $scriptName, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
} finally {
    $outZip.Dispose()
    $inZip.Dispose()
}

# 3d. champion-roster.json + BattleriteArenaSetup.exe
$rosterOut = Join-Path $OutputDir 'champion-roster.json'
Copy-Item (Join-Path $arenaRoot 'friend\champion-roster.json') $rosterOut -Force
$setupOut = Join-Path $OutputDir 'BattleriteArenaSetup.exe'
Copy-Item (Join-Path $launcherRoot 'build\setup\BattleriteArenaSetup.exe') $setupOut -Force

# 4. Generate manifest.json
Write-Host '[4/5] Writing manifest.json with SHA-256 hashes...' -ForegroundColor Cyan
$downloadBase = "https://github.com/$GitHubRepo/releases/download/$tag"
$payloadSpecs = @(
    @{ file = $launcherZip; target = 'launcher' },
    @{ file = $kitSimZip; target = 'kit-sim' },
    @{ file = $kitClientZip; target = 'kit-client' },
    @{ file = $rosterOut; target = 'roster' }
)
$payloads = @()
$fileHashes = [ordered]@{}
foreach ($ps in $payloadSpecs) {
    $fi = Get-Item -LiteralPath $ps.file
    $h = Get-FileSha256 $fi.FullName
    $fileHashes[$fi.Name] = $h
    $payloads += [ordered]@{
        name = $fi.Name
        url = "$downloadBase/$($fi.Name)"
        sha256 = $h
        size = $fi.Length
        target = $ps.target
    }
}

$manifestObj = [ordered]@{
    version = $cleanVersion
    tag = $tag
    channel = $Channel
    publishedAt = [DateTime]::UtcNow.ToString('o')
    requiredSteamBuild = '25058153'
    protocolVersion = 1
    simHash = $simHashShort
    releaseNotes = $Notes
    htmlUrl = "https://github.com/$GitHubRepo/releases/tag/$tag"
    payloads = $payloads
    fileHashes = $fileHashes
}
$manifestPath = Join-Path $OutputDir 'manifest.json'
[IO.File]::WriteAllText($manifestPath, ($manifestObj | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false))

Write-Host ''
Write-Host "Release bundle ready in: $OutputDir" -ForegroundColor Green
Get-ChildItem $OutputDir | Select-Object Name, @{N='SizeKB';E={[Math]::Round($_.Length/1KB,1)}} | Format-Table -AutoSize

# 5. Optional GitHub Release publish via gh CLI
if ($Publish) {
    Write-Host "[5/5] Publishing $tag to https://github.com/$GitHubRepo/releases ..." -ForegroundColor Cyan
    $ghArgs = @('release', 'create', $tag, '--repo', $GitHubRepo, '--title', "Battlerite Private Arena $tag", '--notes', $Notes)
    if ($Channel -eq 'experimental') { $ghArgs += '--prerelease' }
    $assets = @($setupOut, $manifestPath, $launcherZip, $kitSimZip, $kitClientZip, $rosterOut)
    & gh @ghArgs @assets
    if ($LASTEXITCODE -ne 0) { throw 'gh release create failed' }
    Write-Host "Published GitHub Release $tag!" -ForegroundColor Green
} else {
    Write-Host "Tip: Run again with -Publish to upload to GitHub Releases ($GitHubRepo)." -ForegroundColor Yellow
}
