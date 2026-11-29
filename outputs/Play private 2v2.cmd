@echo off
setlocal
cd /d "%~dp0.."
echo Choose your champion for a private match with three simulated players.
echo 1. Alysia
echo 2. Illaoi
echo 3. Thorn
echo 4. Bakko
choice /c 1234 /n /m "Champion [1-4]? "
if errorlevel 4 (set "pick=Bakko") else if errorlevel 3 (set "pick=Thorn") else if errorlevel 2 (set "pick=Illaoi") else (set "pick=Alysia")
"work\team-arena\editor\.venv\Scripts\python.exe" "work\arena-native\mixed-test\play_local.py" %pick%
if errorlevel 1 pause
