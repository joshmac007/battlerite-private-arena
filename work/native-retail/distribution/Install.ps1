param([Parameter(Position=0)][string]$SteamInstall,[string]$Recording,[switch]$JoinOnly)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'PrivateEndpoints.ps1')
if(!$SteamInstall){
    $steam=(Get-ItemProperty -LiteralPath 'HKCU:/Software/Valve/Steam' -ErrorAction SilentlyContinue).SteamPath
    if(!$steam -and ${env:ProgramFiles(x86)}){$steam=Join-Path ${env:ProgramFiles(x86)} 'Steam'}
    $found=@()
    if($steam){
        $libraries=@($steam)
        $list=Join-Path $steam 'steamapps/libraryfolders.vdf'
        if(Test-Path -LiteralPath $list){
            foreach($line in [IO.File]::ReadAllLines($list)){
                if($line -match '^\s*"(?:path|\d+)"\s+"([^"]+)"\s*$'){$libraries+=$Matches[1].Replace('\\','\')}
            }
        }
        foreach($library in $libraries){
            $apps=Join-Path $library 'steamapps'
            $manifest=Join-Path $apps 'appmanifest_504370.acf'
            if(!(Test-Path -LiteralPath $manifest)){continue}
            $meta=[IO.File]::ReadAllText($manifest)
            if($meta -match '"buildid"\s+"25058153"' -and $meta -match '"installdir"\s+"([^"]+)"'){
                $candidate=Join-Path (Join-Path $apps 'common') $Matches[1]
                if(Test-Path -LiteralPath (Join-Path $candidate 'Battlerite.exe')){$found+=(Resolve-Path -LiteralPath $candidate).Path}
            }
        }
    }
    $found=@($found|Select-Object -Unique)
    if($found.Count -eq 1){$SteamInstall=$found[0];Write-Output "Found Battlerite at $SteamInstall"}
    else{$SteamInstall=(Read-Host 'Path to the Battlerite folder in steamapps\common').Trim('"')}
}
$stock=(Resolve-Path -LiteralPath $SteamInstall).Path.TrimEnd('\')
$rootPath=(Resolve-Path -LiteralPath $PSScriptRoot).Path.TrimEnd('\')
if(($rootPath+'\').StartsWith($stock+'\',[StringComparison]::OrdinalIgnoreCase) -or ($stock+'\').StartsWith($rootPath+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Extract the kit outside the Steam installation.'}
$manifest=Join-Path (Split-Path (Split-Path $stock)) 'appmanifest_504370.acf'
if((Get-Content -LiteralPath $manifest -Raw) -notmatch '"buildid"\s+"25058153"'){throw 'This kit requires Battlerite build 25058153.'}
$hashes=Get-Content (Join-Path $rootPath 'kit/hashes.json') -Raw | ConvertFrom-Json
foreach($item in $hashes.psobject.Properties){
    if((Get-PrivateFileDigest (Join-Path $stock $item.Name)) -ne $item.Value){throw "Unexpected retail file: $($item.Name)"}
}
$target=Join-Path $rootPath 'private'
if(Test-Path -LiteralPath $target){throw 'Already installed. To apply an updated ZIP extracted here, run Update.cmd.'}
$stage=Join-Path $rootPath ('setup-'+[guid]::NewGuid().ToString('N'))
$payload=Join-Path $stage 'private'
$client=Join-Path $payload 'client'
$server=Join-Path $payload 'server'
try {
$null=New-Item -ItemType Directory -Path $client,$server
foreach($folder in 'Battlerite','Battlerite_Data','bundles'){
    & robocopy (Join-Path $stock $folder) (Join-Path $client $folder) /E /R:1 /W:1 /XD ClientReplays cache /XF '*.log' /NFL /NDL /NJH /NJS /NP
    if($LASTEXITCODE -ge 8){throw "Copy failed for $folder"}
}
foreach($file in 'Battlerite.exe','ip.sjson','licenses.txt'){Copy-Item -LiteralPath (Join-Path $stock $file) -Destination $client}
# Generate file URLs for the final location after the staging directory moves.
$ipFile=Join-Path $client 'ip.sjson'
Write-PrivateEndpoints (Join-Path $stock 'ip.sjson') $client $ipFile (Join-Path $target 'client')
Set-Content -LiteralPath (Join-Path $client 'steam_appid.txt') -Encoding ASCII -Value '504370'
$managed=Join-Path $client 'Battlerite_Data/Managed'
$tool=Join-Path $rootPath 'kit'
Copy-Item -LiteralPath (Join-Path $tool 'BuildVesper.exe') -Destination $stage
& (Join-Path $stage 'BuildVesper.exe') $client
if($LASTEXITCODE -ne 0){throw 'Could not build the private champion registry.'}
$game=Join-Path $client 'Battlerite'
$recipe=Join-Path $stage 'Vesper native data/Battlerite'
foreach($file in 'Gameplay.go.bin','NetworkStructure.bin','Localization/English.ini'){
    Copy-Item -LiteralPath (Join-Path $recipe $file) -Destination (Join-Path $game $file) -Force
}
foreach($name in 'NativeHealthHost.exe','VesperNet.dll','Vesper.json'){Copy-Item -LiteralPath (Join-Path $tool $name) -Destination $server}
foreach($file in Get-ChildItem -LiteralPath $managed -Filter '*.dll'){
    if($file.Name -notmatch '^(mscorlib|Mono\.|System\.|System\.dll|I18N|Microsoft\.)'){
        Copy-Item -LiteralPath $file.FullName -Destination $server
    }
}
if(!$Recording){$Recording=Join-Path $stock 'Battlerite/ClientReplays/261126-032744.clientreplay'}
if(!$JoinOnly -and (Test-Path -LiteralPath $Recording)){
    if((Get-PrivateFileDigest $Recording) -ne '67D24BCD6C0558F84C20842FA62E84D89885EC7DFD85B9A3DFA29763DFA79B60'){throw 'Unrecognized Training bootstrap recording.'}
    Copy-Item -LiteralPath $Recording -Destination (Join-Path $server 'Training.clientreplay')
}
& (Join-Path $tool 'ObserveTraining.exe') (Join-Path $managed 'MergedUnity.dll') (Join-Path $tool 'TrainingTrace.dll') (Join-Path $stage 'MergedUnity.private.dll')
if($LASTEXITCODE -ne 0){throw 'Could not configure the private client.'}
Copy-Item -LiteralPath (Join-Path $stage 'MergedUnity.private.dll') -Destination (Join-Path $managed 'MergedUnity.dll') -Force
Copy-Item -LiteralPath (Join-Path $tool 'TrainingTrace.dll') -Destination $managed
Copy-Item -LiteralPath (Join-Path $tool 'VesperArt') -Destination $client -Recurse
Set-Content -LiteralPath (Join-Path $payload 'steam-source.txt') -Value $stock -Encoding UTF8
$resolvedPayload=(Resolve-Path -LiteralPath $payload).Path
if(!(Split-Path $resolvedPayload).Equals($stage,[StringComparison]::OrdinalIgnoreCase) -or !((Split-Path $stage).Equals($rootPath,[StringComparison]::OrdinalIgnoreCase))){throw 'Unexpected installation staging path.'}
Move-Item -LiteralPath $resolvedPayload -Destination $target
} finally {
    if(Test-Path -LiteralPath $stage){
        $checked=(Resolve-Path -LiteralPath $stage).Path
        if((Split-Path $checked).Equals($rootPath,[StringComparison]::OrdinalIgnoreCase) -and (Split-Path $checked -Leaf) -match '^setup-[0-9a-f]{32}$'){Remove-Item -LiteralPath $checked -Recurse -Force}
    }
}
Write-Output "Private client ready in $target"
Write-Output 'To play as a guest, open Join.cmd and paste the invite from your host.'
if(!(Test-Path (Join-Path $target 'server/Training.clientreplay'))){Write-Output 'Ready to join a friend. Hosting requires the matching Training bootstrap recording.'}
