@echo off
cd /d "%~dp0StationWin3" || exit /b 1
start "" "%~dp0StationWin3\GooseStation.exe" -nlScene WheelchairIndoor --e50 --goose-station -screen-fullscreen 0 -screen-width 1440 -screen-height 810
