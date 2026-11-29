function Get-PrivateFileDigest([string]$Path){
    $algorithm=[Security.Cryptography.SHA256]::Create()
    try{
        $inputFile=[IO.File]::OpenRead($Path)
        try{return [BitConverter]::ToString($algorithm.ComputeHash($inputFile)).Replace('-','')}
        finally{$inputFile.Dispose()}
    }finally{$algorithm.Dispose()}
}

function Write-PrivateEndpoints([string]$RetailFile,[string]$PrivateClient,[string]$Destination,[string]$FinalClient=$PrivateClient){
    $text=[IO.File]::ReadAllText($RetailFile)
    $text=[regex]::Replace($text,'(?:https?|wss?|xmpp)://[^"\s]+',{
        param($match)
        $uri=[uri]$match.Value
        $leaf=[IO.Path]::GetFileName($uri.AbsolutePath)
        if($leaf -match '^[A-Za-z0-9_.-]+$'){
            $localFile=Join-Path (Join-Path $PrivateClient 'Battlerite/Content-Data') $leaf
            if(Test-Path -LiteralPath $localFile -PathType Leaf){
                $installed=Join-Path (Join-Path $FinalClient 'Battlerite/Content-Data') $leaf
                return ([uri][IO.Path]::GetFullPath($installed)).AbsoluteUri
            }
        }
        return ($uri.Scheme+'://127.0.0.1:0'+$uri.PathAndQuery)
    })
    [IO.File]::WriteAllText($Destination,$text)
}
