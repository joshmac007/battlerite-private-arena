param(
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Mode,
    [ValidateSet(2,3)][int]$TeamSize=2,
    [string]$Address,
    [ValidateRange(1,65535)][int]$Port=54373,
    [string]$Opening,
    [string]$Roster,
    [switch]$ChooseRoster,
    [switch]$Windowed
)
$ErrorActionPreference='Stop'
$private=Join-Path $PSScriptRoot 'private'
$client=Join-Path $private 'client'
$server=Join-Path $private 'server'
$game=Join-Path $client 'Battlerite.exe'
$hostExe=Join-Path $server 'MixedArenaHost.exe'
if(!(Test-Path -LiteralPath $game)){throw 'Run Install Team Arena.cmd before playing.'}
$rawAddress=$Address
if($Mode -eq 'Host'){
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
        else {Write-Host ('Local IPv4 addresses: '+($local -join ', '));$rawAddress=Read-Host 'Choose the private address your friends can reach'}
    }
} elseif(!$rawAddress){$rawAddress=Read-Host 'Paste the host invite'}
if($rawAddress -match '^BRA@([0-9.]+):([0-9]+)$'){$rawAddress=$Matches[1];$Port=[int]$Matches[2]}
$ip=[IPAddress]::Parse($rawAddress.Trim())
if($ip.AddressFamily -ne 'InterNetwork' -or $ip.Equals([IPAddress]::Any) -or $Port -lt 1 -or $Port -gt 65535){throw 'Use a reachable IPv4 address and UDP port.'}
$session=Join-Path $private ('sessions/team-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($session)
$arenaProcess=$null
try{
    if($Mode -eq 'Host'){
        if(![IPAddress]::IsLoopback($ip) -and $ip.IPAddressToString -notin $local){throw 'Choose an IPv4 address on this PC.'}
        $stock=(Get-Content -LiteralPath (Join-Path $private 'steam-source.txt') -Raw).Trim()
        $resolvedOpening=if($Opening){(Resolve-Path -LiteralPath $Opening).Path}else{'--local-opening'}
        if(!$Roster){
            if($TeamSize -eq 2){$Roster='Illaoi,Bakko,Thorn,Bakko'}
            else{$Roster='Illaoi,Bakko,Thorn,Bakko,Thorn,Thorn'}
            if($ChooseRoster){
                Write-Host "Each seat can play Ashka, Bakko, Freya, Poloma, Raigon, Sirius, Thorn, Ulric or Zander. Seat 1 can also play Illaoi."
                Write-Host "List all seats in join order. To equip a battlerite, add it to the name, for example Zander+StackedDeck."
                Write-Host "Press Enter for $Roster"
                $lineup=Read-Host "Choose your $($TeamSize*2) seats"
                if(![string]::IsNullOrWhiteSpace($lineup)){$Roster=$lineup.Trim()}
            }
        }
        $params=@(('"'+$client+'"'),('"'+$stock+'"'),('"'+$resolvedOpening+'"'),[string]($TeamSize*2),$ip.IPAddressToString,[string]$Port)
        $params+=($Roster -replace '\s','')
        $log=Join-Path $session 'host.log'
        $err=Join-Path $session 'host.err'
        $arenaProcess=Start-Process -FilePath $hostExe -WorkingDirectory $server -ArgumentList $params -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError $err
        $until=[DateTime]::UtcNow.AddSeconds(90)
        while(!(Select-String -LiteralPath $log -Pattern 'Waiting for' -Quiet)){
            if($arenaProcess.HasExited){throw (Get-Content -LiteralPath $err -Raw)}
            if([DateTime]::UtcNow -ge $until){throw "Private server did not start. See $log"}
            Start-Sleep -Milliseconds 200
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
            Write-Host "Send this private invite to your friends: $invite"
            Set-Content -LiteralPath (Join-Path $private 'team-invite.txt') -Value $invite -Encoding ASCII
        }
    }
    $player.WaitForExit()
} finally {
    if($arenaProcess -and !$arenaProcess.HasExited){$arenaProcess.Kill();$arenaProcess.WaitForExit()}
}
