@echo off
cd /d "%~dp0WeeklyD\Windows" || exit /b 1
start "" "%~dp0WeeklyD\Windows\GooseStation.exe" -nlScene WheelchairIndoor --e50 --goose-station -screen-fullscreen 0 -screen-width 1440 -screen-height 810
