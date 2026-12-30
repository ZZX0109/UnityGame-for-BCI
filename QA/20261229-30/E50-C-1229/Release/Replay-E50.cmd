@echo off
setlocal
cd /d "%~dp0Windows"
if errorlevel 1 exit /b 1
if not exist "Neuralife.exe" exit /b 1
set "trial=%~dp0Evidence\Trial\587c254fda25431eaf665bb8dc864e06"
if not exist "%trial%\session.json" exit /b 2
start "" "Neuralife.exe" --wheelchair-replay "%trial%" -screen-fullscreen 0 -screen-width 1440 -screen-height 900
