# Rebuilds every dataset and report for specs/effects-and-buffs.md.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File run_all.ps1 [-Scratch <dir>]
param([string]$Scratch=(Join-Path ([IO.Path]::GetTempPath()) 'effects'),[string]$Game='D:\Steam\steamapps\common\Battlerite')
$ErrorActionPreference='Stop'
$here=$PSScriptRoot; $ds=(Resolve-Path "$here/../../..").Path; $arena=(Resolve-Path "$ds/..").Path
$py="$arena/../team-arena/editor/.venv/Scripts/python.exe"
New-Item -ItemType Directory -Force $Scratch | Out-Null
$env:FX_SCRATCH=$Scratch
& "$here/build.ps1"
& "$arena/templates/DumpGameplay.exe" $Game "$Scratch/gameplay.json" | Out-Null
foreach($r in '261124-053721','261124-055058','261124-060238','261126-032744'){ & "$ds/bin/EffectsDump.exe" $r "$Scratch/$r.jsonl" }
& "$ds/bin/FoldProbe.exe"
foreach($s in 'buff_lifecycle','buff_duration_residual','buff_reapply','clock','movespeed2','slow_models','quant','combos','vocab_duration','ticks_ignite','health_shield','shield_bypass','energy_gain','knockback','cc_flags','resistance'){
  Write-Host "=== $s"; & $py -I "$here/$s.py"
}
