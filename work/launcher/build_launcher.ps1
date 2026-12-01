<#
.SYNOPSIS
    Builds Battlerite Private Arena Launcher (C# .NET 4.7.2 + WebView2 + React/Vite UI)
    and BattleriteArenaSetup.exe (Windows GUI Installer).
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File work\launcher\build_launcher.ps1 -Test
#>
param(
    [switch]$SkipUi,
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$launcherRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $launcherRoot '..\..')).Path
$csc = (Resolve-Path (Join-Path $repoRoot 'work\training-lab\tooling\nuget\microsoft.net.compilers.toolset\tasks\net472\csc.exe')).Path

# 1. Ensure WebView2 DLLs are present (downloads official NuGet package once if missing)
$wvDir = Join-Path $launcherRoot 'tooling\webview2'
$wvLib = Join-Path $wvDir 'lib'
if (!(Test-Path (Join-Path $wvLib 'Microsoft.Web.WebView2.Core.dll'))) {
    Write-Host '[1/4] Fetching Microsoft.Web.WebView2 package...' -ForegroundColor Cyan
    New-Item -ItemType Directory -Force -Path $wvLib | Out-Null
    $nupkg = Join-Path $wvDir 'webview2.nupkg'
    if (!(Test-Path $nupkg)) {
        Invoke-WebRequest -Uri 'https://www.nuget.org/api/v2/package/Microsoft.Web.WebView2/1.0.2903.40' -OutFile $nupkg -UseBasicParsing
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($nupkg)
    try {
        foreach ($entryPath in @('lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.WinForms.dll','runtimes/win-x64/native/WebView2Loader.dll')) {
            $e = $z.GetEntry($entryPath)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $wvLib ([IO.Path]::GetFileName($entryPath))), $true)
        }
    } finally { $z.Dispose() }
}

# 2. Build React + Vite UI
$uiDir = Join-Path $launcherRoot 'ui'
$uiDist = Join-Path $uiDir 'dist'
if (!$SkipUi) {
    Write-Host '[2/4] Building React + Vite launcher UI...' -ForegroundColor Cyan
    if (!(Test-Path (Join-Path $uiDir 'node_modules'))) {
        cmd /c "cd /d `"$uiDir`" && npm install --no-audit --no-fund"
        if ($LASTEXITCODE -ne 0) { throw 'npm install failed' }
    }
    cmd /c "cd /d `"$uiDir`" && .\node_modules\.bin\tsc --noEmit && npm run build"
    if ($LASTEXITCODE -ne 0) { throw 'UI build failed' }
}

# 3. Compile BattleriteArenaLauncher.exe
Write-Host '[3/4] Compiling BattleriteArenaLauncher.exe...' -ForegroundColor Cyan
$outLauncher = Join-Path $launcherRoot 'build\launcher'
if (Test-Path $outLauncher) { Remove-Item $outLauncher -Recurse -Force }
New-Item -ItemType Directory -Force -Path $outLauncher | Out-Null
Copy-Item (Join-Path $wvLib '*.dll') $outLauncher -Force
if (Test-Path $uiDist) {
    Copy-Item $uiDist (Join-Path $outLauncher 'ui') -Recurse -Force
}

$launcherSrcs = Get-ChildItem (Join-Path $launcherRoot 'src\*.cs') | ForEach-Object { $_.FullName }
& $csc -nologo -optimize+ -platform:x64 -target:winexe "-out:$outLauncher\BattleriteArenaLauncher.exe" `
    "-r:$wvLib\Microsoft.Web.WebView2.Core.dll" `
    "-r:$wvLib\Microsoft.Web.WebView2.WinForms.dll" `
    -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll `
    -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll -r:System.Net.Http.dll `
    @launcherSrcs
if ($LASTEXITCODE -ne 0) { throw 'BattleriteArenaLauncher.exe compile failed' }
Write-Host "  Built $outLauncher\BattleriteArenaLauncher.exe" -ForegroundColor Green

# 4. Compile BattleriteArenaSetup.exe
Write-Host '[4/4] Compiling BattleriteArenaSetup.exe...' -ForegroundColor Cyan
$outSetup = Join-Path $launcherRoot 'build\setup'
New-Item -ItemType Directory -Force -Path $outSetup | Out-Null
$sharedSrcs = @('Models.cs','JsonUtil.cs','LauncherConfig.cs','SteamLocator.cs','NetworkDoctor.cs','GitHubUpdater.cs') |
    ForEach-Object { (Resolve-Path (Join-Path $launcherRoot "src\$_")).Path }
$setupSrc = (Resolve-Path (Join-Path $launcherRoot 'installer\SetupProgram.cs')).Path
$manifest = (Resolve-Path (Join-Path $launcherRoot 'installer\app.manifest')).Path
& $csc -nologo -optimize+ -platform:x64 -target:winexe "-win32manifest:$manifest" "-out:$outSetup\BattleriteArenaSetup.exe" `
    -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll `
    -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll -r:Microsoft.CSharp.dll `
    $setupSrc @sharedSrcs
if ($LASTEXITCODE -ne 0) { throw 'BattleriteArenaSetup.exe compile failed' }
Write-Host "  Built $outSetup\BattleriteArenaSetup.exe" -ForegroundColor Green

if ($Test) {
    Write-Host '[Test] Compiling and running launcher integration tests...' -ForegroundColor Cyan
    $outTest = Join-Path $launcherRoot 'build\tests'
    New-Item -ItemType Directory -Force -Path $outTest | Out-Null
    $coreSrcs = Get-ChildItem (Join-Path $launcherRoot 'src\*.cs') |
        Where-Object { $_.Name -ne 'Program.cs' } |
        ForEach-Object { $_.FullName }
    $testSrc = (Resolve-Path (Join-Path $launcherRoot 'tests\LauncherTests.cs')).Path
    & $csc -nologo -optimize+ -platform:x64 -target:exe "-out:$outTest\LauncherTests.exe" `
        -r:System.Web.Extensions.dll -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll `
        -r:System.Net.Http.dll $testSrc @coreSrcs
    if ($LASTEXITCODE -ne 0) { throw 'LauncherTests.exe compile failed' }
    & "$outTest\LauncherTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Launcher integration tests failed' }
}
