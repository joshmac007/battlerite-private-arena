param([switch]$InstallHere)
# Battlerite Sim Arena: one menu for install, host and join (opened by "Battlerite Sim Arena.cmd").
# First run installs the private client; after that the menu hosts a 1v1/2v2/3v3 or joins an invite.
# The work itself is done by InstallSimArena.ps1 and SimArena.ps1 next to this file.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$private = Join-Path $root 'private'
$host.UI.RawUI.WindowTitle = 'Battlerite Sim Arena'

function Test-Installed {
    (Test-Path -LiteralPath (Join-Path $private 'client\Battlerite.exe')) -and
    (Test-Path -LiteralPath (Join-Path $private 'server-sim\MixedArenaHost.exe'))
}

# First run: choose where the game copy goes (about 3 GB). Installing elsewhere copies this kit there, installs there,
# adds a desktop shortcut and continues from the new folder.
function Select-InstallFolder {
    Write-Host ''
    Write-Host 'Where should Battlerite Sim Arena be installed? It needs about 3 GB.'
    Write-Host ("  Enter = here: {0}" -f $root)
    Write-Host '  B     = browse for another folder'
    Write-Host '  or type a folder path'
    $a = (Read-Host 'Install location').Trim().Trim('"')
    if (!$a) { return $root }
    if ($a -match '^[Bb]$') {
        Add-Type -AssemblyName System.Windows.Forms
        $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
        $dialog.Description = 'Choose a folder for Battlerite Sim Arena (a "Battlerite Sim Arena" folder is created inside it)'
        $dialog.ShowNewFolderButton = $true
        if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { return $null }
        $a = Join-Path $dialog.SelectedPath 'Battlerite Sim Arena'
    }
    return [IO.Path]::GetFullPath($a)
}

function Copy-KitTo([string]$target) {
    $drive = [IO.Path]::GetPathRoot($target)
    $free = (New-Object IO.DriveInfo $drive).AvailableFreeSpace
    if ($free -lt 3.2GB) { throw ("Not enough space on {0} ({1:N1} GB free, about 3 GB needed)." -f $drive, ($free / 1GB)) }
    if ((Test-Path -LiteralPath (Join-Path $target 'private')) -and (Get-ChildItem -LiteralPath (Join-Path $target 'private') -Force | Select-Object -First 1)) {
        throw "There is already an installation in $target. Open the Battlerite Sim Arena.cmd in that folder."
    }
    $null = New-Item -ItemType Directory -Force -Path $target
    Get-ChildItem -LiteralPath $root -Force | Where-Object { $_.Name -ne 'private' -and $_.Name -notlike 'setup-*' } | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $target -Recurse -Force
    }
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Battlerite Sim Arena.lnk'))
    $link.TargetPath = Join-Path $target 'Battlerite Sim Arena.cmd'
    $link.WorkingDirectory = $target
    $link.Save()
    Write-Host "Copied the kit to $target and added a 'Battlerite Sim Arena' shortcut to your desktop."
}

function Install-Arena {
    Write-Host ''
    Write-Host 'First-time setup: copying your Steam copy of Battlerite into a private copy (about 2.5 GB).'
    Write-Host 'This takes a few minutes. Your Steam install is not changed.'
    Write-Host ''
    & (Join-Path $root 'InstallSimArena.ps1')
    Write-Host ''
    Write-Host 'Setup finished.' -ForegroundColor Green
}

# The address friends connect to: a VPN adapter first (Hamachi 25.x, Radmin 26.x, Tailscale 100.64-127.x, ZeroTier),
# then the only LAN address, otherwise a numbered choice.
function Select-HostAddress {
    $found = @()
    foreach ($adapter in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if ($adapter.OperationalStatus -ne 'Up') { continue }
        foreach ($u in $adapter.GetIPProperties().UnicastAddresses) {
            $ip = $u.Address
            if ($ip.AddressFamily -ne 'InterNetwork') { continue }
            $s = $ip.IPAddressToString
            if ($s -match '^(169\.254\.|127\.)') { continue }
            $label = $adapter.Name + ' - ' + $adapter.Description
            $vpn = ($label -match 'Hamachi|Radmin|Tailscale|ZeroTier') -or ($s -match '^(25|26)\.') -or ($s -match '^100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.')
            $found += [pscustomobject]@{ Address = $s; Label = $label; Vpn = $vpn }
        }
    }
    $vpns = @($found | Where-Object Vpn)
    if ($vpns.Count -eq 1) { Write-Host ("Using your VPN address {0} ({1})" -f $vpns[0].Address, $vpns[0].Label); return $vpns[0].Address }
    if ($found.Count -eq 1) { Write-Host ("Using {0} ({1})" -f $found[0].Address, $found[0].Label); return $found[0].Address }
    if ($found.Count -eq 0) { throw 'No network address found. Connect to Hamachi (or your LAN) first.' }
    Write-Host 'Which address can your friends reach? (Hamachi addresses start with 25.)'
    for ($i = 0; $i -lt $found.Count; $i++) { Write-Host ('  {0}. {1,-15} {2}' -f ($i + 1), $found[$i].Address, $found[$i].Label) }
    while ($true) {
        $n = 0
        if ([int]::TryParse((Read-Host 'Number'), [ref]$n) -and $n -ge 1 -and $n -le $found.Count) { return $found[$n - 1].Address }
    }
}

