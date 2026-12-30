@echo off
cd /d "%~dp0E50-v21\Windows" || exit /b 1
start "" "%~dp0E50-v21\Windows\GooseStation.exe" -nlScene WheelchairIndoor --e50 --goose-station -screen-fullscreen 0 -screen-width 1440 -screen-height 810
