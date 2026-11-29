param([Parameter(Mandatory=$true)][string]$Compiler)
$ErrorActionPreference = 'Stop'
$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$managed = Join-Path $PSScriptRoot 'client\Battlerite_Data\Managed'
$source = Join-Path $PSScriptRoot 'source'
$assembly = Join-Path $PSScriptRoot 'mod\OfflineTraining.dll'
$files = @(Get-ChildItem -LiteralPath $source -File -Filter '*.cs' | ForEach-Object FullName)
$references = @('mscorlib.dll','System.dll','System.Core.dll','UnityEngine.dll','UnityEngine.UI.dll') | ForEach-Object {
    '/r:' + (Resolve-Path -LiteralPath (Join-Path $managed $_)).Path
}
& $compilerPath /noconfig /nologo /target:library /nostdlib "/out:$assembly" @references @files
if ($LASTEXITCODE -ne 0) { throw 'Client compilation failed.' }
Copy-Item -LiteralPath $assembly -Destination (Join-Path $managed 'OfflineTraining.dll') -Force
Write-Output 'Installed the rebuilt assembly in the private game copy.'
