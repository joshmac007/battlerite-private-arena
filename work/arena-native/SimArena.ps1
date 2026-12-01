param(
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Mode,
    [ValidateSet(1,2,3)][int]$TeamSize=1,
    [string]$Address,
    [ValidateRange(1,65535)][int]$Port=54373,
    [string]$Roster,
    [switch]$ChooseRoster,
    [switch]$Windowed
)
# Sim Arena: the data-driven private host (all 28 champions, battlerites from retail data) for 1v1, 2v2 and 3v3.
# Host: picks every seat's champion and battlerites, starts the sim host and the host's own client (seat 1), prints the invite.
# Join: connects this PC's private client to a BRA@ip:port invite. Seats fill in order of arrival; odd seats are team 1.
$ErrorActionPreference='Stop'
$private=Join-Path $PSScriptRoot 'private'
$client=Join-Path $private 'client'
$server=Join-Path $private 'server-sim'
$game=Join-Path $client 'Battlerite.exe'
$hostExe=Join-Path $server 'MixedArenaHost.exe'
if(!(Test-Path -LiteralPath $game)){throw 'Not installed yet. Open Battlerite Sim Arena.cmd to install.'}
$rawAddress=$Address
if($Mode -eq 'Host'){
    if(!(Test-Path -LiteralPath $hostExe)){throw 'The sim host is missing. Choose Reinstall / repair in Battlerite Sim Arena.cmd.'}
    $local=@(foreach($adapter in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()){
        if($adapter.OperationalStatus -ne 'Up'){continue}
        foreach($endpoint in $adapter.GetIPProperties().UnicastAddresses){
            $v=$endpoint.Address
            if($v.AddressFamily -eq 'InterNetwork' -and $v.IPAddressToString -notmatch '^(169\.254\.|127\.)'){
                $v.IPAddressToString
            }
        }
    })
    if(!$rawAddress){
        if($local.Count -eq 1){$rawAddress=$local[0]}
        else {Write-Host ('Local IPv4 addresses: '+($local -join ', '));$rawAddress=Read-Host 'Choose the private address your friends can reach (LAN or VPN)'}
    }
} elseif(!$rawAddress){$rawAddress=Read-Host 'Paste the host invite'}
if($rawAddress -match '^BRA@([0-9.]+):([0-9]+)$'){$rawAddress=$Matches[1];$Port=[int]$Matches[2]}
$ip=[IPAddress]::Parse($rawAddress.Trim())
if($ip.AddressFamily -ne 'InterNetwork' -or $ip.Equals([IPAddress]::Any) -or $Port -lt 1 -or $Port -gt 65535){throw 'Use a reachable IPv4 address and UDP port.'}

function Read-Roster([int]$seats){
    $data=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'champion-roster.json') -Raw | ConvertFrom-Json
    $champions=@($data.champions)
    Write-Host ''
    for($i=0;$i -lt $champions.Count;$i+=4){
        Write-Host (($i..[Math]::Min($i+3,$champions.Count-1) | ForEach-Object { ('{0,2}. {1,-10}' -f ($_+1),$champions[$_].name) }) -join '   ')
    }
    $lineup=@()
    for($seat=1;$seat -le $seats;$seat++){
        $who=if($seat -eq 1){'you'}else{'player '+$seat+' to join'}
        $team=if($seat%2 -eq 1){'team 1'}else{'team 2'}
        $pick=$null
        while(!$pick){
            $answer=(Read-Host "Seat $seat ($who, $team): champion name or number").Trim()
            $n=0
            if([int]::TryParse($answer,[ref]$n) -and $n -ge 1 -and $n -le $champions.Count){$pick=$champions[$n-1]}
            else{$pick=$champions | Where-Object { ($_.name -replace '\s','') -ieq ($answer -replace '\s','') } | Select-Object -First 1}
            if(!$pick){Write-Host 'Unknown champion.'}
        }
        $rites=@($pick.battlerites)
        Write-Host ("Battlerites for {0}:" -f $pick.name)
        for($k=0;$k -lt $rites.Count;$k++){
            $mark=if($pick.default -contains $rites[$k].type){'*'}else{' '}
            Write-Host ('  {0,2}.{1} {2,-22} {3}' -f ($k+1),$mark,$rites[$k].name,$rites[$k].slot)
        }
        $chosen=$null
        while($null -eq $chosen){
            $answer=(Read-Host 'Up to five numbers separated by commas, Enter for the default (*), 0 for none').Trim()
            if($answer -eq ''){$chosen=@($pick.default)}
            elseif($answer -eq '0'){$chosen=@()}
            else{
                $nums=@($answer -split '[,\s]+' | Where-Object {$_} | ForEach-Object {[int]$_})
                if($nums.Count -gt 5 -or ($nums | Where-Object {$_ -lt 1 -or $_ -gt $rites.Count}) -or ($nums | Select-Object -Unique).Count -ne $nums.Count){Write-Host 'Choose up to five different numbers from the list.'}
                else{$chosen=@($nums | ForEach-Object {$rites[$_-1].type})}
            }
        }
        $lineup+=((@(($pick.name -replace '\s',''))+$chosen) -join '+')
    }
    return ($lineup -join ',')
}

