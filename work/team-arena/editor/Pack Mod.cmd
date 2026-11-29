@echo off
setlocal
cd /d "%~dp0"
call setup_env.cmd
if errorlevel 1 goto failed
".venv\Scripts\python.exe" pack_mod.py %*
if errorlevel 1 goto failed
pause
exit /b 0
:failed
echo Packaging failed. See the message above.
pause
exit /b 1
