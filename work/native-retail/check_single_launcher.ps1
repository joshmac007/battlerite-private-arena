param([Parameter(Mandatory)][string]$HostKit,[Parameter(Mandatory)][string]$JoinKit,
      [Parameter(Mandatory)][string]$Address,[Parameter(Mandatory)][string]$Evidence)
$ErrorActionPreference='Stop'
$server=Join-Path $HostKit 'private/server'
$null=New-Item -ItemType Directory -Path $Evidence -Force
$Evidence=(Resolve-Path -LiteralPath $Evidence).Path
Get-ChildItem -LiteralPath $server -File -Filter '*.dll' | ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination $Evidence}
$companion=Join-Path $Evidence 'QaCompanion.exe'
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$refs=@('VesperNet','MergedShared','MergedUnity') | ForEach-Object {"/r:"+(Join-Path $Evidence ($_+'.dll'))}
& $compiler /nologo ("/out:"+$companion) $refs (Join-Path $PSScriptRoot 'QaCompanion.cs')
if($LASTEXITCODE){throw 'Could not build the test companion'}
function Wait-Text($file,$pattern){
    for($i=0;$i -lt 300;$i++){
        if((Test-Path -LiteralPath $file) -and (Select-String -LiteralPath $file -Pattern $pattern -Quiet)){return}
        Start-Sleep -Milliseconds 200
    }
    throw "Missing '$pattern' in $file"
}
foreach($mode in 'Host','Join'){
    $child=$null
    $listener=$null
    $shell=$null
    $kit=if($mode -eq 'Host'){$HostKit}else{$JoinKit}
    $game=(Resolve-Path (Join-Path $kit 'private/client/Battlerite.exe')).Path
    $sessions=Join-Path $kit 'private/sessions'
    $before=@(Get-ChildItem -LiteralPath $sessions -Directory -ErrorAction SilentlyContinue | ForEach-Object FullName)
    $priorGames=@(Get-Process -Name Battlerite -ErrorAction SilentlyContinue | ForEach-Object Id)
    $helperLog=Join-Path $Evidence "$mode-companion.log"
    $hostLog=Join-Path $Evidence "$mode-server.log"
    try {
        if($mode -eq 'Join'){
            $listener=Start-Process (Join-Path $server 'NativeHealthHost.exe') -ArgumentList @('Training.clientreplay','--play-vesper','Vesper.json','--spawn-vesper','2243','--illaoi-duel','--independent','--listen',$Address,'--room-status') -WorkingDirectory $server -RedirectStandardOutput $hostLog -RedirectStandardError (Join-Path $Evidence 'Join-server.err') -WindowStyle Hidden -PassThru
            Wait-Text $hostLog 'Waiting'
            & (Join-Path $JoinKit 'private/server/NativeHealthHost.exe') --check-room $Address
            if($LASTEXITCODE -ne 5){throw 'Empty room did not report waiting for host'}
            $child=Start-Process $companion -ArgumentList $Address -RedirectStandardOutput $helperLog -WindowStyle Hidden -PassThru
            Wait-Text $helperLog 'Seat connected'
        }
        $targetAddress=if($mode -eq 'Join'){"BR1@$Address"}else{$Address}
        $cli=@('-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+(Join-Path $kit 'Play.ps1')+'"'),'-Mode',$mode,'-Address',$targetAddress,'-Windowed')
        if($mode -eq 'Host'){$cli+='-Illaoi'}
        $shell=Start-Process powershell.exe -ArgumentList $cli -WindowStyle Hidden -PassThru
        $session=$null
        for($i=0;$i -lt 100 -and !$session;$i++){
            $session=Get-ChildItem -LiteralPath $sessions -Directory -ErrorAction SilentlyContinue | Where-Object {$_.FullName -notin $before} | Select-Object -First 1
            if(!$session){Start-Sleep -Milliseconds 200}
        }
        if(!$session){throw 'The player launcher did not create its session'}
        $log=Join-Path $session.FullName 'client.log'
        Wait-Text $log 'Connected to '
        if($mode -eq 'Host'){
            $hostLog=Join-Path $session.FullName 'host.txt'
            Wait-Text $hostLog 'First player admitted'
            Wait-Text (Join-Path $kit 'private/last-invite.txt') ([regex]::Escape("BR1@$Address"))
            & (Join-Path $JoinKit 'Check connection.cmd') -Address "BR1@$Address"
            if($LASTEXITCODE -ne 0){throw 'Guest could not verify the open seat'}
            $mock=Join-Path $Evidence 'mismatched-kit'
            $null=New-Item -ItemType Directory -Force -Path "$mock/server","$mock/client/Battlerite","$mock/client/Battlerite_Data/Managed"
            foreach($name in 'NativeHealthHost.exe','VesperNet.dll','MergedShared.dll','MergedUnity.dll','UnityEngine.dll'){
                Copy-Item -LiteralPath (Join-Path $server $name) -Destination "$mock/server"
            }
            foreach($file in 'Battlerite/Gameplay.go.bin','Battlerite/NetworkStructure.bin','Battlerite_Data/Managed/MergedUnity.dll','Battlerite_Data/Managed/TrainingTrace.dll'){
                Set-Content -LiteralPath (Join-Path "$mock/client" $file) 'Different fixture'
            }
            & (Join-Path "$mock/server" 'NativeHealthHost.exe') --check-room $Address
            if($LASTEXITCODE -ne 3){throw 'Incompatible kit was not reported'}
            $child=Start-Process $companion -ArgumentList $Address -RedirectStandardOutput $helperLog -WindowStyle Hidden -PassThru
            Wait-Text $helperLog 'Seat connected'
        }
        $expected=if($mode -eq 'Host'){'peer=0 actor=200/1'}else{'peer=1 actor=202/1'}
        Wait-Text $hostLog "Control confirmed $expected"
        & (Join-Path $JoinKit 'private/server/NativeHealthHost.exe') --check-room $Address
        if($LASTEXITCODE -ne 4){throw 'Occupied room did not report full'}
        $match=(Select-String -LiteralPath $hostLog -Pattern "Control confirmed $expected" | Select-Object -First 1).Line
        "$mode launcher. $match. Native log $log" | Tee-Object -FilePath (Join-Path $Evidence "$mode-result.txt")
    } finally {
        $spawned=Get-Process -Name Battlerite -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $game -and $_.Id -notin $priorGames}
        foreach($app in $spawned){$null=$app.CloseMainWindow();if(!$app.WaitForExit(4000)){$app.Kill();$app.WaitForExit()}}
        foreach($proc in @($child,$listener)){if($proc -and !$proc.HasExited){$proc.Kill();$proc.WaitForExit()}}
        if($shell){$null=$shell.WaitForExit(5000)}
    }
}
& (Join-Path $JoinKit 'private/server/NativeHealthHost.exe') --check-room $Address
if($LASTEXITCODE -ne 2){throw 'Closed host did not report timeout'}
exit 0
