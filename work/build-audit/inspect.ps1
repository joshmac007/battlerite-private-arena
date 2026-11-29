$ErrorActionPreference = 'Stop'
$null = [Reflection.Assembly]::LoadFrom('D:\Steam\steamapps\common\Cities_Skylines\Mono\lib\mono\2.0\Mono.Cecil.dll')
foreach ($dir in Get-ChildItem "$PSScriptRoot\binaries" -Directory) {
    $file = Join-Path $dir.FullName 'MergedUnity.dll'
    if (!(Test-Path -LiteralPath $file)) { continue }
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA1).Hash
    $assembly = [Mono.Cecil.AssemblyFactory]::GetAssembly($file)
    $controller = $assembly.MainModule.Types | Where-Object Name -eq DebugGameController
    $training = $controller.Methods | Where-Object Name -eq StartTraining
    $hostMethod = $controller.Methods | Where-Object Name -eq DebugHost
    $trainingCallsHost = @($training.Body.Instructions | Where-Object { $_.Operand.Name -eq 'DebugHost' }).Count
    $create = $hostMethod.Body.Instructions | Where-Object { $_.Operand.Name -eq 'Create' } | Select-Object -First 1
    if (!$create) {
        "$($dir.Name) $hash : trace separately"
        continue
    }
    $helper = $assembly.MainModule.Types | Where-Object FullName -eq $create.Operand.DeclaringType.FullName
    $methods = foreach ($m in $helper.Methods) {
        $ops = ($m.Body.Instructions | ForEach-Object OpCode) -join ' '
        if ($ops.Length -gt 100) { $ops = $ops.Substring(0,100)+'...' }
        "$($m.Name)=$ops"
    }
    "$($dir.Name) $hash trainingCallsHost=$trainingCallsHost $($helper.FullName) $($methods -join ', ')"
}
