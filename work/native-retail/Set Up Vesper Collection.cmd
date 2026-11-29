@echo off
setlocal
set "game=%~1"
if not defined game set "game=D:\Steam\steamapps\common\Battlerite"
cd /d "%~dp0" || exit /b 1
py -3 setup_vesper.py "%game%"
if errorlevel 1 (
  pause
  exit /b 1
)
pause