# Inbound UDP for the host. Windows marks VPN adapters (Hamachi) as Public, where its own prompt often blocks the game.
function Confirm-Firewall {
    $exe = Join-Path $private 'server-sim\MixedArenaHost.exe'
    $name = 'Battlerite Sim Arena host'
    $null = & netsh advfirewall firewall show rule name="$name" 2>$null
    if ($LASTEXITCODE -eq 0) { return }
    Write-Host ''
    Write-Host 'Your friends need to reach this PC on UDP port 54373.'
    $a = Read-Host 'Add a Windows Firewall rule for the Sim Arena host now? Windows will ask for permission. [Y/n]'
    if ($a -match '^[Nn]') { return }
    $cmd = "netsh advfirewall firewall add rule name=`"$name`" dir=in action=allow program=`"$exe`" protocol=UDP localport=54373 profile=any"
    try {
        $p = Start-Process -FilePath 'cmd.exe' -ArgumentList '/c', $cmd -Verb RunAs -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode -eq 0) { Write-Host 'Firewall rule added.' -ForegroundColor Green } else { Write-Host 'The firewall rule was not added.' -ForegroundColor Yellow }
    } catch { Write-Host 'Skipped (permission not given). If friends cannot connect, allow MixedArenaHost.exe in Windows Firewall.' -ForegroundColor Yellow }
}

function Start-Host([int]$teamSize) {
    Confirm-Firewall
    $address = Select-HostAddress
    Write-Host ''
    Write-Host 'Pick a champion for every seat. Seat 1 is you; the others are filled in the order friends join.'
    & (Join-Path $root 'SimArena.ps1') -Mode Host -TeamSize $teamSize -Address $address -ChooseRoster
}

function Start-Join {
    $invite = $null
    try { $clip = (Get-Clipboard -Raw) } catch { $clip = $null }
    if ($clip -and $clip.Trim() -match '^BRA@[0-9.]+:[0-9]+$') {
        $c = $clip.Trim()
        $a = Read-Host "Join $c (from your clipboard)? Press Enter, or paste a different invite"
        $invite = if ($a.Trim()) { $a.Trim() } else { $c }
    } else {
        $invite = (Read-Host 'Paste the invite from the host (looks like BRA@25.1.2.3:54373)').Trim()
    }
    & (Join-Path $root 'SimArena.ps1') -Mode Join -Address $invite
}

try {
    if (!(Test-Installed)) {
        $target = $null
        if ($InstallHere) { $target = $root }
        while (!$target) { $target = Select-InstallFolder }
        if (!$target.TrimEnd('\').Equals($root.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) {
            Copy-KitTo $target
            & (Join-Path $target 'SimArenaMenu.ps1') -InstallHere
            return
        }
        Install-Arena
    }
    while ($true) {
        Write-Host ''
        Write-Host '=== Battlerite Sim Arena ===' -ForegroundColor Cyan
        Write-Host '  1. Host a 1v1'
        Write-Host '  2. Host a 2v2'
        Write-Host '  3. Host a 3v3'
        Write-Host '  4. Join a friend'
        Write-Host '  5. Reinstall / repair'
        Write-Host '  Q. Quit'
        $choice = (Read-Host 'Choose').Trim()
        try {
            switch -Regex ($choice) {
                '^1$' { Start-Host 1 }
                '^2$' { Start-Host 2 }
                '^3$' { Start-Host 3 }
                '^4$' { Start-Join }
                '^5$' { Install-Arena }
                '^[Qq]$' { return }
                default { Write-Host 'Type 1-5 or Q.' }
            }
        } catch {
            Write-Host ''
            Write-Host ('Problem: ' + $_.Exception.Message) -ForegroundColor Red
            Write-Host ('Logs: ' + (Join-Path $private 'sessions'))
        }
    }
} catch {
    Write-Host ''
    Write-Host ('Setup problem: ' + $_.Exception.Message) -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
