$w=(Resolve-Path work/team-arena).Path
$lab=(Resolve-Path work/training-lab).Path
$ids=@(26308,20176,1792,25152,4348,21144)
$ws=New-Object -ComObject WScript.Shell
$state=(Get-ChildItem "$w/editor/multiplayer-runs/388*/state.json").FullName
function Hit($seat,$key){
$g=$ids[$seat];$null=$ws.AppActivate($g)
Start-Sleep -Milliseconds 130
& "$lab/test-window-key.ps1" $key -GameId $g -LabRoot "$w/editor" -HoldMilliseconds 135
Start-Sleep -Milliseconds 110
}
$counter=0
$deadline=(Get-Date).AddMinutes(4)
while((Get-Date) -lt $deadline){
$s=Get-Content $state -Raw | ConvertFrom-Json
if($s.phase -eq 'finished'){Write-Output "Match won, round $($s.round)";exit 0}
if($s.phase -ne 'fight'){Start-Sleep -Milliseconds 500;continue}
$team=if($s.round -eq 2){1}else{0}
foreach($f in $s.players){
if($f.hp -le 0){continue}
if(($f.seat%2) -eq $team){
$key=if($f.marks -ge 3){'F'}elseif(($counter%5 -eq 2) -and ($f.champion -in @('vesper','jade','ashka','nacre'))){'2'}else{'1'}
Hit $f.seat $key
}elseif($counter%5 -eq 1){Hit $f.seat '1'}
}
$counter++
}
throw 'Match did not finish'
