param([string]$SteamInstall)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'PrivateEndpoints.ps1')
$private=Join-Path $PSScriptRoot 'private'
if(!(Test-Path -LiteralPath (Join-Path $private 'client/Battlerite.exe'))){
    & (Join-Path $PSScriptRoot 'Install.ps1') -SteamInstall $SteamInstall -JoinOnly
}
# In retail v410 the serialized Unity PlayerSettings.forceSingleInstance is
# enabled. Simulated friends need independent players on the same Windows PC.
$client=Join-Path $private 'client'
$data=Join-Path $client 'Battlerite_Data'
$settings=Join-Path $data 'globalgamemanagers'
foreach($path in @($private,$client,$data,$settings)){
    if((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint){
        throw "Expected a physical private installation at $path."
    }
}
$original='128E91B3555654FC16C4A5E951417B28BC43AFAD90215EA70274B0EE82F5B9D9'
$multiple='89038D526FDCE2C00E5F9E5BC3BECAF97CC8AA8C187588AB60A07FC7483C70F3'
$digest=Get-PrivateFileDigest $settings
if($digest -eq $original){
    $copy=[IO.File]::ReadAllBytes($settings)
    $copy[4301]=0
    $pending=Join-Path $data ('settings-'+[guid]::NewGuid().ToString('N')+'.tmp')
    try {
        [IO.File]::WriteAllBytes($pending,$copy)
        if((Get-PrivateFileDigest $pending) -ne $multiple){throw 'Unexpected Unity player settings.'}
        [IO.File]::Replace($pending,$settings,[System.Management.Automation.Language.NullString]::Value)
    } finally {
        if(Test-Path -LiteralPath $pending){Remove-Item -LiteralPath $pending}
    }
} elseif($digest -ne $multiple){throw 'Unrecognized Unity player settings. Extract the kit to a fresh folder and install there.'}
$exe=Join-Path $PSScriptRoot 'kit/MixedArenaHost.exe'
$server=Join-Path $private 'server'
if(!(Test-Path -LiteralPath (Join-Path $server 'VesperNet.dll'))){throw 'Private client dependencies are missing.'}
$installedHost=Join-Path $server 'MixedArenaHost.exe'
if(!(Test-Path -LiteralPath $installedHost -PathType Leaf)){
    Copy-Item -LiteralPath $exe -Destination $installedHost
} elseif((Get-PrivateFileDigest $installedHost) -ne (Get-PrivateFileDigest $exe)){
    $stagedHost=Join-Path $server ('host-'+[guid]::NewGuid().ToString('N')+'.tmp')
    try {
        Copy-Item -LiteralPath $exe -Destination $stagedHost
        [IO.File]::Replace($stagedHost,$installedHost,[System.Management.Automation.Language.NullString]::Value)
    } finally {
        if(Test-Path -LiteralPath $stagedHost){Remove-Item -LiteralPath $stagedHost}
    }
}
Write-Output 'Team Arena is installed. The host opens Host 2v2.cmd or Host 3v3.cmd. Friends open Join Team Arena.cmd.'
