$base=(Resolve-Path work/native-retail).Path
$c=Join-Path $base '../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe'
$refs='mscorlib','System','System.Core','UnityEngine','MergedUnity','MergedShared'|ForEach-Object {'/r:'+(Join-Path $base ('client/Battlerite_Data/Managed/'+$_+'.dll'))}
$src='TrainingTrace','RosterCheck','PrivateInputEdges','TrainingWireProfile','VesperOffenseInput','VesperSupportInput','VesperRiteInput','VesperCue','VesperRig','VesperCostumeLight','VesperCastFx','VesperPresentation','VesperArenaFx','VesperPortrait'|ForEach-Object {Join-Path $base ($_+'.cs')}
$src+=Get-ChildItem $base/Illaoi*.cs | Where-Object {$_.Name -notlike 'IllaoiMetadata*' -and $_.Name -notlike '*Regression*'} | ForEach-Object {$_.FullName}
$qa=(Resolve-Path work/illaoi-art/csharp-release-check).Path
& $c '/nologo' '/noconfig' '/nostdlib' '/target:library' ('/out:'+(Join-Path $qa 'five-way.dll')) $refs $src
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
& (Join-Path $qa 'check-five-way.exe') (Join-Path $qa 'five-way.dll') (Join-Path $base 'client/Battlerite_Data/Managed')
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
& (Join-Path $qa 'check-tentacle-geometry.exe') (Join-Path $qa 'five-way.dll') (Join-Path $base 'client/Battlerite_Data/Managed')
