# Builds the effects tools into dataserver/bin/ (needs DataHost.Net.dll from build_net.ps1)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path            # work/arena-native/dataserver
$csc=(Resolve-Path "$root/../../training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe").Path
$managed='D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed'
$bin="$root\bin"
foreach($n in @('Census','EffectsDump','FoldProbe')){
  $src="$PSScriptRoot\$n.cs"; if(-not (Test-Path $src)){continue}
  & $csc -nologo -optimize+ -nowarn:1701,1702 -platform:anycpu -target:exe "-out:$bin\$n.exe" "-r:$bin\DataHost.Net.dll" "-r:$managed\MergedShared.dll" "-r:$managed\MergedUnity.dll" -r:System.Web.Extensions.dll $src
  if($LASTEXITCODE){throw "$n failed"}
}
