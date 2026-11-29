@echo off
setlocal
cd /d "%~dp0client" || exit /b 1
start "" ".\Battlerite.exe"
