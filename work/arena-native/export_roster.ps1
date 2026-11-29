param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$data=Join-Path $Game 'Battlerite'
$asset=Join-Path $data 'Gameplay.go.bin'
$codec=[Reflection.Assembly]::LoadFrom((Join-Path $Game 'Battlerite_Data/Managed/MergedShared.dll')).GetType('StunShared.SJSONBinary')
$reader=[IO.BinaryReader]::new([IO.File]::OpenRead($asset))
try {$gameplay=$codec.GetMethod('Decode').Invoke($null,@($reader))} finally {$reader.Dispose()}
$labels=@{}
foreach($line in [IO.File]::ReadLines((Join-Path $data 'Localization/English.ini'))){
    if($line -match '^([a-fA-F0-9]{32})=(.*)$'){$labels[$Matches[1]]=$Matches[2]}
}
$objects=@{}
$constants=@{}
foreach($row in $gameplay['GameObjects']){
    $id=[int]$row['Id']
    $objects[$id]=$row
    $values=@{}
    foreach($field in $row['Constants']){$values[$field['Name']]=$field['Value']}
    $constants[$id]=$values
}
function Get-Constant([int]$Id,[string]$Key){
    if(!$objects.ContainsKey($Id)){throw "Unknown game object $Id"}
    if($constants[$Id].ContainsKey($Key)){return $constants[$Id][$Key]}
    foreach($parent in $objects[$Id]['BaseTypes']){
        $value=Get-Constant $parent $Key
        if($null -ne $value){return $value}
    }
}
function Get-Label([int]$Id){
    $key=Get-Constant $Id 'Name'
    if($key -and $labels.ContainsKey($key)){return $labels[$key]}
}
function Get-Rites([int]$Id){
    $list=(Get-Constant $Id 'AllBattlerites') -split '\|'
    $start=if($list[0] -eq 'GameObjectTypeId'){2}else{1}
    if($list.Length -ne $start+2*[int]$list[$start-1]){throw "Invalid battlerite list on $Id"}
    for($i=$start;$i -lt $list.Length;$i+=2){
        if($list[$i] -ne 'GameObjectTypeId'){throw "Invalid rite reference on $Id"}
        $rite=[int]$list[$i+1]
        [ordered]@{id=$rite;name=Get-Label $rite;object=$objects[$rite]['Name']}
    }
}
$abilityAncestor=@{}
function Test-AbilityType([int]$Id){
    if($Id -eq 23){return $true}
    if(!$abilityAncestor.ContainsKey($Id)){
        $abilityAncestor[$Id]=$false
        foreach($parent in $objects[$Id]['BaseTypes']){
            if(Test-AbilityType ([int]$parent)){$abilityAncestor[$Id]=$true;break}
        }
    }
    return $abilityAncestor[$Id]
}
function Get-AbilityDefinition([int]$Id){
    [ordered]@{id=$Id;name=Get-Label $Id;object=$objects[$Id]['Name'];
        next=[int](Get-Constant $Id 'AbilityNext');ex=[int](Get-Constant $Id 'EXAbility');
        castObject=[int](Get-Constant $Id 'CastObject');castTime=Get-Constant $Id 'CastTime';
        recovery=Get-Constant $Id 'PostCastTime';cooldown=Get-Constant $Id 'Cooldown';energyCost=Get-Constant $Id 'EnergyCost'}
}
$abilitiesByFolder=@{}
foreach($entry in $gameplay['GameObjects']){
    $folder=$entry['Path'] -split '\\'
    if($folder.Length -lt 2 -or $folder[0] -ne 'Characters' -or !(Test-AbilityType ([int]$entry['Id']))){continue}
    $rootFolder=$folder[0..1] -join '\'
    if(!$abilitiesByFolder.ContainsKey($rootFolder)){$abilitiesByFolder[$rootFolder]=[Collections.Generic.List[int]]::new()}
    $abilitiesByFolder[$rootFolder].Add([int]$entry['Id'])
}
$roster=@(foreach($row in $gameplay['GameObjects']){
    if($row['Tags'] -notcontains 'Playable' -or $row['BaseTypes'] -notcontains 27){continue}
    # These two tagged records are the random selector and a rabbit form.
    if($row['Name'] -in 'RandomChampion','Rabbit'){continue}
    $id=[int]$row['Id']
    $champion=Get-Label $id
    if(!$champion){throw "Missing champion label on $id"}
    $bindings=[ordered]@{}
    $pending=[Collections.Generic.Queue[int]]::new()
    $slots=@('M1','M2','Space','Q','E','R','F')
    for($i=0;$i -lt $slots.Count;$i++){
        $ability=[int](Get-Constant $id ('Ability'+($i+1)))
        if(!$objects.ContainsKey($ability)){throw "$champion has an unresolved $($slots[$i]) slot"}
        $bindings[$slots[$i]]=$ability
        $pending.Enqueue($ability)
    }
    $seen=[Collections.Generic.HashSet[int]]::new()
    $abilities=@(while($pending.Count -gt 0){
        $ability=$pending.Dequeue()
        if(!$seen.Add($ability)){continue}
        $next=[int](Get-Constant $ability 'AbilityNext')
        $ex=[int](Get-Constant $ability 'EXAbility')
        foreach($target in @($next,$ex)){if($target){$pending.Enqueue($target)}}
        Get-AbilityDefinition $ability
    })
    $rites=@(Get-Rites $id)
    $riteReferences=@{}
    foreach($rite in $rites){
        foreach($field in $objects[$rite.id]['Constants']){
            if($field['ValueType'] -ne 'GameObjectTypeId'){continue}
            $ref=[int]$field['Value']
            if(!$ref -or !(Test-AbilityType $ref)){continue}
            if(!$riteReferences.ContainsKey($ref)){$riteReferences[$ref]=[Collections.Generic.List[object]]::new()}
            $riteReferences[$ref].Add([ordered]@{rite=$rite.id;field=$field['Name']})
        }
    }
    $other=@(foreach($candidate in @($abilitiesByFolder[$row['Path']])+@($riteReferences.Keys) | Sort-Object -Unique){
        if(!$candidate -or $seen.Contains([int]$candidate)){continue}
        $definition=Get-AbilityDefinition $candidate
        $definition.path=$objects[$candidate]['Path']
        $definition.baseTypes=@($objects[$candidate]['BaseTypes'] | ForEach-Object {[int]$_})
        $definition.riteReferences=@(if($riteReferences.ContainsKey($candidate)){$riteReferences[$candidate].ToArray()})
        $definition
    })
    [ordered]@{name=$champion;id=$id;object=$row['Name'];bindings=$bindings;abilities=$abilities;
        battlerites=$rites;additionalAbilityDefinitions=$other}
})
$report=[ordered]@{gameplaySha256=(Get-FileHash $asset).Hash;scope='The primary list follows native slots, AbilityNext and EXAbility. Additional definitions inherit the retail Ability type and belong to the champion character folder or are referenced by a listed battlerite. These include follow-ups, replacements and mode-specific records. Reachability in ordinary Arena requires original match evidence.';champions=@($roster | Sort-Object {$_['name']})}
[IO.File]::WriteAllText($Destination,($report|ConvertTo-Json -Depth 9),[Text.UTF8Encoding]::new($false))
