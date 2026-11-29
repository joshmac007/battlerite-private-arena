@echo off
setlocal
cd /d "%~dp0"
call setup_env.cmd
if errorlevel 1 goto failed
".venv\Scripts\python.exe" install.py
if errorlevel 1 goto failed
pause
exit /b 0
:failed
echo Setup did not finish. The error is printed above.
pause
exit /b 1
