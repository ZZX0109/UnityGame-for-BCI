@echo off
where pwsh.exe >nul 2>nul
if errorlevel 1 (
  powershell.exe -NoProfile -File "%~dp0Open-Neuralife.ps1" %*
) else (
  pwsh.exe -NoProfile -File "%~dp0Open-Neuralife.ps1" %*
)
if errorlevel 1 pause
