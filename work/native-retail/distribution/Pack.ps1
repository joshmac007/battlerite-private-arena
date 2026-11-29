param([string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
if(!$Output){$Output=Join-Path $PSScriptRoot ('Vesper Friends '+(Get-Date -Format 'yyyy-MM-dd HH-mm-ss')+'.zip')}
$Output=[IO.Path]::GetFullPath($Output)
if(Test-Path -LiteralPath $Output){throw 'Select a new file name for the mod package.'}
$active=Join-Path $PSScriptRoot 'private'
if(!(Test-Path (Join-Path $active 'server/NativeHealthHost.exe'))){throw 'Install the private kit first.'}
$scratch=Join-Path $PSScriptRoot ('pack-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -Path $scratch -ItemType Directory
$building=$Output+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
try{
    foreach($file in 'Install.cmd','Install for friends.cmd','Check connection.cmd','Play with friends.md','Rebuild.cmd','Update.cmd','Pack.cmd','Host.cmd','Host Duel.cmd','Join.cmd','Solo.cmd','Sparring.cmd','Install.ps1','Play.ps1','Update.ps1','Rebuild.ps1','Pack.ps1','Read me.txt','Loadouts.json'){
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $scratch
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PrivateEndpoints.ps1') -Destination $scratch
    foreach($entry in 'Play Illaoi.cmd','Host Illaoi vs Vesper.cmd','Illaoi field guide.md','Illaoi ability reference.png'){
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $entry) -Destination $scratch
    }
    foreach($dir in 'Source','Notices'){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $dir) -Destination $scratch -Recurse}
    $kit=Join-Path $scratch 'kit'
    $null=New-Item -ItemType Directory -Path $kit
    foreach($file in 'BuildVesper.exe','hashes.json','ObserveTraining.exe','TrainingTrace.dll','Mono.Cecil.dll','VesperNet.dll'){
        Copy-Item -LiteralPath (Join-Path (Join-Path $PSScriptRoot 'kit') $file) -Destination $kit
    }
    foreach($file in 'NativeHealthHost.exe','Vesper.json'){Copy-Item -LiteralPath (Join-Path (Join-Path $active 'server') $file) -Destination $kit}
    Copy-Item -LiteralPath (Join-Path $active 'client/VesperArt') -Destination $kit -Recurse
    [IO.Compression.ZipFile]::CreateFromDirectory($scratch,$building)
    [IO.File]::Move($building,$Output)
    Write-Output $Output
}finally{
    if(Test-Path -LiteralPath $building){Remove-Item -LiteralPath $building}
    $checked=(Resolve-Path -LiteralPath $scratch).Path
    if((Split-Path $checked).Equals((Resolve-Path $PSScriptRoot).Path,[StringComparison]::OrdinalIgnoreCase) -and (Split-Path $checked -Leaf) -match '^pack-[0-9a-f]{32}$'){Remove-Item -LiteralPath $checked -Recurse -Force}
}
