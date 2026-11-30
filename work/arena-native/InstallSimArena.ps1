param([string]$SteamInstall)
# Sim Arena installer: the private client (shared Install.ps1 flow, its own folder) plus the data-driven sim host in
# private/server-sim (kit-sim/MixedArenaHost.exe + DataHost.*.dll, next to the private client's runtime DLLs).
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'PrivateEndpoints.ps1')
$private=Join-Path $PSScriptRoot 'private'
if(!(Test-Path -LiteralPath (Join-Path $private 'client/Battlerite.exe'))){
    & (Join-Path $PSScriptRoot 'Install.ps1') -SteamInstall $SteamInstall -JoinOnly
}
# Retail v410 enables Unity PlayerSettings.forceSingleInstance; local test players need several clients on one PC.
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
$server=Join-Path $private 'server'
if(!(Test-Path -LiteralPath (Join-Path $server 'VesperNet.dll'))){throw 'Private client dependencies are missing.'}
$sim=Join-Path $private 'server-sim'
$null=New-Item -ItemType Directory -Force -Path $sim
foreach($file in Get-ChildItem -LiteralPath $server -Filter '*.dll'){Copy-Item -LiteralPath $file.FullName -Destination $sim -Force}
foreach($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'kit-sim') -File){
    $target=Join-Path $sim $file.Name
    if((Test-Path -LiteralPath $target) -and (Get-PrivateFileDigest $target) -eq (Get-PrivateFileDigest $file.FullName)){continue}
    Copy-Item -LiteralPath $file.FullName -Destination $target -Force
}
$hashes=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'kit-sim/hashes.json') -Raw | ConvertFrom-Json
foreach($item in $hashes.psobject.Properties){
    if((Get-PrivateFileDigest (Join-Path $sim $item.Name)) -ne $item.Value){throw "Sim host file did not install correctly: $($item.Name)"}
}
Write-Output 'Sim Arena is installed. The host opens Host 1v1.cmd, Host 2v2.cmd or Host 3v3.cmd. Friends open Join Sim Arena.cmd.'
