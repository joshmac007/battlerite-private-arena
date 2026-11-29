@echo off
setlocal
cd /d "%~dp0"
call setup_env.cmd
if errorlevel 1 goto failed
".venv\Scripts\python.exe" room.py join
if not errorlevel 1 exit /b 0
:failed
pause
exit /b 1
