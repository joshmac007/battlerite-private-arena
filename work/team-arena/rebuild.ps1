$ErrorActionPreference='Stop'
$lab=(Resolve-Path work/training-lab).Path
$w=(Resolve-Path work/team-arena).Path
$m='D:/Steam/steamapps/common/Battlerite/Battlerite_Data/Managed'
$py=(Resolve-Path work/steam-public-25058153/editor/.venv/Scripts/python.exe).Path
& "$lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe" /noconfig /nologo /target:library /nostdlib "/r:$m/mscorlib.dll" "/r:$m/System.dll" "/r:$m/System.Core.dll" "/r:$m/UnityEngine.dll" "/r:$m/UnityEngine.UI.dll" "/out:$w/OfflineTraining.dll" (Get-ChildItem "$lab/*.cs" | ForEach-Object FullName)
if($LASTEXITCODE){throw 'Compiler failed'}
& $py "$lab/multiplayer/build_release.py" "$w/seed.zip" --assembly "$w/OfflineTraining.dll"
& $py -m zipfile -e "$w/seed.zip" "$w/editor"
Copy-Item -LiteralPath "$w/OfflineTraining.dll" -Destination "$w/editor/client/Battlerite_Data/Managed/OfflineTraining.dll" -Force
