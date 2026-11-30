# Copies every retail .clientreplay that isn't archived yet into dataserver/data/replays-archive (git-ignored).
# The game keeps only its 50 newest replays and deletes older ones, so run this after every play session.
# Usage: powershell -ExecutionPolicy Bypass -File archive_replays.ps1 [-Source <ClientReplays dir>] [-Extra <dir>,<dir>]
param(
    [string]$Source = 'D:\Steam\steamapps\common\Battlerite\Battlerite\ClientReplays',
    [string[]]$Extra = @()
)
$ErrorActionPreference = 'Stop'
$archive = [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'data\replays-archive')).FullName
$copied = 0; $skipped = 0
foreach ($dir in @($Source) + $Extra) {
    if (-not (Test-Path -LiteralPath $dir)) { Write-Warning "missing: $dir"; continue }
    Get-ChildItem -LiteralPath $dir -Filter '*.clientreplay' -File | Where-Object { $_.Length -gt 1024 } | ForEach-Object {
        $dst = Join-Path $archive $_.Name
        if (Test-Path -LiteralPath $dst) {
            if ((Get-Item -LiteralPath $dst).Length -eq $_.Length) { $skipped++; return }
            # same name, different content (e.g. the other player's recording with a colliding name): keep both
            $dst = Join-Path $archive ($_.BaseName + '-' + [IO.Path]::GetFileName($dir.TrimEnd('\')) + $_.Extension)
            if (Test-Path -LiteralPath $dst) { $skipped++; return }
        }
        Copy-Item -LiteralPath $_.FullName -Destination $dst
        $copied++
    }
}
Write-Host "archived $copied new replay(s), $skipped already present -> $archive"
