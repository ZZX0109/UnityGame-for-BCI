@echo off
cd /d "%~dp0Win8" || exit /b 1
start "" "%~dp0Win8\GooseCove.exe" -screen-fullscreen 0 -screen-width 1440 -screen-height 810
