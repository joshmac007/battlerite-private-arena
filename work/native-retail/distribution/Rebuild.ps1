param([switch]$Data,[switch]$Client,[string]$SteamInstall)
$ErrorActionPreference='Stop'
$server=Join-Path $PSScriptRoot 'private/server'
if(!(Test-Path -LiteralPath (Join-Path $server 'MergedUnity.dll'))){throw 'Install the private kit first.'}
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if(!(Test-Path -LiteralPath $compiler)){$compiler=Join-Path $env:SystemRoot 'Microsoft.NET/Framework/v4.0.30319/csc.exe'}
$sources=@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Source/Host') -Filter '*.cs' -File | ForEach-Object FullName)
$stage=Join-Path $server ('build-'+[guid]::NewGuid().ToString('N')+'.exe')
& $compiler '/nologo' '/optimize+' ("/out:"+$stage) ("/r:"+(Join-Path $server 'VesperNet.dll')) ("/r:"+(Join-Path $server 'MergedUnity.dll')) ("/r:"+(Join-Path $server 'MergedShared.dll')) '/r:System.Web.Extensions.dll' $sources
if($LASTEXITCODE -ne 0){throw 'Host compilation failed.'}
$dst=Join-Path $server 'NativeHealthHost.exe'
$backup=Join-Path $server ('previous-'+[guid]::NewGuid().ToString('N')+'.exe')
[IO.File]::Replace($stage,$dst,$backup)
Remove-Item -LiteralPath $backup
Copy-Item -LiteralPath $dst -Destination (Join-Path $PSScriptRoot 'kit/NativeHealthHost.exe') -Force
if($Data){
    $dataFiles=@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Source/Data') -Filter '*.cs' -File | ForEach-Object FullName)
    & $compiler '/nologo' '/optimize+' ("/out:"+(Join-Path $PSScriptRoot 'kit/BuildVesper.exe')) $dataFiles
    if($LASTEXITCODE -ne 0){throw 'Champion metadata builder compilation failed.'}
}
if($Client){
    $managed=Join-Path $PSScriptRoot 'private/client/Battlerite_Data/Managed'
    $refs=@('mscorlib','System','System.Core','UnityEngine') | ForEach-Object {'/r:'+(Join-Path $managed ($_.ToString()+'.dll'))}
    $refs+=('/r:'+(Join-Path $server 'MergedUnity.dll'))
    $refs+=('/r:'+(Join-Path $server 'MergedShared.dll'))
    $clientFiles=@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Source/Client') -Filter '*.cs' -File | ForEach-Object FullName)
    & $compiler '/nologo' '/noconfig' '/nostdlib' '/target:library' ("/out:"+(Join-Path $PSScriptRoot 'kit/TrainingTrace.dll')) $refs $clientFiles
    if($LASTEXITCODE -ne 0){throw 'Private presentation compilation failed.'}
}
if($Data -or $Client){ & (Join-Path $PSScriptRoot 'Update.ps1') -SteamInstall $SteamInstall -KeepArt }
Write-Output 'Private host rebuilt from Source/Host.'
