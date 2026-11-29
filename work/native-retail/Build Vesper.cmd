@echo off
setlocal
set "game=%~1"
if not defined game set "game=D:\Steam\steamapps\common\Battlerite"
if not exist "%game%\Battlerite.exe" (
  echo Drag your Battlerite install folder onto this script.
  pause
  exit /b 1
)
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" set "compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%compiler%" /nologo /optimize+ "/out:%~dp0BuildVesper.exe" "%~dp0BuildVesper.cs" "%~dp0VesperMovement.cs" || exit /b 1
"%~dp0BuildVesper.exe" "%game%"
if errorlevel 1 (
  pause
  exit /b 1
)
pause
