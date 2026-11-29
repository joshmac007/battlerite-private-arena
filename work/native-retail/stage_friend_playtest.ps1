$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$py=Join-Path $root '../team-arena/editor/.venv/Scripts/python.exe'
& $py (Join-Path $root 'build_training_observer.py') --stage
if($LASTEXITCODE){throw 'Client compilation failed'}
& $py (Join-Path $root 'package_training.py')
if($LASTEXITCODE){throw 'Packaging failed'}
$kit=(Resolve-Path -LiteralPath (Join-Path $root '../../outputs/Illaoi vs Vesper - Private Arena Kit.zip')).Path
foreach($directory in 'D:/Illaoi Arena','D:/Vesper Private Training/verification/Illaoi full recipient'){
    & $py -c "from pathlib import Path;from zipfile import ZipFile;import sys;z=ZipFile(sys.argv[1]);p=Path(sys.argv[2]);z.extractall(p,[n for n in z.namelist() if n!='Loadouts.json' or not (p/n).exists()])" $kit $directory
    if($LASTEXITCODE){throw 'Extraction failed'}
    & (Join-Path $directory 'Update.ps1')
    if($LASTEXITCODE){throw 'Private installation update failed'}
}
