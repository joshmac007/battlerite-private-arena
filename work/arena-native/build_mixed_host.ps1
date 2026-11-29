param([string]$Output='D:/Vesper Private Training/verification/arena-native/mixed-server',
      [string]$PrivateRoot='D:/Illaoi Arena/private')
$ErrorActionPreference='Stop'
$native=(Resolve-Path "$PSScriptRoot/../native-retail").Path
$compiler=(Resolve-Path "$PSScriptRoot/../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$dest=[IO.Directory]::CreateDirectory($Output).FullName
$refs=@('MergedShared.dll','MergedUnity.dll','VesperNet.dll')
Get-ChildItem -LiteralPath "$PrivateRoot/server" -Filter '*.dll' | ForEach-Object {
    $target=Join-Path $dest $_.Name
    if(-not (Test-Path -LiteralPath $target)){ Copy-Item -LiteralPath $_.FullName -Destination $target }
}
$sources=@('MixedArenaHost','PrivateArenaOpening','GeneratedArenaOpening','ArenaBattleFrames','ArenaFrames','TeamArenaWorld',
    'TeamArenaDefense','TeamArenaLeaps','TeamArenaCharge','TeamArenaRadiantWave','TeamArenaHammer','TeamArenaIntervene','TeamArenaSunrise','TeamArenaMirror','TeamArenaTrickShot','TeamArenaGrandConjuration','TeamArenaPrestige','TeamArenaSoulBolt','ArenaDefensePresentation','combat/StockWarShout','combat/StockBakkoDefense','combat/ArenaBakkoFrames','combat/ArenaShoutFrames',
    'combat/NativeArenaSchemas','combat/ArenaStockFrames','combat/StockBakkoRoom','combat/StockBakkoCombat',
    'combat/StockAshkaCombat','combat/StockThornRules','combat/StockThornCombat','combat/StockThornVolley','combat/ArenaThornFrames',
    'rules/ArenaHudProjection','rules/ArenaMatch','bootstrap/ArenaStockChildren','bootstrap/ArenaStockLife','bootstrap/ArenaOwnerKits') | ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$sources+=@('NativeTrainingFrames','NativeTrainingInput','PrivateInputEdges','NativeVesperPlayers','NativeVesperCombat',
    'NativeVesperSupport','NativeIllaoiCombat','NativeIllaoiKit','VesperCue') | ForEach-Object { Join-Path $native "$_.cs" }
$sources+=Join-Path $PSScriptRoot 'TeamArenaSpiritGuide.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaOrb.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaGrip.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaEntangle.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaClutch.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaWhiplash.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaPortal.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaSword.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaHeavenly.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaRetribution.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaParry.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaElectricShield.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaStormMace.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaThunderclap.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaSpring.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaHusk.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaBurrow.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaDeadRoots.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaPotion.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaFrostBolt.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaGlacialPrism.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaFlashFreeze.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaBarrier.cs'
$sources+=Join-Path $PSScriptRoot 'TeamArenaToxic.cs'
$references=$refs | ForEach-Object {"/r:$dest/$_"}
& $compiler /nologo /optimize+ /r:System.Web.Extensions.dll @references "/out:$dest/MixedArenaHost.exe" @sources
if($LASTEXITCODE){throw 'MixedArenaHost compile failed'}
