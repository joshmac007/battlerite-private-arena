param([string]$Kit,[string]$Friend,[string]$Address,[string]$Evidence)
$ErrorActionPreference='Stop'
$server=Join-Path $Kit 'private/server'
$null=New-Item -ItemType Directory -Path $Evidence -Force
$log=Join-Path $Evidence 'join-host.txt'
$err=Join-Path $Evidence 'join-host.err'
$game=Join-Path $Friend 'private/client/Battlerite.exe'
$old=@(Get-Process -Name Battlerite -ErrorAction SilentlyContinue | ForEach-Object Id)
$service=Start-Process -FilePath (Join-Path $server 'NativeHealthHost.exe') -WorkingDirectory $server -ArgumentList @('Training.clientreplay','--play-vesper','Vesper.json','--spawn-vesper','2243','--independent','--illaoi-spar','--single','--listen',$Address) -RedirectStandardOutput $log -RedirectStandardError $err -WindowStyle Hidden -PassThru
$joining=$null
try{
    for($i=0;$i -lt 100;$i++){
        if($service.HasExited){throw (Get-Content $err -Raw)}
        if((Test-Path $log) -and (Select-String -LiteralPath $log -Pattern 'Waiting' -Quiet)){break}
        Start-Sleep -Milliseconds 100
    }
    $joining=Start-Process powershell.exe -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+(Join-Path $Friend 'Play.ps1')+'"'),'-Mode','Join','-Address',$Address,'-Windowed') -WindowStyle Hidden -PassThru
    for($i=0;$i -lt 180;$i++){
        if(Select-String -LiteralPath $log -Pattern 'Control confirmed peer=0 actor=200/1' -Quiet){Write-Output "Friend launcher connected to the private host at $Address and controlled Illaoi.";return}
        if($service.HasExited -or $joining.HasExited){throw 'Friend or host closed during startup'}
        Start-Sleep -Milliseconds 400
    }
    throw 'The joining copy did not acquire control'
}finally{
    $launched=Get-Process -Name Battlerite -ErrorAction SilentlyContinue | Where-Object {$old -notcontains $_.Id -and $_.Path -eq ([IO.Path]::GetFullPath($game))}
    foreach($app in $launched){$null=$app.CloseMainWindow();if(!$app.WaitForExit(3500)){$app.Kill();$app.WaitForExit()}}
    if(!$service.HasExited){$service.Kill();$service.WaitForExit()}
    if($joining){$null=$joining.WaitForExit(5000)}
}
