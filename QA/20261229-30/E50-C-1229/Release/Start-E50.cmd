@echo off
setlocal
cd /d "%~dp0Windows"
if errorlevel 1 exit /b 1
if not exist "Neuralife.exe" exit /b 1
start "" "Neuralife.exe" --e50 -screen-fullscreen 0 -screen-width 1440 -screen-height 900
