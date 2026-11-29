param([ValidateSet('Solo','Host','Join','Check')][string]$Mode='Solo',[string]$Address,[string]$InviteAddress,
    [string]$PlayerOneRites,[string]$PlayerTwoRites,[switch]$Sparring,[switch]$Duel,[switch]$Windowed,[switch]$Illaoi)
$ErrorActionPreference='Stop'
$private=Join-Path $PSScriptRoot 'private'
$client=Join-Path $private 'client'
$server=Join-Path $private 'server'
if(!(Test-Path -LiteralPath (Join-Path $client 'Battlerite.exe'))){throw 'Run Install.cmd first.'}
if($Mode -eq 'Solo'){$Address='127.0.0.1'}
if($Illaoi -and ($Mode -eq 'Join' -or $Sparring -or $Duel)){throw 'Choose Illaoi with Solo or Host mode.'}
$hostIPs=@()
if($Mode -eq 'Host'){
    $hostIPs=@(foreach($adapter in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()){
        if($adapter.OperationalStatus -ne 'Up'){continue}
        foreach($unicast in $adapter.GetIPProperties().UnicastAddresses){
            $candidate=$unicast.Address
            if($candidate.AddressFamily -eq 'InterNetwork' -and $candidate.IPAddressToString -notmatch '^(169\.254\.|127\.)'){
                [pscustomobject]@{Name=$adapter.Name;IP=$candidate.IPAddressToString}
            }
        }
    })
}
if(!$Address){
    if($Mode -eq 'Host'){
        if($hostIPs.Count -eq 1){$Address=$hostIPs[0].IP}
        else{
            foreach($adapter in $hostIPs){Write-Output ("{0}  {1}" -f $adapter.IP,$adapter.Name)}
            $Address=Read-Host 'Address for the private match'
        }
    }else{$Address=Read-Host "Paste the host's invite or IPv4 address"}
}
$Address=$Address.Trim()
$fromInvite=$Address.StartsWith('BR1@',[StringComparison]::OrdinalIgnoreCase)
if($fromInvite){$Address=$Address.Substring(4)}
$ip=[Net.IPAddress]::Parse($Address)
if($ip.AddressFamily -ne 'InterNetwork' -or $ip.Equals([Net.IPAddress]::Any)){throw 'Enter a specific IPv4 address.'}
if($Mode -eq 'Host' -and !([Net.IPAddress]::IsLoopback($ip) -or ($hostIPs.IP -contains $ip.IPAddressToString))){throw 'Host address must belong to this PC.'}
$advertise=$ip
if($InviteAddress){
    $advertise=[Net.IPAddress]::Parse($InviteAddress)
    if($Mode -ne 'Host' -or $advertise.AddressFamily -ne 'InterNetwork' -or $advertise.Equals([Net.IPAddress]::Any)){throw 'InviteAddress must be a reachable host IPv4 address for Host mode.'}
}
if($Mode -eq 'Check' -or ($Mode -eq 'Join' -and $fromInvite)){
    & (Join-Path $server 'NativeHealthHost.exe') --check-room $ip.IPAddressToString
    if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
    if($Mode -eq 'Check'){return}
}
$gameHost=$null
try {
    $session=Join-Path $private ('sessions/'+[guid]::NewGuid().ToString('N'))
    $null=New-Item -ItemType Directory -Path $session -Force
    if($Mode -ne 'Join'){
        $loadouts=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Loadouts.json') -Raw | ConvertFrom-Json
        $vesperRites=@('Aftertone','Quickstep','Long Memory','Passing Note')
        $firstChoices=$vesperRites
        if($Illaoi){
            $firstChoices=@('Long Reach','Riptide','Stoneheart','Aftershock')
            if(!$PSBoundParameters.ContainsKey('PlayerOneRites')){
                if($loadouts.PSObject.Properties['Illaoi']){$PlayerOneRites=$loadouts.Illaoi -join ','}
                else{$PlayerOneRites='Long Reach,Stoneheart'}
            }
        }elseif(!$PSBoundParameters.ContainsKey('PlayerOneRites')){$PlayerOneRites=$loadouts.PlayerOne -join ','}
        if(!$PlayerTwoRites){$PlayerTwoRites=$loadouts.PlayerTwo -join ','}
        if(!(Test-Path -LiteralPath (Join-Path $server 'Training.clientreplay'))){throw 'The match host requires the supported local Training bootstrap recording.'}
        $arguments=@('Training.clientreplay','--play-vesper','Vesper.json','--spawn-vesper','2243')
        foreach($pick in ($PlayerOneRites -split ',')){if($pick -and $pick -notin $firstChoices){throw "Unknown first-player battlerite $pick"}}
        foreach($pick in ($PlayerTwoRites -split ',')){if($pick -and $pick -notin $vesperRites){throw "Unknown Vesper battlerite $pick"}}
        if($PlayerOneRites){$arguments+=@('--rites-1',('"'+$PlayerOneRites+'"'))}
        if($Sparring){$arguments+='--sparring'}
        if($Illaoi){
            if($Mode -eq 'Solo'){$arguments+='--illaoi-spar'}else{$arguments+='--illaoi-duel'}
        }
        if($Duel){
            if($Mode -ne 'Host' -or $Sparring){throw 'Choose Host mode for a two-player duel.'}
            $arguments+='--duel'
        }
        if($Mode -eq 'Solo'){$arguments+='--single'}
        else {
            $arguments+=@('--independent','--listen',$ip.IPAddressToString,'--room-status')
            if($PlayerTwoRites){$arguments+=@('--rites-2',('"'+$PlayerTwoRites+'"'))}
        }
        $log=Join-Path $session 'host.txt'
        $errors=Join-Path $session 'host.err'
        $gameHost=Start-Process -FilePath (Join-Path $server 'NativeHealthHost.exe') -WorkingDirectory $server -ArgumentList $arguments -RedirectStandardOutput $log -RedirectStandardError $errors -WindowStyle Hidden -PassThru
        for($i=0;$i -lt 100;$i++){
            if($gameHost.HasExited){throw ('Host could not start. '+(Get-Content -LiteralPath $errors -Raw))}
            if((Test-Path $log) -and (Select-String -LiteralPath $log -Pattern 'Waiting' -Quiet)){break}
            Start-Sleep -Milliseconds 100
        }
        if(!(Select-String -LiteralPath $log -Pattern 'Waiting' -Quiet)){throw "The private host did not open UDP 54322. See $errors"}
    }
    $clientArgs=@('-autoConn','-gameIp',$ip.IPAddressToString,'-gamePort','54322','-vesperTrainingProfile','-gamedatapath',('"'+(Join-Path $client 'Battlerite')+'"'),'-logFile',('"'+(Join-Path $session 'client.log')+'"'))
    if($Windowed){$clientArgs+=@('-screen-fullscreen','0','-screen-width','960','-screen-height','540')}
    $game=Start-Process -FilePath (Join-Path $client 'Battlerite.exe') -WorkingDirectory $client -ArgumentList $clientArgs -PassThru
    if($Mode -eq 'Host'){
        Write-Output 'Waiting for your game to take the first seat...'
        while(!$game.HasExited -and !$gameHost.HasExited){
            if(Select-String -LiteralPath $log -SimpleMatch 'First player admitted.' -Quiet){
                $invite="BR1@$($advertise.IPAddressToString)"
                $note=Join-Path $private 'last-invite.txt'
                Set-Content -LiteralPath $note -Value $invite -Encoding ASCII
                Write-Output "Friend invite: $invite"
                Write-Output "Paste this in Join.cmd on the other PC. A copy is in $note"
                break
            }
            Start-Sleep -Milliseconds 250
        }
        if($gameHost.HasExited -and !$game.HasExited){throw "Private host exited. See $errors"}
    }
    $game.WaitForExit()
}finally{
    if($gameHost -and !$gameHost.HasExited){$gameHost.Kill();$gameHost.WaitForExit()}
}
