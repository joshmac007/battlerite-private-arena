param([Parameter(Mandatory)][string]$Game,
      [Parameter(Mandatory)][string]$Inventory,
      [Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$codec=[Reflection.Assembly]::LoadFrom("$Game/Battlerite_Data/Managed/MergedShared.dll").GetType('StunShared.SJSONBinary')
function Read-Gameplay($path){
    $reader=[IO.BinaryReader]::new([IO.File]::OpenRead($path))
    try{$root=$codec.GetMethod('Decode').Invoke($null,@($reader))}finally{$reader.Dispose()}
    $objects=@{}
    foreach($obj in $root['GameObjects']){$objects[[int]$obj['Id']]=$obj}
    @{objects=$objects;cache=@{};sha256=(Get-FileHash -LiteralPath $path).Hash}
}
function Get-Values($build,[int]$id){
    if($build.cache.ContainsKey($id)){return $build.cache[$id]}
    $values=[Collections.Hashtable]::new([StringComparer]::Ordinal)
    $obj=$build.objects[$id]
    foreach($section in 'Constants','States'){
        foreach($field in $obj[$section]){
            $values["$section.$($field['Name'])"]=$field['Value']
        }
    }
    foreach($baseType in $obj['BaseTypes']){
        $inherited=Get-Values $build ([int]$baseType)
        foreach($key in $inherited.Keys){
            if(!$values.ContainsKey($key)){$values[$key]=$inherited[$key]}
        }
    }
    $build.cache[$id]=$values
    return $values
}
$older=Read-Gameplay "$Game/Old/409/Gameplay.go.bin"
$current=Read-Gameplay "$Game/Battlerite/Gameplay.go.bin"
$roster=Get-Content -LiteralPath $Inventory -Raw | ConvertFrom-Json
if($current.sha256 -ne $roster.gameplaySha256){throw 'Inventory and installed gameplay data differ.'}
$comparisons=@{}
function Compare-Definition([int]$id){
    if($comparisons.ContainsKey($id)){return}
    $existsOld=$older.objects.ContainsKey($id)
    $existsNew=$current.objects.ContainsKey($id)
    $changes=@()
    $names=@()
    if($existsOld -and $existsNew){
        $old=Get-Values $older $id
        $new=Get-Values $current $id
        $names=@(@($old.Keys)+@($new.Keys) | Sort-Object -CaseSensitive -Unique)
        $changes=@(foreach($key in $names){
            if(!$old.ContainsKey($key) -or !$new.ContainsKey($key) -or $old[$key] -cne $new[$key]){
                [ordered]@{field=$key;present409=$old.ContainsKey($key);present410=$new.ContainsKey($key);
                           v409=$old[$key];v410=$new[$key]}
            }
        })
    }
    $comparisons[$id]=[ordered]@{id=$id;present409=$existsOld;present410=$existsNew;
        declaredNamesCompared=$names.Count;
        sameDeclaredValues=($existsOld -and $existsNew -and $changes.Count -eq 0);differences=$changes}
}
$abilities=@(foreach($champion in $roster.champions){
    foreach($ability in (@($champion.abilities)+@($champion.additionalAbilityDefinitions))){
        $id=[int]$ability.id
        Compare-Definition $id
        $casts=@(foreach($build in $older,$current){
            if($build.objects.ContainsKey($id)){[int](Get-Values $build $id)['Constants.CastObject']}else{0}
        })
        if($casts[1] -ne $ability.castObject){throw "Unresolved current cast object for $id"}
        foreach($cast in $casts){if($cast){Compare-Definition $cast}}
        $same=$comparisons[$id].sameDeclaredValues -and $casts[0] -eq $casts[1]
        if($casts[1]){$same=$same -and $comparisons[$casts[1]].sameDeclaredValues}
        [ordered]@{champion=$champion.name;ability=$ability.name;id=$id;castObject409=$casts[0];castObject410=$casts[1];
                   abilityAndCastValuesAgree=$same}
    }
})
$result=[ordered]@{scope='Effective declared constant values and initial state values on each ability and its cast object. A recorded match is still needed for behavior. Nested effects, rites, executable scripts, sync descriptors, animations and asset contents are outside this comparison.';
    sha256v409=$older.sha256;sha256v410=$current.sha256;abilities=$abilities;
    definitions=@($comparisons.Values | Sort-Object {$_['id']})}
$json=$result | ConvertTo-Json -Depth 9
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Destination),$json,[Text.UTF8Encoding]::new($false))
