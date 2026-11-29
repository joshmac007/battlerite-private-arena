$w=(Resolve-Path work/team-arena).Path
$lab=(Resolve-Path work/training-lab).Path
$ids=@(16900,28108,27412,14312,29000,17500)
$ws=New-Object -ComObject WScript.Shell
$state="C:\Users\joshm\Documents\Codex\2026-11-25\i-wa\work\team-arena\editor\multiplayer-runs\697ac1621c8e44e28881a837fd471aa8/state.json"
function Hit($seat,$key){
$g=$ids[$seat];$null=$ws.AppActivate($g)
Start-Sleep -Milliseconds 130
& "$lab/test-window-key.ps1" $key -GameId $g -LabRoot $(if($seat -eq 3){"$w/release-test"}else{"$w/editor"}) -HoldMilliseconds 135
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

