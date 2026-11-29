@echo off
setlocal
cd /d "%~dp0"
if exist ".venv\arena-ready" exit /b 0
if not exist ".venv\Scripts\python.exe" (
  where py >nul 2>nul
  if not errorlevel 1 (
    py -3.12 -m venv ".venv"
  ) else (
    python -m venv ".venv"
  )
)
if not exist ".venv\Scripts\python.exe" exit /b 1
".venv\Scripts\python.exe" -m pip install -r requirements.txt
if errorlevel 1 exit /b 1
echo ready>".venv\arena-ready"
