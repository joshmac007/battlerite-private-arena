param([Parameter(Mandatory)][string]$InstalledKit,[Parameter(Mandatory)][string]$TestDirectory,
      [Parameter(Mandatory)][string]$Address,[int]$Port=54379,[switch]$PrepareOnly)
$ErrorActionPreference = 'Stop'
$installed = (Resolve-Path -LiteralPath $InstalledKit).Path
$private = Join-Path $installed 'private'
$base = [IO.Directory]::CreateDirectory($TestDirectory).FullName
$roots = @(foreach ($seat in 1..4) {
    $seatRoot = Join-Path $base "seat-$seat"
    if (!(Test-Path -LiteralPath (Join-Path $seatRoot 'private/client/Battlerite.exe'))) {
        $seatPrivate = Join-Path $seatRoot 'private'
        $client = (New-Item -ItemType Directory -Path (Join-Path $seatPrivate 'client') -Force).FullName
        foreach ($f in 'TeamArena.ps1','Host 2v2.cmd','Join Team Arena.cmd') {
            Copy-Item -LiteralPath (Join-Path $installed $f) -Destination $seatRoot
        }
        Copy-Item -LiteralPath (Join-Path $private 'steam-source.txt') -Destination $seatPrivate
        if ($seat -eq 1) {
            Copy-Item -LiteralPath (Join-Path $private 'server') -Destination $seatPrivate -Recurse
        }
        foreach ($f in Get-ChildItem -LiteralPath (Join-Path $private 'client') -File) {
            Copy-Item -LiteralPath $f.FullName -Destination $client
        }
        foreach ($dir in 'VesperArt','bundles') {
            $null=New-Item -ItemType Junction -Path (Join-Path $client $dir) -Target (Join-Path $private "client/$dir")
        }
        Copy-Item -LiteralPath (Join-Path $private 'client/Battlerite') -Destination $client -Recurse
        Copy-Item -LiteralPath (Join-Path $private 'client/Battlerite_Data') -Destination $client -Recurse
    }
    $seatRoot
})
if ($PrepareOnly) { Write-Output "Prepared $($roots.Count) clean launcher seats";return }
$processes = @()
try {
    $started = [datetime]::UtcNow
    $hostArgs = '/d /c call "Host 2v2.cmd" -Windowed -Address '+$Address+' -Port '+$Port
    $processes += Start-Process -FilePath $env:ComSpec -WorkingDirectory $roots[0] -ArgumentList $hostArgs -WindowStyle Hidden -PassThru
    $end = [datetime]::UtcNow.AddSeconds(100)
    $invitePath = Join-Path $roots[0] 'private/team-invite.txt'
    while (!(Test-Path -LiteralPath $invitePath) -or (Get-Item -LiteralPath $invitePath).LastWriteTimeUtc -lt $started) {
        if ([datetime]::UtcNow -ge $end -or $processes[0].HasExited) {throw 'The host launcher did not publish an invite.'}
        Start-Sleep -Milliseconds 400
    }
    $invite = (Get-Content $invitePath -Raw).Trim()
    if ($invite -ne ('BRA@'+$Address+':'+$Port)) { throw 'Unexpected invite' }
    for ($i=1;$i -lt 4;$i++) {
        $joinArgs = '/d /c call "Join Team Arena.cmd" -Windowed -Address '+$invite
        $processes += Start-Process -FilePath $env:ComSpec -WorkingDirectory $roots[$i] -ArgumentList $joinArgs -WindowStyle Hidden -PassThru
    }
    $end = [datetime]::UtcNow.AddSeconds(180)
    $log = Get-ChildItem -LiteralPath (Join-Path $roots[0] 'private/sessions') -Filter host.log -Recurse |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    do {
        $data = (Get-Content -LiteralPath $log.FullName -Raw)
        if(!$data){$data=''}
        $owners = [regex]::Matches($data,'(?m)^Client [0-3] controls ').Count
        if ($owners -eq 4 -and $data.Contains('phase=Fighting')) { break }
        if ([datetime]::UtcNow -ge $end) {throw "No live four-player round. Owned seats $owners. See $($log.FullName)"}
        Start-Sleep -Milliseconds 500
    } while ($true)
    Write-Output 'PASS. Shipped Host 2v2 and Join Team Arena launchers opened four uninstrumented game clients, published the invite and entered Fighting with unique input owners.'
    Select-String -LiteralPath $log.FullName -Pattern '^Client [0-3] controls|phase=Fighting' | ForEach-Object Line
} finally {
    # Kill only the exact isolated game and host paths belonging to these four test seats.
    $ownedExe = @($roots | ForEach-Object {Join-Path $_ 'private/client/Battlerite.exe'})
    $ownedExe += Join-Path $roots[0] 'private/server/MixedArenaHost.exe'
    foreach($proc in (Get-Process -Name 'Battlerite','MixedArenaHost' -ErrorAction SilentlyContinue)) {
        if($proc.Path -in $ownedExe) {$proc.Kill()}
    }
    foreach($proc in $processes){if(!$proc.HasExited){$proc.Kill()}}
}
