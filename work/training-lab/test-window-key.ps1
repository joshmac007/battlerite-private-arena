param([ValidateSet('Enter','Right','Space','Q','E','Escape','D','1','2','3','4','F','R')] [string]$Key,
      [int]$HoldMilliseconds=150, [int]$GameId=0, [string]$LabRoot=$PSScriptRoot)
$ErrorActionPreference = 'Stop'
$exe = Join-Path (Resolve-Path -LiteralPath $LabRoot).Path 'client\Battlerite.exe'
$game = @(Get-Process -Name Battlerite | Where-Object { $_.Path -eq $exe -and $_.MainWindowHandle -ne 0 -and (!$GameId -or $_.Id -eq $GameId) })
if ($game.Count -ne 1) { throw 'Expected one window for the lab copy.' }
if (-not ('TrainingTest.Window' -as [type])) {
    Add-Type -Namespace TrainingTest -Name Window -MemberDefinition @'
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool PostMessage(System.IntPtr window, uint msg, System.IntPtr key, System.IntPtr flags);
'@
}
$vk = @{Enter=13; Right=39; Space=32; Q=81; E=69; Escape=27; D=68; '1'=49; '2'=50; '3'=51; '4'=52; F=70; R=82}[$Key]
$scan = @{Enter=0x1c; Right=0x4d; Space=0x39; Q=0x10; E=0x12; Escape=1; D=0x20; '1'=2; '2'=3; '3'=4; '4'=5; F=0x21; R=0x13}[$Key]
$down = ($scan -shl 16) -bor 1
$up = $down -bor -1073741824
$window = $game[0].MainWindowHandle
if (-not [TrainingTest.Window]::PostMessage($window,256,[IntPtr]$vk,[IntPtr]$down)) { throw 'Key down failed' }
Start-Sleep -Milliseconds $HoldMilliseconds
if (-not [TrainingTest.Window]::PostMessage($window,257,[IntPtr]$vk,[IntPtr]$up)) { throw 'Key up failed' }
