param([string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:ThornRegression.exe StockBakkoCombat.cs StockBakkoDefense.cs StockThornRules.cs StockThornCombat.cs StockThornVolley.cs ThornRegression.cs
    if($LASTEXITCODE){throw 'Thorn regression compile failed.'}
    & .\ThornRegression.exe $Game
    if($LASTEXITCODE){throw 'Thorn regression failed.'}
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:GuardRegression.exe StockBakkoCombat.cs StockBakkoRoom.cs StockBakkoDefense.cs StockThornRules.cs StockThornCombat.cs StockThornVolley.cs GuardRegression.cs
    if($LASTEXITCODE){throw 'Guard regression compile failed.'}
    & .\GuardRegression.exe $Game
    if($LASTEXITCODE){throw 'Guard regression failed.'}
}
finally{Pop-Location}
