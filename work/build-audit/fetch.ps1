param([string]$App, [string]$Depot, [string[]]$Manifests)
$ErrorActionPreference = 'Stop'
$steamDir = 'C:\Program Files (x86)\Steam'
$consoleLog = Join-Path $steamDir 'logs\console_log.txt'
$python = 'C:\Users\joshm\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe'
foreach ($manifest in $Manifests) {
    $offset = (Get-Item -LiteralPath $consoleLog).Length
    & "$steamDir\steam.exe" '+download_depot' $App $Depot $manifest
    $start = Get-Date
    do {
        Start-Sleep -Seconds 2
        $stream = [IO.File]::Open($consoleLog, 'Open', 'Read', 'ReadWrite')
        try {
            $stream.Position = $offset
            $reader = [IO.StreamReader]::new($stream)
            $tail = $reader.ReadToEnd()
        } finally { $stream.Dispose() }
        if ($tail -match "Depot download complete[^\r\n]+manifest $manifest\)") {
            & $python "$PSScriptRoot\compare.py" $App $Depot $manifest
            break
        }
        if ($tail -match "(?im)^.*Depot download failed[^\r\n]*") {
            Write-Output "$manifest : $($Matches[0])"
            break
        }
    } while (((Get-Date) - $start).TotalSeconds -lt 120)
    if (((Get-Date) - $start).TotalSeconds -ge 120) { Write-Output "$manifest : timed out"; break }
}
