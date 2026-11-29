param([string]$SteamInstall,[switch]$KeepArt)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'PrivateEndpoints.ps1')
$privateDir=Join-Path $PSScriptRoot 'private'
$gameDir=Join-Path $privateDir 'client'
$server=Join-Path $privateDir 'server'
$kit=Join-Path $PSScriptRoot 'kit'
$base=Join-Path $server 'MergedUnity.dll'
if(!(Test-Path -LiteralPath $base)){throw 'Install the private kit before updating it.'}
$expected=(Get-Content (Join-Path $kit 'hashes.json') -Raw | ConvertFrom-Json).'Battlerite_Data/Managed/MergedUnity.dll'
if((Get-PrivateFileDigest $base) -ne $expected){throw 'Private server reference differs from the target game build.'}
$scratch=Join-Path $privateDir ('update-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -Path $scratch -ItemType Directory
$managed=Join-Path $gameDir 'Battlerite_Data/Managed'
$changes=New-Object System.Collections.Generic.List[object]
function StageFile($source,$destination){
    $id=$changes.Count.ToString()
    $staged=Join-Path $scratch ($id+'.new')
    Copy-Item -LiteralPath $source -Destination $staged
    $changes.Add([pscustomobject]@{New=$staged;Dst=$destination;Backup=(Join-Path $scratch ($id+'.previous'));Existed=(Test-Path -LiteralPath $destination)})
}
try{
    $sourceNote=Join-Path $privateDir 'steam-source.txt'
    if(!$SteamInstall -and (Test-Path -LiteralPath $sourceNote)){$SteamInstall=(Get-Content $sourceNote -Raw).Trim()}
    if(!$SteamInstall){$SteamInstall=(Read-Host 'Path to the original Battlerite Steam install').Trim('"')}
    $ipFile=Join-Path $scratch 'ip.sjson'
    Write-PrivateEndpoints (Join-Path $SteamInstall 'ip.sjson') $gameDir $ipFile
    StageFile $ipFile (Join-Path $gameDir 'ip.sjson')
    Copy-Item -LiteralPath (Join-Path $kit 'BuildVesper.exe') -Destination $scratch
    & (Join-Path $scratch 'BuildVesper.exe') $SteamInstall
    if($LASTEXITCODE -ne 0){throw 'Could not build updated champion data from the retail files.'}
    foreach($file in 'Gameplay.go.bin','NetworkStructure.bin','Localization/English.ini'){
        StageFile (Join-Path (Join-Path $scratch 'Vesper native data/Battlerite') $file) (Join-Path (Join-Path $gameDir 'Battlerite') $file)
    }
    $patched=Join-Path $scratch 'patched.dll'
    & (Join-Path $kit 'ObserveTraining.exe') $base (Join-Path $kit 'TrainingTrace.dll') $patched
    if($LASTEXITCODE -ne 0){throw 'Could not prepare the updated client.'}
    StageFile $patched (Join-Path $managed 'MergedUnity.dll')
    StageFile (Join-Path $kit 'TrainingTrace.dll') (Join-Path $managed 'TrainingTrace.dll')
    foreach($name in 'VesperNet.dll','NativeHealthHost.exe'){StageFile (Join-Path $kit $name) (Join-Path $server $name)}
    $art=Join-Path $kit 'VesperArt'
    if(!$KeepArt){
        foreach($f in Get-ChildItem -LiteralPath $art -File -Recurse){
            StageFile $f.FullName (Join-Path (Join-Path $gameDir 'VesperArt') $f.FullName.Substring($art.Length+1))
        }
    }
    $done=0
    try{
        foreach($c in $changes){
            if($c.Existed){[IO.File]::Replace($c.New,$c.Dst,$c.Backup)}else{
                $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($c.Dst))
                [IO.File]::Move($c.New,$c.Dst)
            }
            $done++
        }
    }catch{
        for($i=$done-1;$i -ge 0;$i--){
            $c=$changes[$i]
            if($c.Existed){[IO.File]::Replace($c.Backup,$c.Dst,$c.New)}else{[IO.File]::Move($c.Dst,$c.New)}
        }
        throw
    }
    Write-Output 'Updated the private game client, champion art and host.'
}finally{
    $checked=(Resolve-Path -LiteralPath $scratch).Path
    if((Split-Path $checked).Equals((Resolve-Path $privateDir).Path,[StringComparison]::OrdinalIgnoreCase) -and (Split-Path $checked -Leaf) -match '^update-[0-9a-f]{32}$'){Remove-Item -LiteralPath $checked -Recurse -Force}
}
