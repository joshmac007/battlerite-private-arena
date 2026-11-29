param([string]$Game='D:\Steam\steamapps\common\Battlerite',[switch]$RetailCases,[switch]$MoltenFist,[switch]$RadiantShield,[switch]$UlricHammer,[switch]$OriginalHammers,[switch]$Intervene,[switch]$Sunrise,[switch]$Mirror,[switch]$Grand,[switch]$Prestige,[switch]$SoulBolt,[switch]$TrickOrb,[switch]$ThornGrip,[switch]$Blaze,[switch]$Clarity,[switch]$Entangle,[switch]$Clutch,[switch]$Whiplash,[switch]$Spring,[switch]$Vault,[switch]$Husk,[switch]$Burrow,[switch]$Network,[switch]$DeadRoots,[switch]$FrostBolt,[switch]$IceLance,[switch]$FlashFreeze,[switch]$GlacialPrism,[switch]$Sword,[switch]$Portal,[switch]$Heavenly,[switch]$Wind,[switch]$Retribution,[switch]$Parry,[switch]$Riposte,[switch]$Electric,[switch]$Bash,[switch]$Mace,[switch]$Clap,[switch]$Potions,[switch]$Barrier,[switch]$Toxic)
$ErrorActionPreference='Stop'
$arena=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$native=(Resolve-Path (Join-Path $arena '../native-retail')).Path
$hostLib=(Resolve-Path (Join-Path $native '../training-lab/skynet/Battlerite Server Emulator/bin/Debug')).Path
$compiler=(Resolve-Path (Join-Path $native '../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe')).Path
$sources=@("$arena/TeamArenaWorld.cs","$arena/rules/ArenaMatch.cs","$arena/combat/StockBakkoCombat.cs","$arena/combat/StockBakkoRoom.cs","$PSScriptRoot/TeamRoomChecks.cs","$arena/ArenaFrames.cs")
$sources+=@("$arena/combat/StockAshkaCombat.cs","$arena/combat/StockThornCombat.cs","$arena/combat/StockThornRules.cs","$arena/combat/StockThornVolley.cs")
$sources+=Join-Path $PSScriptRoot 'ReplayBurrow.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayRootNetwork.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayDeadRoots.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayFrostBolt.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayIceLance.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayFlashFreeze.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayGlacialPrism.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayHusk.cs'
$sources+=Join-Path $PSScriptRoot 'ReplaySpring.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayWhiplash.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayClutch.cs'
$sources+=Join-Path $PSScriptRoot 'ReplaySearingFlight.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayRadiantWaves.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayUlricHammer.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayIntervene.cs'
$sources+=Join-Path $PSScriptRoot 'ReplaySunrise.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayMirror.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayGrand.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayPrestige.cs'
$sources+=Join-Path $PSScriptRoot 'ReplaySoulBolt.cs'
$sources+=Join-Path $PSScriptRoot 'ReplaySoulMarks.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayPixie.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayOtherSide.cs'
$sources+=Join-Path $PSScriptRoot 'ReplaySpiritGuide.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayTrickOrb.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayOrbRewards.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayThornOrb.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayThornGrip.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayEntangle.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayClarity.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayBlaze.cs'
$sources+=Join-Path $PSScriptRoot 'ReplaySwordSlash.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayHeavenly.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayWindActivation.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayRetribution.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayElectric.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayRiposte.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayParry.cs'
$sources+=Join-Path $PSScriptRoot 'ReplayPortal.cs'
$sources+=Join-Path $arena 'TeamArenaRadiantWave.cs'
$sources+=Join-Path $arena 'TeamArenaHammer.cs'
$sources+=Join-Path $arena 'TeamArenaIntervene.cs'
$sources+=Join-Path $arena 'TeamArenaSunrise.cs'
$sources+=Join-Path $arena 'TeamArenaMirror.cs'
$sources+=Join-Path $arena 'TeamArenaPortal.cs'
$sources+=Join-Path $arena 'TeamArenaTrickShot.cs'
$sources+=Join-Path $arena 'TeamArenaGrandConjuration.cs'
$sources+=Join-Path $arena 'TeamArenaPrestige.cs'
$sources+=Join-Path $arena 'TeamArenaSoulBolt.cs'
$sources+=Join-Path $arena 'TeamArenaSpiritGuide.cs'
$sources+=Join-Path $arena 'TeamArenaOrb.cs'
$sources+=Join-Path $arena 'TeamArenaGrip.cs'
$sources+=Join-Path $arena 'TeamArenaEntangle.cs'
$sources+=Join-Path $arena 'TeamArenaClutch.cs'
$sources+=Join-Path $arena 'TeamArenaWhiplash.cs'
$sources+=Join-Path $arena 'TeamArenaSword.cs'
$sources+=Join-Path $arena 'TeamArenaHeavenly.cs'
$sources+=Join-Path $arena 'TeamArenaRetribution.cs'
$sources+=Join-Path $arena 'TeamArenaParry.cs'
$sources+=Join-Path $arena 'TeamArenaElectricShield.cs'
$sources+=Join-Path $arena 'TeamArenaStormMace.cs'
$sources+=Join-Path $arena 'TeamArenaThunderclap.cs'
$sources+=Join-Path $arena 'TeamArenaSpring.cs'
$sources+=Join-Path $arena 'TeamArenaHusk.cs'
$sources+=Join-Path $arena 'TeamArenaBurrow.cs'
$sources+=Join-Path $arena 'TeamArenaDeadRoots.cs'
$sources+=Join-Path $arena 'TeamArenaPotion.cs'
$sources+=Join-Path $arena 'TeamArenaFrostBolt.cs'
$sources+=Join-Path $arena 'TeamArenaGlacialPrism.cs'
$sources+=Join-Path $arena 'TeamArenaFlashFreeze.cs'
$sources+=Join-Path $arena 'TeamArenaBarrier.cs'
$sources+=Join-Path $arena 'TeamArenaToxic.cs'
$sources+=Join-Path $arena 'tests/ReplayMace.cs'
$sources+=Join-Path $arena 'tests/ReplayThunderclap.cs'
$sources+=Join-Path $arena 'tests/ReplayPotions.cs'
$sources+=Join-Path $arena 'tests/ReplayBarrier.cs'
$sources+=Join-Path $arena 'tests/ReplayToxic.cs'
$sources+=@("$arena/TeamArenaDefense.cs","$arena/TeamArenaLeaps.cs","$arena/TeamArenaCharge.cs","$arena/combat/StockWarShout.cs","$arena/combat/StockBakkoDefense.cs")
foreach($name in 'NativeVesperPlayers','NativeTrainingInput','NativeTrainingFrames','PrivateInputEdges','VesperCue','NativeVesperCombat','NativeVesperSupport','NativeIllaoiCombat','NativeIllaoiKit'){$sources+=Join-Path $native "$name.cs"}
$exe=Join-Path $hostLib 'ArenaTeamRoomChecks.exe'
& $compiler /nologo /optimize+ /main:TeamRoomChecks "/out:$exe" '/r:System.Web.Extensions.dll' "/r:$hostLib/MergedShared.dll" "/r:$hostLib/MergedUnity.dll" "/r:$hostLib/[SKYNET] Battlerite Server Emulator.exe" "$arena/combat/ReplayFireball.cs" "$arena/combat/ReplayDashCase.cs" @sources
if($LASTEXITCODE){throw 'Team room failed to compile.'}
if($FlashFreeze){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --flash-freeze "$output/Alysia Flash Freeze - v410 encounters.json" "$output/Alysia Flash Freeze - private comparisons.json"
    if($LASTEXITCODE){throw 'Flash Freeze comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','FlashFreeze'}).Count -eq 0){return}
}
if($GlacialPrism){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --glacial-prism "$output/Alysia Glacial Prism - v410 encounters.json" "$output/Alysia Glacial Prism - private comparisons.json"
    if($LASTEXITCODE){throw 'Glacial Prism comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','GlacialPrism'}).Count -eq 0){return}
}
if($IceLance){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --ice-lance "$output/Alysia Ice Lance - v410 Chill.json" "$output/Alysia Ice Lance - private Chill comparisons.json"
    if($LASTEXITCODE){throw 'Ice Lance comparison failed.'}
    & $exe $Game --ice-lance-bars "$output/Alysia Ice Lance - v410 Chill.json" "$output/Alysia Ice Lance - private cast clocks.json"
    if($LASTEXITCODE){throw 'Ice Lance cast clock comparison failed.'}
    & $exe $Game --frost-bolt "$output/Alysia Ice Lance - v410 Chill.json" "$output/Alysia Ice Lance - private flight comparisons.json"
    if($LASTEXITCODE){throw 'Ice Lance flight comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','IceLance'}).Count -eq 0){return}
}
if($FrostBolt){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --frost-bolt "$output/Alysia Frost Bolt - v410 encounters.json" "$output/Alysia Frost Bolt - private encounters.json"
    if($LASTEXITCODE){throw 'Frost Bolt comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','FrostBolt'}).Count -eq 0){return}
}
if($DeadRoots){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --dead-roots "$output/Thorn Dead Roots - v410 encounters.json" "$output/Thorn Dead Roots - private encounters.json"
    if($LASTEXITCODE){throw 'Dead Roots comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','DeadRoots'}).Count -eq 0){return}
}
if($Network){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --root-network "$output/Thorn Root Network - v410 encounters.json" "$output/Thorn Root Network - private encounters.json"
    if($LASTEXITCODE){throw 'Root Network comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Network'}).Count -eq 0){return}
}
if($Burrow){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --burrow "$output/Thorn Burrow - v410 encounters.json" "$output/Lucie Toxic Bolt - v410 encounters.json" "$output/Thorn Burrow - private encounters.json"
    if($LASTEXITCODE){throw 'Burrow comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Burrow'}).Count -eq 0){return}
}
if($Husk){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --husk "$output/Thorn Barbed Husk - v410 encounters.json" "$output/Thorn Barbed Husk - private encounters.json"
    if($LASTEXITCODE){throw 'Barbed Husk comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Husk'}).Count -eq 0){return}
}
if($Vault){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --vault "$output/Freya Shock Vault - v410 encounters.json" "$output/Freya Shock Vault - private encounters.json"
    if($LASTEXITCODE){throw 'Shock Vault comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Vault'}).Count -eq 0){return}
}
if($Spring){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --spring "$output/Freya Spring - v410 encounters.json" "$output/Freya Spring - private encounters.json"
    if($LASTEXITCODE){throw 'Spring comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Spring'}).Count -eq 0){return}
}
if($Whiplash){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --whiplash "$output/Thorn Evil Clutch - v410 encounters.json" "$output/Thorn Whiplash - private encounters.json"
    if($LASTEXITCODE){throw 'Whiplash comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Whiplash'}).Count -eq 0){return}
}
if($Clutch){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --clutch "$output/Thorn Evil Clutch - v410 encounters.json" "$output/Thorn Evil Clutch - private encounters.json"
    if($LASTEXITCODE){throw 'Clutch comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Clutch'}).Count -eq 0){return}
}
if($Entangle){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --entangle "$output/Thorn Entangling Roots - v410 encounters.json" "$output/Thorn Entangling Roots - private encounters.json"
    if($LASTEXITCODE){throw 'Entangle comparisons failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Entangle'}).Count -eq 0){return}
}
if($Clarity){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --clarity "$output/Lucie Clarity Potion - v410 encounters.json" "$output/Lucie Clarity Potion - private encounters.json"
    if($LASTEXITCODE){throw 'Clarity Potion comparison failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Clarity'}).Count -eq 0){return}
}
if($Toxic){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-toxic "$output/Lucie Toxic Bolt - v410 encounters.json" "$output/Thorn Barbs - v410 original pulse evidence.json" "$output/Lucie Toxic Bolt - private encounters.json"
    if($LASTEXITCODE){throw 'Toxic Bolt comparisons failed.'}
}
if($Barrier){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-barrier "$output/Lucie Barrier - v410 applications.json" "$output/Freya Thunderclap - v410 landings.json" "$output/Lucie Barrier - private applications.json"
    if($LASTEXITCODE){throw 'Barrier comparisons failed.'}
}
if($Potions){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-potions "$output/Lucie Healing Potion - v410 encounters.json" "$output/Lucie Healing Potion - private encounters.json"
    if($LASTEXITCODE){throw 'Healing Potion comparisons failed.'}
}
if($Clap){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-clap "$output/Freya Thunderclap - v410 landings.json" "$output/Freya Thunderclap - private landings.json"
    if($LASTEXITCODE){throw 'Thunderclap comparisons failed.'}
}
if($Mace){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-mace "$output/Freya Storm Mace - v410 impacts.json" "$output/Freya Storm Mace - private impacts.json"
    if($LASTEXITCODE){throw 'Storm Mace comparisons failed.'}
    & $exe $Game --original-mace "$output/Freya Storm Mace - v409 Thunderbolt impacts.json" "$output/Freya Storm Mace - private Thunderbolt impacts.json"
    if($LASTEXITCODE){throw 'Thunderbolt comparisons failed.'}
    & $exe $Game --bash-and-mace "$output/Freya Bash - v410 original swings.json" "$output/Freya Storm Mace - v410 impacts.json" "$output/Freya Bash and Storm Mace - private cast sequence.json"
    if($LASTEXITCODE){throw 'Bash and Storm Mace sequence failed.'}
}
if($Bash){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-bash "$output/Freya Bash - v410 original swings.json" "$output/Freya Bash - private swings.json"
    if($LASTEXITCODE){throw 'Bash comparisons failed.'}
}
if($Electric){
    $output=(Resolve-Path "$arena/../../outputs").Path
    foreach($v in 410,409){
        & $exe $Game --original-electric "$output/Freya Electric Shield - v$v counter encounters.json" "$output/Freya Electric Shield - v$v private comparisons.json"
        if($LASTEXITCODE){throw 'Electric Shield comparisons failed.'}
    }
}
if($Riposte){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-riposte "$output/Raigon Riposte - original recasts.json" "$output/Raigon Riposte - private pulses.json"
    if($LASTEXITCODE){throw 'Riposte comparisons failed.'}
}
if($Parry){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-parry "$output/Raigon Parry - v410 encounters.json" "$output/Raigon Parry - private encounters.json"
    if($LASTEXITCODE){throw 'Parry comparisons failed.'}
}
if($Retribution){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-retribution "$output/Raigon Retribution - v410 encounters.json" "$output/Raigon Retribution - private encounters.json"
    if($LASTEXITCODE){throw 'Retribution comparisons failed.'}
}
if($Wind){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-wind "$output/Raigon Slicing Winds EX - original activations.json" "$output/Raigon Slicing Winds EX - private activations.json"
    if($LASTEXITCODE){throw 'Wind activation comparisons failed.'}
}
if($Heavenly){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-heavenly "$output/Raigon Heavenly Strike - v410 landings.json" "$output/Raigon Heavenly Strike - private landings.json"
    if($LASTEXITCODE){throw 'Heavenly Strike comparisons failed.'}
}
if($Portal){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-portal "$output/Zander Portal - v410 passages.json" "$output/Zander Portal - private passages.json"
    if($LASTEXITCODE){throw 'Portal comparisons failed.'}
}
if($Sword){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-sword "$output/Raigon Sword Slash - v410 releases.json" "$output/Raigon Sword Slash - private contacts.json"
    if($LASTEXITCODE){throw 'Sword Slash comparisons failed.'}
    & $exe $Game --original-crescent "$output/Sirius Crescent Strike - v410 releases.json" "$output/Sirius Crescent Strike - private cast timing.json"
    if($LASTEXITCODE){throw 'Crescent Strike comparisons failed.'}
}
if(($Toxic -or $Barrier -or $Potions -or $Clap -or $Mace -or $Bash -or $Electric -or $Riposte -or $Parry -or $Retribution -or $Wind -or $Heavenly -or $Portal -or $Sword) -and $PSBoundParameters.Keys.Where({$_ -notin 'Game','Toxic','Barrier','Potions','Clap','Mace','Bash','Electric','Riposte','Parry','Retribution','Wind','Heavenly','Portal','Sword'}).Count -eq 0){return}
if($Blaze){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --blaze "$output/Ashka Blaze Fireball - v410 encounters.json" "$output/Ashka Blaze Fireball - private encounters.json"
    if($LASTEXITCODE){throw "Blaze Fireball comparisons failed."}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','Blaze'}).Count -eq 0){return}
}
if($ThornGrip){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --branch-out "$output/Thorn Branch Out - private range comparisons.json"
    if($LASTEXITCODE){throw 'Branch Out range comparison failed.'}
    & $exe $Game --thorn-grip "$output/Thorn Root Grip - v410 champion pulls.json" "$output/Ashka Blaze Fireball - v410 encounters.json" "$output/Thorn Root Grip - private champion pulls.json"
    if($LASTEXITCODE){throw 'Thorn champion pull comparisons failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','ThornGrip'}).Count -eq 0){return}
}
if($TrickOrb){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --thorn-orb "$output/Thorn claws - v410 center orb.json" "$output/Lucie Toxic Bolt - v410 encounters.json" "$output/Thorn claws - private center orb.json"
    if($LASTEXITCODE){throw 'Thorn center orb comparisons failed.'}
    & $exe $Game --orb-rewards "$output/Center orb - v410 team rewards.json" "$output/Lucie Toxic Bolt - v410 encounters.json" "$output/Center orb - private team rewards.json"
    if($LASTEXITCODE){throw 'Center orb team reward comparisons failed.'}
    & $exe $Game --original-trick-orb "$output/Zander Trick Shot - v410 orb contacts.json" "$output/Zander Trick Shot - private orb comparison.json"
    if($LASTEXITCODE){throw 'Trick Shot orb comparisons failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','TrickOrb'}).Count -eq 0){return}
}
if($SoulBolt){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-soul-bolt "$output/Poloma Soul Bolt - v410 contacts.json" "$output/Poloma Soul Bolt - private encounters.json"
    if($LASTEXITCODE){throw 'Soul Bolt encounter checks failed.'}
    & $exe $Game --original-soul-marks "$output/Poloma - v410 marked health changes.json" "$output/Poloma - private mark transfers.json"
    if($LASTEXITCODE){throw 'Soul mark encounter checks failed.'}
    & $exe $Game --original-pixie "$output/Poloma Pixie - v410 encounters.json" "$output/Poloma Pixie - private encounters.json"
    if($LASTEXITCODE){throw 'Pixie encounter checks failed.'}
    & $exe $Game --original-other-side "$output/Poloma Other Side - v410 applications.json" "$output/Poloma Other Side - private encounters.json"
    if($LASTEXITCODE){throw 'Other Side encounter checks failed.'}
    & $exe $Game --original-spirit-guide "$output/Poloma Spirit Guide and Soul Transfer - v410 travel.json" "$output/Poloma Spirit Guide - private travel.json"
    if($LASTEXITCODE){throw 'Spirit Guide comparisons failed.'}
    if($PSBoundParameters.Keys.Where({$_ -notin 'Game','SoulBolt'}).Count -eq 0){return}
}
if($Prestige){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & $exe $Game --original-prestige "$output/Zander The Prestige - v410 summons.json" "$output/Zander The Prestige - private placements.json"
    if($LASTEXITCODE){throw 'Prestige encounter checks failed.'}
    if(!$Grand -and !$OriginalHammers -and !$Intervene -and !$Sunrise -and !$Mirror -and !$UlricHammer -and !$RetailCases -and !$MoltenFist -and !$RadiantShield){return}
}
if($Grand){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_grand_conjuration.py" $exe $Game "$output/Zander Grand Conjuration - v410 contacts.json" "$output/Zander Grand Conjuration - v410 private comparison.json"
    if($LASTEXITCODE){throw 'Grand Conjuration encounter checks failed.'}
    if(!$OriginalHammers -and !$Intervene -and !$Sunrise -and !$Mirror -and !$UlricHammer -and !$RetailCases -and !$MoltenFist -and !$RadiantShield){return}
}
if($OriginalHammers -or $Intervene -or $Sunrise -or $Mirror){
    $readerArgs=@('/nologo','/r:System.Web.Extensions.dll',"/r:$hostLib/MergedShared.dll","/r:$hostLib/MergedUnity.dll","$arena/combat/NativeArenaSchemas.cs","$arena/bootstrap/ArenaDeathStudy.cs")
    foreach($name in 'CastTrace','ReadCastObjects'){
        & $compiler @readerArgs "/main:$name" "/out:$hostLib/Hammer$name.exe" "$arena/combat/$name.cs"
        if($LASTEXITCODE){throw "Hammer reader $name failed to compile."}
    }
    $output=(Resolve-Path "$arena/../../outputs").Path
    if($Mirror){
        & $exe $Game --trick-shots
        if($LASTEXITCODE){throw 'Base Trick Shot room checks failed.'}
        & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_mirror_image.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" "$hostLib/HammerCastTrace.exe" "$hostLib/HammerReadCastObjects.exe" "$output/Zander Mirror Image - v410 encounters.json"
        if($LASTEXITCODE){throw 'Original Mirror Image comparisons failed.'}
        & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_trick_shot.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" "$hostLib/HammerCastTrace.exe" "$hostLib/HammerReadCastObjects.exe" "$output/Zander Mirror Image - v410 encounters.json" "$output/Zander Trick Shot - v410 volleys.json"
        if($LASTEXITCODE){throw 'Original Trick Shot comparison failed.'}
    }
    if($Sunrise){
        & $exe $Game --sunrise-projectiles
        if($LASTEXITCODE){throw 'Sunrise projectile checks failed.'}
        & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_sunrise.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" "$hostLib/HammerCastTrace.exe" "$hostLib/HammerReadCastObjects.exe" "$output/Sirius Sunrise - v410 flight comparison.json"
        if($LASTEXITCODE){throw 'Original Sunrise flight comparisons failed.'}
        & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_sunrise.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" "$hostLib/HammerCastTrace.exe" "$hostLib/HammerReadCastObjects.exe" "$output/Sirius Sunrise - second v410 flight comparison.json" --recording 261124-053721.clientreplay
        if($LASTEXITCODE){throw 'Independent Sunrise flight comparisons failed.'}
    }
    if($OriginalHammers){
        & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_ulric_hammers.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" "$hostLib/HammerCastTrace.exe" "$hostLib/HammerReadCastObjects.exe" "$output/Ulric Hammer of Justice - v410 encounters.json"
        if($LASTEXITCODE){throw 'Original hammer comparison failed.'}
    }
    if($Intervene){
        & $exe $Game --intervene
        if($LASTEXITCODE){throw 'Intervene combo failed.'}
        & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_intervene.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" "$hostLib/HammerCastTrace.exe" "$hostLib/HammerReadCastObjects.exe" "$output/Ulric Intervene - v410 encounters.json"
        if($LASTEXITCODE){throw 'Original Intervene comparison failed.'}
    }
    if(!$UlricHammer -and !$RetailCases -and !$MoltenFist -and !$RadiantShield){return}
}
if($UlricHammer){
    & $exe $Game --ulric-hammer
    if($LASTEXITCODE){throw 'Ulric hammer encounter failed.'}
    if(!$RetailCases -and !$MoltenFist -and !$RadiantShield){return}
}
if($RadiantShield){
    $output=(Resolve-Path "$arena/../../outputs").Path
    $lab='D:/Vesper Private Training/verification/arena-native'
    & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_radiant_shield.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" "$output/Ashka Molten Fist - v410 impact and rebound.json" "$lab/death-study/CastTraceDummy.exe" "$lab/portable-opening-dev/molten-wall-server/FistCastStates.exe" "$output/Ulric Radiant Shield - Molten Fist encounters.json"
    if($LASTEXITCODE){throw 'Ulric Radiant Shield encounter comparison failed.'}
    $actorReader=Join-Path $hostLib 'RadiantWaveActors.exe'
    & $compiler /nologo /main:CastTrace "/out:$actorReader" '/r:System.Web.Extensions.dll' "/r:$hostLib/MergedShared.dll" "/r:$hostLib/MergedUnity.dll" "$arena/combat/CastTrace.cs" "$arena/combat/NativeArenaSchemas.cs" "$arena/bootstrap/ArenaDeathStudy.cs"
    if($LASTEXITCODE){throw 'Radiant Shield actor reader failed to compile.'}
    & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_radiant_waves.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" $actorReader "$lab/portable-opening-dev/molten-wall-server/FistCastStates.exe" "$output/Ulric Radiant Shield - v410 wave comparison.json"
    if($LASTEXITCODE){throw 'Radiant Shield wave comparison failed.'}
    if(!$MoltenFist -and !$RetailCases){return}
}
if($MoltenFist){
    $output=(Resolve-Path "$arena/../../outputs").Path
    $reader='D:/Vesper Private Training/verification/arena-native/death-study/CastTraceDummy.exe'
    & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_molten_fist.py" $exe $Game "$arena/bootstrap/roster-parity-headers.ndjson" "$output/Ashka - original v410 movement abilities.json" "$output/Ashka Molten Fist - v410 impact and rebound.json" $reader "$output/Ashka Molten Fist - original dummy comparison.json"
    if($LASTEXITCODE){throw 'Molten Fist encounter comparison failed.'}
    if(!$RetailCases){return}
}
& $exe $Game
if($LASTEXITCODE){throw 'Team room checks failed.'}
if($RetailCases){
    $output=(Resolve-Path "$arena/../../outputs").Path
    & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/check_retail_cases.py" $exe $Game $output
    if($LASTEXITCODE){throw 'Retail encounter comparison failed to run.'}
    & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_fire_storm_channels.py" "$output/Ashka Heat - v409 cast clocks.json" $exe $Game "$output/Ashka Heat - original schedule comparisons.json"
    if($LASTEXITCODE){throw 'Original Heat channel comparison failed to run.'}
    & "$arena/../team-arena/editor/.venv/Scripts/python.exe" "$arena/combat/compare_searing_flight.py" "$output/Ashka - original v410 movement abilities.json" $exe $Game "$output/Ashka Searing Flight - v410 private trajectories.json"
    if($LASTEXITCODE){throw 'Original Searing Flight movement comparison failed to run.'}
}
