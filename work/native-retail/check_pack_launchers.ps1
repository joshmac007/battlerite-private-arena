param([Parameter(Mandatory)][string]$Kit,[Parameter(Mandatory)][string]$Address,[string]$JoinKit=$Kit,[switch]$Illaoi,[switch]$Solo)
$ErrorActionPreference='Stop'
$gamePath=(Resolve-Path -LiteralPath (Join-Path $Kit 'private/client/Battlerite.exe')).Path
$joinPath=(Resolve-Path -LiteralPath (Join-Path $JoinKit 'private/client/Battlerite.exe')).Path
$clientsBefore=@(Get-Process -Name Battlerite -ErrorAction SilentlyContinue | ForEach-Object Id)
$sessions=Join-Path $Kit 'private/sessions'
$before=@(Get-ChildItem -LiteralPath $sessions -Directory -ErrorAction SilentlyContinue | ForEach-Object FullName)
function OpenMode($mode,$extra){
    $launch=Join-Path $(if($mode -eq 'Join'){$JoinKit}else{$Kit}) 'Play.ps1'
    $params=@('-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+$launch+'"'),'-Mode',$mode,'-Address',$Address,'-Windowed')
    if($extra){$params+=$extra}
    Start-Process powershell.exe -ArgumentList $params -WindowStyle Hidden -PassThru
}
$hostMode=if($Solo){'Solo'}else{'Host'}
$extra=if($Illaoi){'-Illaoi'}elseif(!$Solo){'-Duel'}
$hostCmd=OpenMode $hostMode $extra
$joinCmd=$null
try{
    for($i=0;$i -lt 100;$i++){
        $session=Get-ChildItem -LiteralPath $sessions -Directory -ErrorAction SilentlyContinue | Where-Object {$before -notcontains $_.FullName} | Select-Object -First 1
        if($session){
            $hostLog=Join-Path $session.FullName 'host.txt'
            if((Test-Path $hostLog) -and (Select-String -LiteralPath $hostLog -Pattern 'Waiting' -Quiet)){break}
        }
        if($hostCmd.HasExited){throw 'Host launcher exited before accepting players.'}
        Start-Sleep -Milliseconds 200
    }
    if(!$hostLog -or !(Test-Path $hostLog)){throw 'Host never opened its listener.'}
    if(!$Solo){
        # On a one-PC two-client check, finish starting the host's graphics
        # client first and preserve the host's first-seat champion assignment.
        $localClientLog=Join-Path $session.FullName 'client.log'
        for($i=0;$i -lt 180;$i++){
            if((Test-Path -LiteralPath $localClientLog) -and (Select-String -LiteralPath $localClientLog -Pattern 'JoiningMatchPopup' -Quiet)){break}
            if($hostCmd.HasExited){throw 'Host client exited during startup.'}
            Start-Sleep -Milliseconds 250
        }
        $joinCmd=OpenMode 'Join' $null
    }
    for($i=0;$i -lt 225;$i++){
        $evidence=(Get-Content -LiteralPath $hostLog -Raw)
        if($evidence -match 'Control confirmed peer=0 actor=200/1' -and ($Solo -or $evidence -match 'Control confirmed peer=1 actor=202/1')){
            if($Solo){Write-Output ("Solo launcher confirmed control of actor 200. "+$hostLog)}
            else{Write-Output ("Normal Host Duel and Join launchers assigned both players on "+$Address+". "+$hostLog)}
            return
        }
        if(($joinCmd -and $joinCmd.HasExited) -or $hostCmd.HasExited){throw 'A launcher exited before controls were assigned.'}
        Start-Sleep -Milliseconds 400
    }
    throw 'Native control confirmations did not arrive for both players.'
}finally{
    $spawned=Get-Process -Name Battlerite -ErrorAction SilentlyContinue | Where-Object {
        $clientsBefore -notcontains $_.Id -and $_.Path -in @($gamePath,$joinPath)
    }
    foreach($app in $spawned){$null=$app.CloseMainWindow()}
    foreach($app in $spawned){if(!$app.WaitForExit(4000)){$app.Kill();$app.WaitForExit()}}
    if($joinCmd){$null=$joinCmd.WaitForExit(5000)}
    $null=$hostCmd.WaitForExit(5000)
}