$session=Join-Path $private ('sessions/sim-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($session)
$arenaProcess=$null
try{
    if($Mode -eq 'Host'){
        if(![IPAddress]::IsLoopback($ip) -and $ip.IPAddressToString -notin $local){throw 'Choose an IPv4 address on this PC.'}
        $stock=(Get-Content -LiteralPath (Join-Path $private 'steam-source.txt') -Raw).Trim()
        $seats=$TeamSize*2
        if(!$Roster){
            if($ChooseRoster){$Roster=Read-Roster $seats}
            else{$Roster=(@('Ashka','Jade','Croak','Pearl','Raigon','Lucie')[0..($seats-1)]) -join ','}
        }
        $Roster=$Roster -replace '\s',''
        if(@($Roster -split ',').Count -ne $seats){throw "Choose $seats seats for a ${TeamSize}v${TeamSize} (comma-separated, join order)."}
        Set-Content -LiteralPath (Join-Path $session 'roster.txt') -Value $Roster -Encoding ASCII
        $params=@(('"'+$client+'"'),('"'+$stock+'"'),'--local-opening',[string]$seats,$ip.IPAddressToString,[string]$Port,$Roster)
        $log=Join-Path $session 'host.log'
        $err=Join-Path $session 'host.err'
        # The data-driven host runs in sim mode with unreliable, acked-baseline world snapshots (internet-ready).
        $env:DATAHOST_MODE='sim'
        $arenaProcess=Start-Process -FilePath $hostExe -WorkingDirectory $server -ArgumentList $params -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError $err
        Write-Host 'Starting the sim host (loading retail data takes about 20 seconds)...'
        $until=[DateTime]::UtcNow.AddSeconds(180)
        while(!(Select-String -LiteralPath $log -Pattern 'Waiting for' -Quiet)){
            if($arenaProcess.HasExited){throw ("The sim host stopped: "+(Get-Content -LiteralPath $err -Raw)+" See $log")}
            if([DateTime]::UtcNow -ge $until){throw "The sim host did not start. See $log"}
            Start-Sleep -Milliseconds 250
        }
    }
    $params=@('-autoConn','-gameIp',$ip.IPAddressToString,'-gamePort',[string]$Port,'-vesperTrainingProfile',
        '-gamedatapath',('"'+(Join-Path $client 'Battlerite')+'"'),'-logFile',('"'+(Join-Path $session 'client.log')+'"'))
    if($Windowed){$params+=@('-screen-fullscreen','0','-screen-width','960','-screen-height','540')}
    $player=Start-Process -FilePath $game -WorkingDirectory $client -ArgumentList $params -PassThru
    if($arenaProcess){
        while(!$player.HasExited -and !$arenaProcess.HasExited -and !(Select-String -LiteralPath $log -Pattern '^Seat 1/' -Quiet)){Start-Sleep -Milliseconds 200}
        if(!$arenaProcess.HasExited -and !$player.HasExited){
            $invite='BRA@'+$ip.IPAddressToString+':'+$Port
            try{Set-Clipboard -Value $invite;$copied=' (copied to your clipboard)'}catch{$copied=''}
            Write-Host ''
            Write-Host "Send this invite to your friends${copied}: $invite" -ForegroundColor Green
            Write-Host 'They open Battlerite Sim Arena.cmd, choose Join and paste it. Keep your game open; closing it ends the match.'
            Set-Content -LiteralPath (Join-Path $private 'sim-invite.txt') -Value $invite -Encoding ASCII
        }
    }
    $player.WaitForExit()
} finally {
    if($arenaProcess -and !$arenaProcess.HasExited){$arenaProcess.Kill();$arenaProcess.WaitForExit()}
}
