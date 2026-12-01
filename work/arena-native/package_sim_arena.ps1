# Packages the Sim Arena friend kit with ONE launcher ("Battlerite Sim Arena.cmd" -> SimArenaMenu.ps1: install, host, join).
# PowerShell port of package_sim_arena.py (no Python needed).
#   powershell -File package_sim_arena.ps1 -Base "<Team Arena candidate.zip>" -Server <build_data_host.ps1 -SimOutput dir> -Destination <out.zip>
# From the base kit: Install.ps1 (guest instructions trimmed), PrivateEndpoints.ps1, kit/ (minus the old MixedArenaHost.exe,
# which the sim kit does not use), Notices/. From the sim host build: MixedArenaHost.exe + DataHost.*.dll -> kit-sim/ with hashes.
param(
    [Parameter(Mandatory)][string]$Base,
    [Parameter(Mandatory)][string]$Server,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$root = $PSScriptRoot
$hostFiles = @(Get-Item -LiteralPath (Join-Path $Server 'MixedArenaHost.exe')) + @(Get-ChildItem -LiteralPath $Server -Filter 'DataHost.*.dll' | Sort-Object Name)
if ($hostFiles.Count -lt 40) { throw "Expected the sim host and its DataHost libraries in $Server, found $($hostFiles.Count) files" }
if (Test-Path -LiteralPath $Destination) { Remove-Item -LiteralPath $Destination }

function Add-Bytes($zip, [string]$name, [byte[]]$bytes) {
    $e = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
    $s = $e.Open(); try { $s.Write($bytes, 0, $bytes.Length) } finally { $s.Dispose() }
}
function Add-Text($zip, [string]$name, [string]$text) { Add-Bytes $zip $name ([Text.UTF8Encoding]::new($false).GetBytes($text)) }

$sha = [Security.Cryptography.SHA256]::Create()
$hashes = [ordered]@{}
$in = [IO.Compression.ZipFile]::OpenRead($Base)
$out = [IO.Compression.ZipFile]::Open($Destination, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $in.Entries) {
        $name = $entry.FullName
        if ($name.EndsWith('/')) { continue }
        $keep = $name -eq 'Install.ps1' -or $name -eq 'PrivateEndpoints.ps1' -or $name.StartsWith('Notices/') -or ($name.StartsWith('kit/') -and $name -ne 'kit/MixedArenaHost.exe')
        if (!$keep) { continue }
        $ms = New-Object IO.MemoryStream; $s = $entry.Open(); try { $s.CopyTo($ms) } finally { $s.Dispose() }
        $bytes = $ms.ToArray()
        if ($name -eq 'Install.ps1') {
            $text = [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF)
            $marker = "Write-Output 'To play as a guest, open Join.cmd"
            $i = $text.IndexOf($marker); if ($i -lt 0) { throw 'Unexpected base installer instructions' }
            Add-Text $out $name $text.Substring(0, $i)
        } else { Add-Bytes $out $name $bytes }
    }
    foreach ($n in 'SimArena.ps1', 'InstallSimArena.ps1', 'SimArenaMenu.ps1') { Add-Bytes $out $n ([IO.File]::ReadAllBytes((Join-Path $root $n))) }
    Add-Bytes $out 'champion-roster.json' ([IO.File]::ReadAllBytes((Join-Path $root 'friend\champion-roster.json')))
    Add-Bytes $out 'Start here.txt' ([IO.File]::ReadAllBytes((Join-Path $root 'friend\Start here.txt')))
    foreach ($f in $hostFiles) {
        $bytes = [IO.File]::ReadAllBytes($f.FullName)
        $hashes[$f.Name] = ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '')
        Add-Bytes $out ('kit-sim/' + $f.Name) $bytes
    }
    $json = '{' + (($hashes.Keys | ForEach-Object { "`n `"$_`": `"$($hashes[$_])`"" }) -join ',') + "`n}"
    Add-Text $out 'kit-sim/hashes.json' $json
    $launcher = "@echo off`r`npowershell.exe -NoProfile -ExecutionPolicy Bypass -File `"%~dp0SimArenaMenu.ps1`" %*`r`nif errorlevel 1 pause`r`n"
    Add-Text $out 'Battlerite Sim Arena.cmd' $launcher
} finally { $out.Dispose(); $in.Dispose(); $sha.Dispose() }
$check = [IO.Compression.ZipFile]::OpenRead($Destination)
try { "{0}: {1} entries, {2} sim host files" -f $Destination, $check.Entries.Count, $hashes.Count } finally { $check.Dispose() }
