param([Parameter(Mandatory=$true)][string]$Registry)
$ErrorActionPreference='Stop'
$dir=(Get-Item -LiteralPath $Registry).Directory
while($dir -and !(Test-Path -LiteralPath (Join-Path $dir.FullName 'Battlerite_Data/Managed/MergedUnity.dll'))){$dir=$dir.Parent}
if(!$dir){throw "Missing retail assemblies for $Registry"}
$managed=Join-Path $dir.FullName 'Battlerite_Data/Managed'
$refs=@("$managed/MergedShared.dll","$managed/MergedUnity.dll")
foreach($dll in $refs){[void][Reflection.Assembly]::LoadFrom($dll)}
Add-Type -Path "$PSScriptRoot/ReadRemoval.cs" -ReferencedAssemblies ($refs+@('System.Core.dll','System.Web.Extensions.dll'))
[RetailRemovalReader]::Run($Registry)
