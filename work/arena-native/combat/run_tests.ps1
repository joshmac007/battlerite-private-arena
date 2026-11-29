$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $game = if ($args.Count) { $args[0] } else { 'D:\Steam\steamapps\common\Battlerite' }
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:StockBakkoRegression.exe StockBakkoCombat.cs StockBakkoDefense.cs StockBakkoRoom.cs StockBakkoRegression.cs
    if ($LASTEXITCODE) { throw "Compilation failed ($LASTEXITCODE)." }
    & .\StockBakkoRegression.exe $game
    if ($LASTEXITCODE) { throw "Regression failed ($LASTEXITCODE)." }
}
finally { Pop-Location }
